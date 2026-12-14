using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Baccarat.Live;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Baccarat;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Baccarat Live's guests on the real game host and a real database (docs/THIET-KE-BACCARAT-LIVE.md §7; 323's round-4 standard): with the
/// virtual table and its chat on, a page open and the crowd's names at the table, the page sees the guests' chips and number on our round, and
/// the room is told DEALER_TIPS from crowd names, each a gift of the page's — shown only. A player of the page says a line and tips 10 000 in
/// real coins: the chat rows, the tip rows and the ledger's tip transactions are that player's alone — not one of the guests' — and the
/// reconciliation is clean.
/// </summary>
public sealed partial class SocketGatewayTests
{
    // A page needs a chip on the one round the test opens: its plan is drawn once, from the guests standing as it opens, and each of the k
    // guests bets with 0.9 — no chip with P = E[0.1^k]. Measured on the host's own split (CrowdNames.InUse; 40 sets of names x 30 days, every
    // 5 min): 4.96e-6 at 20 names / 10 guests even on a full day, 9.1e-12 at 40 / 20. One round in the wait, so the test fails for want of a chip
    // with P ~ 9.1e-12 a run, at any hour (the host's shared day made it ~5 % at 04-05h VN).
    private const int BaccaratLiveNames = 40;
    private const int BaccaratLiveGuestsAtPeak = 20;
    private const int BaccaratLiveGuestTipsHeard = 6;

    // The guests talk every second, so a wait for a frame that never comes must have its own end (ReceiveChatByAsync, 323's).
    private static readonly TimeSpan BaccaratLiveChatWait = TimeSpan.FromSeconds(90);

    [Fact]
    public async Task Baccarat_Live_guests_stand_at_the_table_and_tip_the_dealer_shown_only_never_a_row_nor_the_ledger()
    {
        var settings = new Dictionary<string, string>
        {
            [BaccaratLiveBotOptions.EnabledKey] = "true",
            [BaccaratLiveBotOptions.ChatEnabledKey] = "true",
            // A tip turn every 1–1.5 s, not every 12–18 s, under a ceiling that does not hold them: the test hears several soon.
            [BaccaratLiveBotOptions.TipEverySecondsKey] = "1",
            [BaccaratLiveBotOptions.TipsPerMinuteKey] = "120",
            [CrowdUses.ReserveKey] = BaccaratLiveNames.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{BaccaratLive}:Guests:Size"] = BaccaratLiveGuestsAtPeak.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{BaccaratLive}:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
        };
        await using var host = await HostAsync(settings: settings, services: services =>
        {
            services.AddSingleton(TimeProvider.System);
            AddFullDayGuests(services, BaccaratLive, BaccaratLiveNames, BaccaratLiveGuestsAtPeak);
        });
        var guests = new Dictionary<long, string>();
        for (var i = 1; i <= BaccaratLiveNames; i++)
        {
            var provisioned = await host.Identity.ProvisionCrowdIdentityAsync($"bcrguest{i:00}", $"bcrguestshow{i:00}", Ct);
            Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
            guests[provisioned.Value] = $"bcrguestshow{i:00}";
        }

        // The host starts here, its names made: the split it resolved is the test's full day.
        AssertGuestsFullAllDay(host, BaccaratLive);

        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(BaccaratLive, open: true, "the tests", "open for the tests", Ct));
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var session = feed.NextSessionId();
        await feed.OpenAsync(BaccaratLive, session, TimeSpan.FromMinutes(1), Ct);
        await UntilLiveAsync(() => desk.TableOf(BaccaratLive)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null);

        // The host started after the names were made, so its roster's first read saw them: read them too, as it does.
        var crowd = host.Services.GetRequiredService<BaccaratLiveCrowd>();
        var names = await new BaccaratHistoryStore(host.Db.App, BaccaratLive).ReadCrowdNamesAsync(Ct);
        Assert.Equal(guests.Keys.Order(), names.Select(name => name.PlayerId).Where(guests.ContainsKey).Order());
        // The guests must stand three seconds in a row (known again if none do: Know replaces the whole set) — the way 321's and 323's guest
        // tests wait; 321's is the one whose roster reads before the names are made.
        await UntilGuestsStandAsync(() => crowd.GuestsAt(DateTimeOffset.UtcNow).Count > 0, () => crowd.Know(names));

        // A page: it sees the guests' chips on our round (nobody of ours has bet), and makes the guests' audience.
        var player = await host.SignUpAsync("bcr021", "bcrshow21");
        using var page = await ConnectC5Async(host, $"?token={await TicketOfAsync(host, player)}{BaccaratQuery}");
        await ReceiveC5Async(page, code: 100);
        var crowded = await ReceiveBaccaratAsync(page, frame => frame["code"]!.GetValue<int>() == 101 && frame["players"]!.GetValue<int>() > 0);
        Assert.InRange(crowded["players"]!.GetValue<int>(), 1, BaccaratLiveGuestsAtPeak);
        Assert.NotEmpty(crowded["tableBets"]!.AsObject());
        using var chat = await ChatAsync(host, await TicketOfAsync(host, player), "baccarat_77778");
        await SendC5Async(chat, """{"type":"FRONT_ROOM_DATA"}""");
        await ReceiveChatAsync(chat, "BACK_ROOM_DATA");

        // 🔴 The guests tip the dealer: told the room as DEALER_TIPS, from a crowd name, a gift of the page's.
        var heard = new List<JsonObject>();
        var deadline = DateTimeOffset.UtcNow + BaccaratLiveChatWait;
        while (heard.Count < BaccaratLiveGuestTipsHeard)
        {
            heard.Add(BodyOf(await ReceiveChatByAsync(chat, deadline, "the guests' tips", frame => Told(frame, "BACK_USER_EVENT", guests.ContainsValue))));
        }

        Assert.All(heard, told =>
        {
            Assert.Equal("DEALER_TIPS", told["type"]!.GetValue<string>());
            var amount = long.Parse(told["message"]!.GetValue<string>().Split('-')[0], CultureInfo.InvariantCulture);
            Assert.Contains(amount, BaccaratLiveChatComposer.SmallTips);
        });

        // The page's own line and its real tip of 10 000: the rows and the transaction the questions below must see.
        await SendC5Async(chat, """{"type":"FRONT_MESSAGE","gameId":"bacca_77778","body":{"message":"Cái đi ae","senderUserId":"bcrshow21","type":"MESSAGE"}}""");
        deadline = DateTimeOffset.UtcNow + BaccaratLiveChatWait;
        await ReceiveChatByAsync(chat, deadline, "the player's line", frame => Told(frame, "BACK_MESSAGE", sender => sender == "bcrshow21"));
        await SendC5Async(page, """{"code":201,"roomId":"baccarat_77778","tableId":"77778","amount":10000,"gameId":"bacca_77778"}""");
        // Its tip is told the room after its COMMIT (the page reads its balance on its own line).
        var tipped = BodyOf(await ReceiveChatByAsync(chat, deadline, "the player's tip", frame => Told(frame, "BACK_USER_EVENT", sender => sender == "bcrshow21")));
        // owner 2026-11-17 (Live polish #1): the tip's label is the dealer it names (the fake feed's "Fake"), not the amount label.
        Assert.Equal("10000-Fake", tipped["message"]!.GetValue<string>());
        Assert.Equal(Grant - 10_000, await MainBalanceAsync(host, "bcr021"));

        // 🔴 Shown only: no guest has a chat row, a tip row, or a ledger transaction.
        var ids = string.Join(',', guests.Keys);
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE player_id IN ({ids})"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_tip WHERE player_id IN ({ids})"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_bet WHERE player_id IN ({ids})"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE game_id = {BaccaratLive} AND kind = 1 AND player_id = {player.PlayerId}"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE game_id = {BaccaratLive} AND kind = 2"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.live_tip"));
        Assert.Equal(1, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.\"transaction\" WHERE reference_kind = {LedgerReferenceKind.LiveTip}"));
        var report = await new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, new LiveRulesCatalog()).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, violation => violation.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal));
    }

    /// <summary>Whether the chat's <paramref name="frame"/> is a <paramref name="type"/> told by a sender <paramref name="from"/> takes.</summary>
    private static bool Told(JsonObject frame, string type, Func<string, bool> from) =>
        frame["type"]!.GetValue<string>() == type && from(BodyOf(frame)["senderFullName"]!.GetValue<string>());

    private static JsonObject BodyOf(JsonObject frame) => frame["body"]!.AsObject();
}
