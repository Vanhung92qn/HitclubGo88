using System.Diagnostics;
using System.Globalization;
using System.Net.WebSockets;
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
    private const int BaccaratLiveNames = 20;
    private const int BaccaratLiveGuestsAtPeak = 10;
    private const int BaccaratLiveGuestTipsHeard = 6;

    // The guests talk every second, so a wait for a frame that never comes must have its own end: the 15 s of a receive never runs out.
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
        await using var host = await HostAsync(settings: settings, services: services => services.AddSingleton(TimeProvider.System));
        var guests = new Dictionary<long, string>();
        for (var i = 1; i <= BaccaratLiveNames; i++)
        {
            var provisioned = await host.Identity.ProvisionCrowdIdentityAsync($"bcrguest{i:00}", $"bcrguestshow{i:00}", Ct);
            Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
            guests[provisioned.Value] = $"bcrguestshow{i:00}";
        }

        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(BaccaratLive, open: true, "the tests", "open for the tests", Ct));
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var session = feed.NextSessionId();
        await feed.OpenAsync(BaccaratLive, session, TimeSpan.FromMinutes(1), Ct);
        await UntilLiveAsync(() => desk.TableOf(BaccaratLive)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null);

        // The roster read the crowd's names when the host started — before they were made: read them now, as it does.
        var crowd = host.Services.GetRequiredService<BaccaratLiveCrowd>();
        crowd.Know(await new BaccaratHistoryStore(host.Db.App, BaccaratLive).ReadCrowdNamesAsync(Ct));
        Assert.NotEmpty(await UntilLiveAsync(() => crowd.GuestsAt(DateTimeOffset.UtcNow) is { Count: > 0 } standing ? standing : null));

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
        while (heard.Count < BaccaratLiveGuestTipsHeard)
        {
            heard.Add(await ReceiveBaccaratChatAsync(chat, "BACK_USER_EVENT", told => guests.ContainsValue(told["senderFullName"]!.GetValue<string>())));
        }

        Assert.All(heard, told =>
        {
            Assert.Equal("DEALER_TIPS", told["type"]!.GetValue<string>());
            var amount = long.Parse(told["message"]!.GetValue<string>().Split('-')[0], CultureInfo.InvariantCulture);
            Assert.Contains(amount, BaccaratLiveChatComposer.SmallTips);
        });

        // The page's own line and its real tip of 10 000: the rows and the transaction the questions below must see.
        await SendC5Async(chat, """{"type":"FRONT_MESSAGE","gameId":"bacca_77778","body":{"message":"Cái đi ae","senderUserId":"bcrshow21","type":"MESSAGE"}}""");
        await ReceiveBaccaratChatAsync(chat, "BACK_MESSAGE", echo => echo["senderFullName"]!.GetValue<string>() == "bcrshow21");
        await SendC5Async(page, """{"code":201,"roomId":"baccarat_77778","tableId":"77778","amount":10000,"gameId":"bacca_77778"}""");
        // Its tip is told the room after its COMMIT (the page reads its balance on its own line).
        var tipped = await ReceiveBaccaratChatAsync(chat, "BACK_USER_EVENT", told => told["senderFullName"]!.GetValue<string>() == "bcrshow21");
        Assert.Equal("10000-10K", tipped["message"]!.GetValue<string>());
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

    /// <summary>The body of the chat's next frame of <paramref name="type"/> that is <paramref name="wanted"/>, the others skipped — within <see cref="BaccaratLiveChatWait"/>.</summary>
    private static async Task<JsonObject> ReceiveBaccaratChatAsync(WebSocket chat, string type, Func<JsonObject, bool> wanted)
    {
        var waited = Stopwatch.StartNew();
        while (waited.Elapsed < BaccaratLiveChatWait)
        {
            var frame = await ReceiveChatAsync(chat);
            if (frame["type"]!.GetValue<string>() == type && frame["body"]!.AsObject() is var body && wanted(body))
            {
                return body;
            }
        }

        throw new TimeoutException($"No wanted {type} in {BaccaratLiveChatWait.TotalSeconds} s of the chat.");
    }
}
