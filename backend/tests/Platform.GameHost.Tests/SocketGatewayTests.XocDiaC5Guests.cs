using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.XocDia.C5;
using Platform.GameHost.Games.XocDia.C5Live;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.XocDia.C5;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Xóc Đĩa Techplay's (321) virtual table on the real game host and a real database (docs/THIET-KE-XOC-DIA-C5.md §6; the owner's XC6 of
/// 2026-11-17): with its bots on and the crowd's names read from the database, the page is shown the guests' chips in its totals and their number,
/// the guests tip the dealer in the room as DEALER_TIPS — gifts of the page's, shown only —, the ranking lists the day's racers; a player's real
/// line and tip are the only chat and tip rows and the one tip transaction, no guest has a row or a coin, and the reconciliation is clean.
/// </summary>
public sealed partial class SocketGatewayTests
{
    // A page needs a chip on the one round the test opens: its plan is drawn once, from the guests standing as it opens, and each of the k
    // guests bets with 0.9 — no chip with P = E[0.1^k]. Measured on the host's own split (CrowdNames.InUse; 40 sets of names x 30 days, every
    // 5 min): 1.10e-6 at 30 names / 12 guests even on a full day, 1.9e-14 at 60 / 24 (5 racers both). One round in the wait, so the test
    // fails for want of a chip with P ~ 1.9e-14 a run, at any hour (the host's shared day made it ~2.5 % at 04-05h VN).
    private const int XocDiaC5Names = 60;

    /// <summary>How many of them stand at the table at the audience's peak (a place may not take more names than there are).</summary>
    private const int XocDiaC5GuestsAtPeak = 24;

    /// <summary>How many of them race in the table's virtual top a day.</summary>
    private const int XocDiaC5Racers = 5;

    [Fact]
    public async Task Xoc_dia_c5_guests_bet_on_the_shown_table_tip_the_dealer_and_race_shown_only_never_a_row_nor_the_ledger()
    {
        var section = XocDiaC5Live.Table.BotsSection;
        var settings = new Dictionary<string, string>
        {
            [section + ":Enabled"] = "true",
            [section + ":ChatEnabled"] = "true",
            [section + ":VirtualTopEnabled"] = "true",
            // A tip turn every 1–1.5 s, not every 12–18 s, under a ceiling that does not hold them: the test hears several soon.
            [section + ":TipEverySeconds"] = "1",
            [section + ":TipsPerMinute"] = "120",
            [CrowdUses.ReserveKey] = XocDiaC5Names.ToString(CultureInfo.InvariantCulture),
            // The guests stand for their whole stint: as many at the table at any hour.
            [$"{CrowdUses.UsesKey}:{XocDiaTechplay}:Guests:Size"] = XocDiaC5GuestsAtPeak.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{XocDiaTechplay}:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{XocDiaTechplay}:Racers:Size"] = XocDiaC5Racers.ToString(CultureInfo.InvariantCulture),
        };

        await using var host = await HostAsync(settings: settings, services: services =>
        {
            services.AddSingleton(TimeProvider.System);
            AddFullDayGuests(services, XocDiaTechplay, XocDiaC5Names, XocDiaC5GuestsAtPeak, XocDiaC5Racers);
        });

        // The host starts here, BEFORE the crowd's names are made: the split it resolved is the test's full day, and its roster's first read
        // — over once the crowd is ready — finds no name; it reads again only in five minutes (XocDiaC5Crowd.RosterEvery).
        AssertGuestsFullAllDay(host, XocDiaTechplay);
        var crowd = host.Services.GetRequiredService<XocDiaC5Crowd<XocDiaC5Live>>();
        await UntilLiveAsync(() => crowd.Ready ? crowd : null);
        var guests = new Dictionary<long, string>();
        for (var i = 1; i <= XocDiaC5Names; i++)
        {
            var provisioned = await host.Identity.ProvisionCrowdIdentityAsync($"xdguest{i:00}", $"xdguestshow{i:00}", Ct);
            Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
            guests[provisioned.Value] = $"xdguestshow{i:00}";
        }

        // So no guest stands at the table until the test reads the names through the lane's own store, as the roster does, and makes them
        // known — UntilGuestsStandAsync's knowAgain, the only way they get there now: a mutation that drops it leaves the table empty for the
        // whole wait. The round's plan is drawn once, so the guests must stand three seconds in a row before the round opens.
        var names = await new XocDiaC5CrowdStore(host.Db.App).ReadCrowdNamesAsync(Ct);
        Assert.Equal(guests.Keys.Order(), names.Select(name => name.Id).Where(guests.ContainsKey).Order());
        Assert.Empty(crowd.GuestsAt(DateTimeOffset.UtcNow));
        await UntilGuestsStandAsync(() => crowd.GuestsAt(DateTimeOffset.UtcNow).Count > 0, () => crowd.Know(names));

        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(XocDiaTechplay, open: true, "the tests", "open for the tests", Ct));
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var session = feed.NextSessionId();
        await feed.OpenAsync(XocDiaTechplay, session, TimeSpan.FromMinutes(1), Ct);
        await UntilLiveAsync(() => desk.TableOf(XocDiaTechplay)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null);

        // A page: nobody of ours has bet, yet the table shows the guests' chips and their number — display only.
        var player = await host.SignUpAsync("xdc021", "xdcshow21");
        using var page = await ConnectC5Async(host, $"?gameId=xd_77786&token={await TicketOfAsync(host, player)}&tableId=77786");
        await ReceiveC5Async(page, code: 100);
        Assert.NotEmpty(host.Services.GetRequiredService<XocDiaC5VirtualTable<XocDiaC5Live>>().PlanOf(desk.TableOf(XocDiaTechplay)!.Table.Round!)!.Bets);
        var crowded = await ReceiveBauCuaAsync(page, frame => frame["code"]!.GetValue<int>() == 101 && frame["players"]!.GetValue<int>() > 0);
        Assert.NotEmpty(crowded["tableBets"]!.AsObject());
        Assert.All(crowded["tableBets"]!.AsObject(), gate => Assert.Equal(0, gate.Value!.GetValue<long>() % 10_000));
        Assert.Equal(0, desk.TableOf(XocDiaTechplay)!.Table.Players);

        // The room hears the guests tip the dealer: DEALER_TIPS from a crowd name, a gift of the page's.
        using var chat = await ChatAsync(host, await TicketOfAsync(host, player), "xocdia_77786");
        await SendC5Async(chat, """{"type":"FRONT_ROOM_DATA"}""");
        await ReceiveChatAsync(chat, "BACK_ROOM_DATA");
        var heard = new List<JsonObject>();
        while (heard.Count < 6)
        {
            var told = (await ReceiveChatAsync(chat, "BACK_USER_EVENT"))["body"]!.AsObject();
            if (guests.ContainsValue(told["senderFullName"]!.GetValue<string>()))
            {
                heard.Add(told);
            }
        }

        Assert.All(heard, told =>
        {
            Assert.Equal("DEALER_TIPS", told["type"]!.GetValue<string>());
            var amount = long.Parse(told["message"]!.GetValue<string>().Split('-')[0], CultureInfo.InvariantCulture);
            Assert.True(XocDiaC5Wire.Gifts.Contains(amount), amount.ToString(CultureInfo.InvariantCulture));
        });

        // The page's own line and its real tip of 10 000.
        await SendC5Async(chat, """{"type":"FRONT_MESSAGE","body":{"message":"Chẵn đi ae","senderUserId":"xdcshow21","type":"MESSAGE"}}""");
        JsonObject echo;
        do
        {
            echo = (await ReceiveChatAsync(chat, "BACK_MESSAGE"))["body"]!.AsObject();
        }
        while (echo["senderFullName"]!.GetValue<string>() != "xdcshow21");

        await SendC5Async(page, """{"amount":10000,"code":201,"gameId":"xd_77786","roomId":"xocdia_77786","tableId":"77786"}""");
        Assert.Equal($$"""{"code":102,"balance":{{Grant - 10_000}}}""", (await ReceiveBauCuaAsync(page, frame => frame["code"]!.GetValue<int>() == 102)).ToJsonString());

        // The page's ranking: the day's racers (no real winner yet), crowd names, never one of the day's guests.
        using (var web = host.Server.CreateClient())
        {
            var ranking = JsonNode.Parse(await web.GetStringAsync(new Uri("/api100/gameapi/public/ranking?gameId=321", UriKind.Relative), Ct))!;
            var raced = ranking["data"]!.AsArray().Select(row => row!["displayName"]!.GetValue<string>()).ToList();
            Assert.NotEmpty(raced);
            Assert.All(raced, name => Assert.Contains(name, guests.Values));
        }

        // 🔴 Shown only: no guest has a chat row, a tip row, a bet, or a ledger transaction.
        var ids = string.Join(',', guests.Keys);
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE player_id IN ({ids})"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_tip WHERE player_id IN ({ids})"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_bet WHERE player_id IN ({ids})"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE game_id = {XocDiaTechplay} AND kind = 1 AND player_id = {player.PlayerId}"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE game_id = {XocDiaTechplay} AND kind = 2"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.live_tip"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.\"transaction\" WHERE reference_kind = {LedgerReferenceKind.LiveTip}"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.\"transaction\" WHERE reference_kind = {LedgerReferenceKind.LiveRound}"));

        var report = await new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, new LiveRulesCatalog()).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, violation => violation.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal));
    }
}
