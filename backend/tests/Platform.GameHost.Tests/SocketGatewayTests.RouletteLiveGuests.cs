using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.Roulette.Live;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Roulette;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;

namespace Platform.GameHost.Tests;

/// <summary>
/// Roulette C5's guests on the real game host and a real database (docs/THIET-KE-ROULETTE-C5.md §7): with the virtual table and its chat on,
/// a page open and the crowd's names at the table, the page is shown the guests' chips on our round, and the room is told DEALER_TIPS from crowd
/// names, each a gift of the page's naming the table's dealer — shown only. A player of the page says a line and tips 10 000 in real coins:
/// the chat rows, the tip rows and the ledger's tip transactions are that player's alone — not one of the guests' — and the reconciliation is
/// clean.
/// </summary>
public sealed partial class SocketGatewayTests
{
    // A page needs a chip on the one round the test opens: its plan is drawn once, from the guests standing as it opens, and each of the k
    // guests bets with 0.9 — no chip with P = E[0.1^k]. Measured on the host's own split (CrowdNames.InUse; 40 sets of names x 30 days, every
    // 5 min): 1.15e-5 at 20 names / 10 guests even on a full day, 1.4e-11 at 40 / 20. One round in the wait, so the test fails for want of a chip
    // with P ~ 1.4e-11 a run, at any hour (the host's shared day made it ~5 % at 04-05h VN).
    private const int RouletteLiveNames = 40;

    /// <summary>How many of them stand at the table at the audience's peak: half (a place may not take more names than there are).</summary>
    private const int RouletteLiveGuestsAtPeak = 20;

    /// <summary>How many of the guests' tips the test waits to hear.</summary>
    private const int RouletteLiveGuestTipsHeard = 6;

    [Fact]
    public async Task Roulette_C5_guests_bet_on_the_page_and_tip_the_dealer_shown_only_never_a_row_nor_the_ledger()
    {
        var settings = new Dictionary<string, string>
        {
            [RouletteLiveBotOptions.EnabledKey] = "true",
            [RouletteLiveBotOptions.ChatEnabledKey] = "true",
            // A tip turn every 1–1.5 s, not every 12–18 s, under a ceiling that does not hold them: the test hears several soon.
            [RouletteLiveBotOptions.TipEverySecondsKey] = "1",
            [RouletteLiveBotOptions.TipsPerMinuteKey] = "120",
            [CrowdUses.ReserveKey] = RouletteLiveNames.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{RouletteLive}:Guests:Size"] = RouletteLiveGuestsAtPeak.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{RouletteLive}:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
        };

        await using var host = await HostAsync(settings: settings, services: services =>
        {
            services.AddSingleton(TimeProvider.System);
            AddFullDayGuests(services, RouletteLive, RouletteLiveNames, RouletteLiveGuestsAtPeak);
        });
        var guests = new Dictionary<long, string>();
        for (var i = 1; i <= RouletteLiveNames; i++)
        {
            var provisioned = await host.Identity.ProvisionCrowdIdentityAsync($"rlguest{i:00}", $"rlguestshow{i:00}", Ct);
            Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
            guests[provisioned.Value] = $"rlguestshow{i:00}";
        }

        // The host starts here, its names made: the split it resolved is the test's full day.
        AssertGuestsFullAllDay(host, RouletteLive);

        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(RouletteLive, open: true, "the tests", "open for the tests", Ct));
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var session = feed.NextSessionId();
        await feed.OpenAsync(RouletteLive, session, TimeSpan.FromMinutes(1), Ct);
        await UntilLiveAsync(() => desk.TableOf(RouletteLive)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null);

        // The host started after the names were made, so its roster's first read saw them: read them too, as it does, until they stand.
        var crowd = host.Services.GetRequiredService<RouletteLiveCrowd>();
        var names = await new RouletteHistoryStore(host.Db.App, RouletteLive).ReadCrowdNamesAsync(Ct);
        Assert.Equal(guests.Keys.Order(), names.Select(name => name.PlayerId).Where(guests.ContainsKey).Order());
        await UntilGuestsStandAsync(() => crowd.GuestsAt(DateTimeOffset.UtcNow).Count > 0, () => crowd.Know(names));

        // A page: its game socket is shown the guests' chips on our round (they put them down over the betting), its chat socket hears the room.
        var player = await host.SignUpAsync("rlc021", "rlcshow21");
        using var page = await ConnectC5Async(host, $"?token={await TicketOfAsync(host, player)}{RouletteLiveQuery}");
        await ReceiveC5Async(page, code: 100);
        var shown = await ReceiveRouletteAsync(page, frame => frame["code"]!.GetValue<int>() == 101 && frame["players"]!.GetValue<int>() > 0
                                                              && frame["tableBets"]!.AsObject().Count > 0);
        Assert.Equal("betting", shown["state"]!.GetValue<string>());
        using var chat = await ChatAsync(host, await TicketOfAsync(host, player), "roulette_77886");
        await SendC5Async(chat, """{"type":"FRONT_ROOM_DATA"}""");
        await ReceiveChatByAsync(chat, DateTimeOffset.UtcNow.AddMinutes(1), "the room's data", frame => frame["type"]!.GetValue<string>() == "BACK_ROOM_DATA");

        // 🔴 The guests tip the dealer: told the room as DEALER_TIPS from a crowd name, a gift of the page's naming the table's dealer.
        var heard = new List<JsonObject>();
        var tipsBy = DateTimeOffset.UtcNow.AddMinutes(2);
        while (heard.Count < RouletteLiveGuestTipsHeard)
        {
            var told = await ReceiveChatByAsync(chat, tipsBy, $"the guests' tips ({heard.Count} of {RouletteLiveGuestTipsHeard} heard)", frame =>
                frame["type"]!.GetValue<string>() == "BACK_USER_EVENT" && guests.ContainsValue(frame["body"]!["senderFullName"]!.GetValue<string>()));
            heard.Add(told["body"]!.AsObject());
        }

        Assert.All(heard, told =>
        {
            Assert.Equal("DEALER_TIPS", told["type"]!.GetValue<string>());
            var parts = told["message"]!.GetValue<string>().Split('-');
            Assert.Contains(long.Parse(parts[0], CultureInfo.InvariantCulture), RouletteLiveChatComposer.TipShares.Select(share => share.Amount));
            Assert.Equal("Fake", parts[1]);
        });

        // The page's own line and its real tip of 10 000: the rows and the transaction the questions below must see.
        await SendC5Async(chat, """{"type":"FRONT_MESSAGE","body":{"message":"Đỏ đi ae","senderUserId":"rlcshow21","type":"MESSAGE"}}""");
        var echo = (await ReceiveChatByAsync(chat, DateTimeOffset.UtcNow.AddMinutes(1), "the page's own line", frame =>
            frame["type"]!.GetValue<string>() == "BACK_MESSAGE" && frame["body"]!["senderFullName"]!.GetValue<string>() == "rlcshow21"))["body"]!.AsObject();
        Assert.Equal("Đỏ đi ae", echo["message"]!.GetValue<string>());
        await SendC5Async(page, """{"amount":10000,"code":201,"roomId":"roulette_77886","tableId":"77886","gameId":"lctp_roulette_77886"}""");
        Assert.Equal($$"""{"code":102,"balance":{{Grant - 10_000}}}""", (await ReceiveRouletteAsync(page, frame => frame["code"]!.GetValue<int>() == 102)).ToJsonString());
        Assert.Equal(Grant - 10_000, await MainBalanceAsync(host, "rlc021"));

        // 🔴 Shown only: no guest has a chat row, a tip row, a bet, or a ledger transaction — the page's line, its tip and its one tip
        // transaction are all there is, the same questions seeing them.
        var ids = string.Join(',', guests.Keys);
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE player_id IN ({ids})"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_tip WHERE player_id IN ({ids})"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_bet WHERE player_id IN ({ids})"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE game_id = {RouletteLive} AND kind = 1 AND player_id = {player.PlayerId}"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE game_id = {RouletteLive} AND kind = 1"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE game_id = {RouletteLive} AND kind = 2"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.live_tip"));
        Assert.Equal(10_000, await host.Db.ScalarAsync<long>($"SELECT amount FROM game.live_tip WHERE player_id = {player.PlayerId}"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.\"transaction\" WHERE reference_kind = {LedgerReferenceKind.LiveTip}"));

        var report = await new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, new LiveRulesCatalog()).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, violation => violation.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal));
    }
}
