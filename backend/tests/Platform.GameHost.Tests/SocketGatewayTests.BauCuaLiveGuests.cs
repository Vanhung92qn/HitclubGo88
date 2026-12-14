using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Core.Ledger;
using Platform.GameHost.Games.BauCua.Live;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bầu Cua Live's guests tip the dealer on the real game host and a real database (docs/THIET-KE-BAU-CUA-LIVE.md §4.3; the owner, 2026-11-16:
/// tip often, now and then a burst): with the virtual table and its chat on, a page open and the crowd's names at the table, the room is told
/// DEALER_TIPS from crowd names, each a gift of the page's — shown only. A player of the page says a line and tips 10 000 in real coins: the
/// chat rows, the tip rows and the ledger's tip transactions are that player's alone — not one of the guests' — and the reconciliation is clean.
/// </summary>
public sealed partial class SocketGatewayTests
{
    // A page needs a chip on the one round the test opens: its plan is drawn once, from the guests standing as it opens, and each of the k
    // guests bets with 0.9 — no chip with P = E[0.1^k]. Measured on the host's own split (CrowdNames.InUse; 40 sets of names x 30 days, every
    // 5 min): 6.33e-6 at 20 names / 10 guests even on a full day, 1.7e-12 at 40 / 20. One round in the wait, so the test fails for want of a chip
    // with P ~ 1.7e-12 a run, at any hour (the host's shared day made it ~5 % at 04-05h VN).
    private const int BauCuaLiveNames = 40;

    /// <summary>How many of them stand at the table at the audience's peak: half (a place may not take more names than there are).</summary>
    private const int BauCuaLiveGuestsAtPeak = 20;

    /// <summary>How many of the guests' tips the test waits to hear.</summary>
    private const int BauCuaLiveGuestTipsHeard = 6;

    [Fact]
    public async Task Bau_Cua_Live_guests_tip_the_dealer_shown_only_never_a_row_nor_the_ledger()
    {
        var settings = new Dictionary<string, string>
        {
            [BauCuaLiveBotOptions.EnabledKey] = "true",
            [BauCuaLiveBotOptions.ChatEnabledKey] = "true",
            // A tip turn every 1–1.5 s, not every 12–18 s, under a ceiling that does not hold them: the test hears several soon.
            [BauCuaLiveBotOptions.TipEverySecondsKey] = "1",
            [BauCuaLiveBotOptions.TipsPerMinuteKey] = "120",
            [CrowdUses.ReserveKey] = BauCuaLiveNames.ToString(CultureInfo.InvariantCulture),
            // The guests stand for their whole stint: as many at the table at any hour.
            [$"{CrowdUses.UsesKey}:{BauCuaLive}:Guests:Size"] = BauCuaLiveGuestsAtPeak.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{BauCuaLive}:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
        };

        // The drivers', the tables' and the chatter's loops on real time: this test moves no clock.
        await using var host = await HostAsync(settings: settings, services: services =>
        {
            services.AddSingleton(TimeProvider.System);
            AddFullDayGuests(services, BauCuaLive, BauCuaLiveNames, BauCuaLiveGuestsAtPeak);
        });
        var guests = new Dictionary<long, string>();
        for (var i = 1; i <= BauCuaLiveNames; i++)
        {
            var provisioned = await host.Identity.ProvisionCrowdIdentityAsync($"bcguest{i:00}", $"bcguestshow{i:00}", Ct);
            Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
            guests[provisioned.Value] = $"bcguestshow{i:00}";
        }

        // The host starts here, its names made: the split it resolved is the test's full day.
        AssertGuestsFullAllDay(host, BauCuaLive);

        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(BauCuaLive, open: true, "the tests", "open for the tests", Ct));
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var session = feed.NextSessionId();
        await feed.OpenAsync(BauCuaLive, session, TimeSpan.FromMinutes(1), Ct);
        await UntilLiveAsync(() => desk.TableOf(BauCuaLive)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null);

        // The host started after the names were made, so its roster's first read saw them (it reads again in five minutes): read them too,
        // as it does.
        var crowd = host.Services.GetRequiredService<BauCuaLiveCrowd>();
        var names = await new BauCuaHistoryStore(host.Db.App, BauCuaLive).ReadCrowdIdentitiesAsync(Ct);
        Assert.Equal(guests.Keys.Order(), names.Select(name => name.Id).Where(guests.ContainsKey).Order());
        // The guests must stand three seconds in a row (read again if none do) — the way 321's guest test waits, whose roster reads before
        // its names are made.
        await UntilGuestsStandAsync(() => crowd.GuestsAt(DateTimeOffset.UtcNow).Count > 0, () => crowd.Know(names));

        // A page: its game socket makes the guests' audience (told the table every second), its chat socket hears the room.
        var player = await host.SignUpAsync("bcl021", "bclshow21");
        using var page = await ConnectC5Async(host, $"?token={await TicketOfAsync(host, player)}&tableId=77784&gameId=bc_77784");
        await ReceiveC5Async(page, code: 100);
        using var chat = await ChatAsync(host, await TicketOfAsync(host, player), "bau_cua_77784");
        await SendC5Async(chat, """{"type":"FRONT_ROOM_DATA"}""");
        await ReceiveChatByAsync(chat, DateTimeOffset.UtcNow.AddMinutes(1), "the room's data", frame => frame["type"]!.GetValue<string>() == "BACK_ROOM_DATA");

        // 🔴 The guests tip the dealer (live-shared-1's TellTip): told the room as DEALER_TIPS, from a crowd name, a gift of the page's — heard
        // within two minutes (a turn every 1–1.5 s).
        var heard = new List<JsonObject>();
        var tipsBy = DateTimeOffset.UtcNow.AddMinutes(2);
        while (heard.Count < BauCuaLiveGuestTipsHeard)
        {
            var told = await ReceiveChatByAsync(chat, tipsBy, $"the guests' tips ({heard.Count} of {BauCuaLiveGuestTipsHeard} heard)", frame =>
                frame["type"]!.GetValue<string>() == "BACK_USER_EVENT" && guests.ContainsValue(frame["body"]!["senderFullName"]!.GetValue<string>()));
            heard.Add(told["body"]!.AsObject());
        }

        Assert.All(heard, told =>
        {
            Assert.Equal("DEALER_TIPS", told["type"]!.GetValue<string>());
            var amount = long.Parse(told["message"]!.GetValue<string>().Split('-')[0], CultureInfo.InvariantCulture);
            Assert.Contains(amount, BauCuaLiveChatComposer.SmallTips);
        });

        // The page's own line — kept, then told the room, its sender too — and its real tip of 10 000: the rows and the transaction the
        // questions below must see.
        await SendC5Async(chat, """{"type":"FRONT_MESSAGE","body":{"message":"Cua đi ae","senderUserId":"bclshow21","type":"MESSAGE"}}""");
        var echo = (await ReceiveChatByAsync(chat, DateTimeOffset.UtcNow.AddMinutes(1), "the page's own line", frame =>
            frame["type"]!.GetValue<string>() == "BACK_MESSAGE" && frame["body"]!["senderFullName"]!.GetValue<string>() == "bclshow21"))["body"]!.AsObject();
        Assert.Equal("Cua đi ae", echo["message"]!.GetValue<string>());
        await SendC5Async(page, """{"amount":10000,"code":201,"roomId":"bau_cua_77784","tableId":"77784","gameId":"bc_77784"}""");
        Assert.Equal($$"""{"code":102,"balance":{{Grant - 10_000}}}""", (await ReceiveBauCuaAsync(page, frame => frame["code"]!.GetValue<int>() == 102)).ToJsonString());
        Assert.Equal(Grant - 10_000, await MainBalanceAsync(host, "bcl021"));

        // 🔴 Shown only: no guest has a chat row, a tip row, or a ledger transaction — the page's line, its tip and its one tip transaction are
        // all there is, the same questions seeing them.
        var ids = string.Join(',', guests.Keys);
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE player_id IN ({ids})"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_tip WHERE player_id IN ({ids})"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE game_id = {BauCuaLive} AND kind = 1"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE game_id = {BauCuaLive} AND kind = 1 AND player_id = {player.PlayerId}"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE game_id = {BauCuaLive} AND kind = 2"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.live_tip"));
        Assert.Equal(10_000, await host.Db.ScalarAsync<long>($"SELECT amount FROM game.live_tip WHERE player_id = {player.PlayerId}"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.\"transaction\" WHERE reference_kind = {LedgerReferenceKind.LiveTip}"));

        var report = await new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, new LiveRulesCatalog()).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, violation => violation.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal));
    }

    /// <summary>
    /// The chat's first frame <paramref name="wanted"/>, the others skipped — or a failure once <paramref name="deadline"/> has passed. This room
    /// never falls quiet (the guests talk and tip every second or so), and each frame read is bounded but the wait for one type of frame is not:
    /// it would skip the others with no end, never failing (320's lane found it). A chat that keeps talking without what the test waits for is a
    /// failure, not a wait for ever.
    /// </summary>
    private static async Task<JsonObject> ReceiveChatByAsync(WebSocket socket, DateTimeOffset deadline, string what, Func<JsonObject, bool> wanted)
    {
        while (true)
        {
            Assert.True(DateTimeOffset.UtcNow < deadline, $"{what}: not told by the deadline");
            var frame = await ReceiveChatAsync(socket);
            if (wanted(frame))
            {
                return frame;
            }
        }
    }
}
