using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.C5;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;

namespace Platform.GameHost.Tests;

/// <summary>
/// Baccarat Live (324) end to end on the real game host, a real database and the Dealer faked by the core's feed
/// (docs/THIET-KE-BACCARAT-LIVE.md §9, G2): the page opens on its ticket and is told the table, bets and is answered after the COMMIT (its
/// balance it reads itself: no 102 ever), refused bets move nothing, a second page sees our money on the table, a page that comes back
/// mid-round sees its bets, the round locks, the Dealer's result shows with its cards and pays to the coin, the win ranking and the history
/// answer, the jackpot popups show the table's pops, the room chats, a tip moves real coins to the house and the room is told, a tie gives Player back,
/// a result whose cards contradict its winner is refunded and never shown, and the ledger reconciles. One host for all of it.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const short BaccaratLive = 324;

    private const string BaccaratQuery = "&tableId=77778&gameId=bacca_77778";

    [Fact]
    public async Task A_baccarat_live_page_is_told_the_table_bets_is_paid_on_the_dealers_cards_and_the_ledger_reconciles()
    {
        await using var host = await HostAsync(services: services => services.AddSingleton(TimeProvider.System));
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var alice = await host.SignUpAsync("bcr001", "bcrshow1");
        var bob = await host.SignUpAsync("bcr002", "bcrshow2");

        // A past result, while the game is still closed, for the page's road.
        var past = feed.NextSessionId();
        await feed.OpenAsync(BaccaratLive, past, TimeSpan.FromMinutes(1), Ct);
        await feed.RevealAsync(BaccaratLive, past, "3-0-s1v6:s2v4:s3v12-s4v1:s3v12:s3v9-", Ct);
        await UntilLiveAsync(() => desk.TableOf(BaccaratLive) is { Results: [{ } newest, ..] } table && newest.SessionId == past ? table : null);
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(BaccaratLive, open: true, "the tests", "open for the tests", Ct));

        var session = past + 1;
        await feed.OpenAsync(BaccaratLive, session, TimeSpan.FromMinutes(1), Ct);
        var round = (await UntilLiveAsync(() => desk.TableOf(BaccaratLive)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null)).Id;

        // The opening: 100 (its chat room, its road newest first, its bets), then the round betting to our close.
        using var page = await ConnectC5Async(host, $"?token={await TicketOfAsync(host, alice)}{BaccaratQuery}");
        var initial = await ReceiveC5Async(page, code: 100);
        Assert.Equal("bcrshow1", initial["user"]!.GetValue<string>());
        Assert.Equal("baccarat_77778", initial["chatRoomId"]!.GetValue<string>());
        Assert.Equal($$"""[{"result":"3-0-s1v6:s2v4:s3v12-s4v1:s3v12:s3v9-","roundId":"77778-{{past}}","roundNumber":{{past}}}]""", initial["history"]!.ToJsonString());
        Assert.Equal("""{}""", initial["userBets"]!.ToJsonString());
        var betting = await ReceiveC5Async(page, code: 101);
        Assert.Equal("betting", betting["state"]!.GetValue<string>());
        Assert.InRange(betting["timer"]!.GetValue<int>(), 50, 57);
        Assert.Equal($"77778-{session}", betting["roundId"]!.GetValue<string>());
        Assert.Equal($"77778-{past}", betting["lastRoundId"]!.GetValue<string>());
        Assert.Equal("""{"jackpot":0}""", betting["jackpotAmounts"]!.ToJsonString());

        // A bet on three gates: the player's totals, after the COMMIT, as the ledger has it — and no balance frame (the page reads none).
        await SendC5Async(page, """{"code":200,"tableId":"77778","bets":[{"type":"banker","amount":10000},{"type":"player_pair","amount":20000},{"type":"tie","amount":50000}],"gameId":"bacca_77778"}""");
        Assert.Equal("""{"code":103,"bets":{"banker":10000,"tie":50000,"player_pair":20000}}""", (await ReceiveC5Async(page, code: 103)).ToJsonString());
        Assert.Equal(101, (await ReceiveC5Async(page))["code"]!.GetValue<int>());
        Assert.Equal(Grant - 80_000, await MainBalanceAsync(host, "bcr001"));

        // Another bet on a gate it already holds: told its total there.
        await SendC5Async(page, """{"code":200,"tableId":"77778","bets":[{"type":"banker","amount":10000}],"gameId":"bacca_77778"}""");
        Assert.Equal("""{"code":103,"bets":{"banker":20000,"tie":50000,"player_pair":20000}}""", (await ReceiveC5Async(page, code: 103)).ToJsonString());

        // Refused bets move nothing, each said in the page's words (406, shown as it is).
        await SendC5Async(page, """{"code":200,"tableId":"77778","bets":[{"type":"player","amount":5000}],"gameId":"bacca_77778"}""");
        Assert.Equal("Cược tối thiểu 10K", (await ReceiveC5Async(page, code: 406))["message"]!.GetValue<string>());
        await SendC5Async(page, $$"""{"code":200,"tableId":"77778","bets":[{"type":"player","amount":{{Grant}}}],"gameId":"bacca_77778"}""");
        Assert.Equal("Số dư không đủ để đặt cược!", (await ReceiveC5Async(page, code: 406))["message"]!.GetValue<string>());
        await SendC5Async(page, """{"code":200,"tableId":"77778","bets":[{"type":"dragon","amount":10000}],"gameId":"bacca_77778"}""");
        Assert.Equal("Cược không hợp lệ", (await ReceiveC5Async(page, code: 406))["message"]!.GetValue<string>());
        Assert.Equal(Grant - 90_000, await MainBalanceAsync(host, "bcr001"));

        // A second page sees our players' money on the table, and how many bet; then bets on the Player.
        using var other = await ConnectC5Async(host, $"?token={await TicketOfAsync(host, bob)}{BaccaratQuery}");
        var seen = await ReceiveBaccaratAsync(other, frame => frame["code"]!.GetValue<int>() == 101 && frame["tableBets"]!["banker"]?.GetValue<long>() == 20_000);
        Assert.Equal("""{"banker":20000,"tie":50000,"player_pair":20000}""", seen["tableBets"]!.ToJsonString());
        Assert.Equal(1, seen["players"]!.GetValue<int>());
        await SendC5Async(other, """{"code":200,"tableId":"77778","bets":[{"type":"player","amount":10000}],"gameId":"bacca_77778"}""");
        Assert.Equal("""{"code":103,"bets":{"player":10000}}""", (await ReceiveBaccaratAsync(other, frame => frame["code"]!.GetValue<int>() == 103)).ToJsonString());

        // Back mid-round: the opening shows the page its own bets.
        page.Abort();
        using var back = await ConnectC5Async(host, $"?token={await TicketOfAsync(host, alice)}{BaccaratQuery}");
        Assert.Equal("""{"banker":20000,"tie":50000,"player_pair":20000}""", (await ReceiveC5Async(back, code: 100))["userBets"]!.ToJsonString());

        // Our close: the driver closes the round, the page reads locked, its timer 0.
        await ShiftLiveRoundAsync(host, round, TimeSpan.FromMinutes(2));
        var locked = await ReceiveBaccaratAsync(back, frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() == "locked");
        Assert.Equal(0, locked["timer"]!.GetValue<int>());

        // The Dealer: the Banker's natural 8 (A + 7) over the Player's pair of fives. Shown with its cards, no timer; then each winning gate.
        const string bankerOverAPair = "2-1-s1v5:s3v5-s3v1:s2v7-";
        await feed.RevealAsync(BaccaratLive, session, bankerOverAPair, Ct);
        var shown = await ReceiveBaccaratAsync(back, frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() == "showResults");
        Assert.Equal(bankerOverAPair, shown["result"]!.GetValue<string>());
        Assert.Equal("""{"P":["s1v5","s3v5"],"B":["s3v1","s2v7"]}""", shown["cards"]!.ToJsonString());
        Assert.False(shown.ContainsKey("timer"));
        Assert.Equal(
            $$$"""{"code":104,"roundId":"77778-{{{session}}}","tableId":"77778","result":"{{{bankerOverAPair}}}","win_options":["banker","player_pair"],"isJackpot":false,"win":{"banker":39000,"player_pair":260000}}""",
            (await ReceiveC5Async(back, code: 104)).ToJsonString());
        Assert.Equal(Grant - 90_000 + 39_000 + 260_000, await MainBalanceAsync(host, "bcr001"));
        Assert.Equal("""{}""", (await ReceiveBaccaratAsync(other, frame => frame["code"]!.GetValue<int>() == 104))["win"]!.ToJsonString());
        Assert.Equal(Grant - 10_000, await MainBalanceAsync(host, "bcr002"));

        // The page's win ranking, on the game host: the day's real winner, Alice +209 000.
        using (var web = host.Server.CreateClient())
        {
            Assert.Equal(
                """{"status":0,"code":0,"data":[{"displayName":"bcrshow1","total":209000}]}""",
                await web.GetStringAsync(new Uri("/api100/gameapi/public/ranking?gameId=324", UriKind.Relative), Ct));
        }

        // The page's popup: its own bets of the round, gate by gate, what each brought back with the stake.
        await SendC5Async(back, """{"code":211,"tableId":"77778","gameId":"bacca_77778"}""");
        var history = (await ReceiveC5Async(back, code: 106))["bets"]!.AsArray();
        Assert.Equal(
            ["banker:WIN:20000:39000", "tie:LOSE:50000:0", "player_pair:WIN:20000:260000"],
            history.Select(bet => $"{bet!["betOption"]!.GetValue<string>()}:{bet["status"]!.GetValue<string>()}:{bet["betAmount"]!.GetValue<long>()}:{bet["winAmount"]!.GetValue<long>()}"));
        Assert.All(history, bet => Assert.Equal((session, bankerOverAPair), (bet!["roundNumber"]!.GetValue<long>(), bet["roundResult"]!.GetValue<string>())));

        // The jackpot's popups read the core's record of the table's pops: none yet, an empty page.
        const string jackpotPage = """{"code":219,"gameId":"bacca_77778","tableId":"77778","page":1,"pageSize":4}""";
        await SendC5Async(back, jackpotPage);
        Assert.Equal("""{"count":0,"docs":[]}""", (await ReceiveC5Async(back, code: 117))["history"]!.ToJsonString());

        await SendC5Async(back, $$"""{"code":220,"gameId":"bacca_77778","tableId":"77778","roundId":"{{session}}","includesPlayerBets":true,"onlyJackpotWinners":true,"playerBetsPageSize":7,"playerBetsPage":1}""");
        Assert.Equal("""[]""", (await ReceiveC5Async(back, code: 118))["detail"]!["players"]!["docs"]!.ToJsonString());

        // Our chat room, the one the opening named: a line comes back to the whole room; a line longer than the page's box is refused.
        using var aliceChat = await ChatAsync(host, await TicketOfAsync(host, alice), "baccarat_77778");
        using var bobChat = await ChatAsync(host, await TicketOfAsync(host, bob), "baccarat_77778");
        foreach (var chat in new[] { aliceChat, bobChat })
        {
            await SendC5Async(chat, """{"type":"FRONT_ROOM_DATA"}""");
            await ReceiveChatAsync(chat, "BACK_ROOM_DATA");
        }

        await SendC5Async(bobChat, """{"type":"FRONT_MESSAGE","gameId":"bacca_77778","body":{"message":"Cái về đi ae","senderUserId":"bcrshow2","type":"MESSAGE"}}""");
        Assert.Equal("BACK_MESSAGE bcrshow2 MESSAGE Cái về đi ae", ChatLineOf(await ReceiveChatAsync(aliceChat, "BACK_MESSAGE")));
        Assert.Equal("BACK_MESSAGE bcrshow2 MESSAGE Cái về đi ae", ChatLineOf(await ReceiveChatAsync(bobChat, "BACK_MESSAGE")));
        await SendC5Async(aliceChat, $$$"""{"type":"FRONT_MESSAGE","gameId":"bacca_77778","body":{"message":"{{{new string('a', 101)}}}","senderUserId":"bcrshow1","type":"MESSAGE"}}""");
        Assert.Equal("MESSAGE_LENGTH_EXCEEDED", (await ReceiveChatAsync(aliceChat, "BACK_ERROR"))["body"]!["type"]!.GetValue<string>());

        // A tip, a gift of the page's, in real coins: the room is told who tipped what (the page reads its balance on its own line).
        var beforeTip = await MainBalanceAsync(host, "bcr001");
        await SendC5Async(back, """{"code":201,"roomId":"baccarat_77778","tableId":"77778","amount":10000,"gameId":"bacca_77778"}""");
        // owner 2026-11-17 (Live polish #1): the tip's label is the dealer it names (the fake feed's "Fake"), not the amount label.
        Assert.Equal("BACK_USER_EVENT bcrshow1 DEALER_TIPS 10000-Fake", ChatLineOf(await ReceiveChatAsync(bobChat, "BACK_USER_EVENT")));
        Assert.Equal("BACK_USER_EVENT bcrshow1 DEALER_TIPS 10000-Fake", ChatLineOf(await ReceiveChatAsync(aliceChat, "BACK_USER_EVENT")));
        Assert.Equal(beforeTip - 10_000, await MainBalanceAsync(host, "bcr001"));

        // Not one of the gifts; more than the wallet holds: refused, nothing moved.
        await SendC5Async(back, """{"code":201,"roomId":"baccarat_77778","tableId":"77778","amount":3000,"gameId":"bacca_77778"}""");
        Assert.Equal("Quà tặng không hợp lệ", (await ReceiveC5Async(back, code: 406))["message"]!.GetValue<string>());
        await SendC5Async(back, """{"code":201,"roomId":"baccarat_77778","tableId":"77778","amount":20000000,"gameId":"bacca_77778"}""");
        Assert.Equal("Số dư không đủ để tip!", (await ReceiveC5Async(back, code: 406))["message"]!.GetValue<string>());
        Assert.Equal(beforeTip - 10_000, await MainBalanceAsync(host, "bcr001"));

        // The day's tippers — an array, which is what opens the page's chat.
        await SendC5Async(back, """{"code":216,"tableId":"77778","gameId":"bacca_77778","type":"day","date":"2026-11-17"}""");
        Assert.Equal("""[{"displayName":"bcrshow1","amount":10000}]""", (await ReceiveC5Async(back, code: 114))["data"]!.ToJsonString());

        // A tie: the Player stake comes back, the tie pays ten.
        var tied = await NextBaccaratRoundAsync(feed, desk, back, session + 1);
        await SendC5Async(back, """{"code":200,"tableId":"77778","bets":[{"type":"player","amount":10000},{"type":"tie","amount":10000}],"gameId":"bacca_77778"}""");
        Assert.Equal("""{"code":103,"bets":{"player":10000,"tie":10000}}""", (await ReceiveC5Async(back, code: 103)).ToJsonString());
        var beforeTie = await MainBalanceAsync(host, "bcr001");
        await ShiftLiveRoundAsync(host, tied, TimeSpan.FromMinutes(2));
        await UntilLiveAsync(() => desk.TableOf(BaccaratLive)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == tied ? closed : null);
        await feed.RevealAsync(BaccaratLive, session + 1, "3-0-s1v6:s2v4:s3v12-s4v1:s3v12:s3v9-", Ct);
        Assert.Equal("""{"player":10000,"tie":100000}""", (await ReceiveBaccaratAsync(back, frame => frame["code"]!.GetValue<int>() == 104))["win"]!.ToJsonString());
        Assert.Equal(beforeTie + 110_000, await MainBalanceAsync(host, "bcr001"));

        // A result whose cards say the Banker won while it says the Player: no result of this game — the round is refunded, never shown.
        var contradicted = await NextBaccaratRoundAsync(feed, desk, back, session + 2);
        await SendC5Async(back, """{"code":200,"tableId":"77778","bets":[{"type":"player","amount":10000}],"gameId":"bacca_77778"}""");
        Assert.Equal("""{"code":103,"bets":{"player":10000}}""", (await ReceiveC5Async(back, code: 103)).ToJsonString());
        var beforeContradiction = await MainBalanceAsync(host, "bcr001");
        await ShiftLiveRoundAsync(host, contradicted, TimeSpan.FromMinutes(2));
        await UntilLiveAsync(() => desk.TableOf(BaccaratLive)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == contradicted ? closed : null);
        await feed.RevealAsync(BaccaratLive, session + 2, "1-0-s1v7:s4v6:s3v3-s3v11:s4v1:s2v7-", Ct);
        await UntilLiveAsync(() => desk.TableOf(BaccaratLive)?.Table.Round is { Status: LiveBetRoundStatus.Voided } voided && voided.Id == contradicted ? voided : null);
        Assert.Equal(beforeContradiction + 10_000, await MainBalanceAsync(host, "bcr001"));
        var afterwards = await ReceiveBaccaratAsync(back, frame => frame["code"]!.GetValue<int>() == 101 && frame["roundNumber"]!.GetValue<long>() == session + 2 && frame["state"]!.GetValue<string>() == "locked");
        Assert.False(afterwards.ContainsKey("result"));

        // A round the upstream said popped its jackpot (Player's natural nine on a king and a nine of hearts): the page is told so and plays
        // the jackpot. The core's step B (the owner, 2026-11-18: as 305/306) shares the pool the 104 froze (94 027 771) on the Player gate by
        // stake: alice is alone on it (the virtual table is off: no guest shown), so she is paid it all, beside her gate's return.
        const string kingNine = "1-0-s2v13:s2v9-s1v3:s4v4-";
        var popped = await NextBaccaratRoundAsync(feed, desk, back, session + 3);
        await SendC5Async(back, """{"code":200,"tableId":"77778","bets":[{"type":"player","amount":10000}],"gameId":"bacca_77778"}""");
        Assert.Equal("""{"code":103,"bets":{"player":10000}}""", (await ReceiveC5Async(back, code: 103)).ToJsonString());
        var beforePop = await MainBalanceAsync(host, "bcr001");
        await ShiftLiveRoundAsync(host, popped, TimeSpan.FromMinutes(2));
        await UntilLiveAsync(() => desk.TableOf(BaccaratLive)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == popped ? closed : null);
        await feed.RevealAsync(BaccaratLive, session + 3, kingNine, new LiveFakeJackpot(94_027_771, C5JackpotShape.SlotlessRaw), Ct);
        var poppedFinish = await ReceiveBaccaratAsync(back, frame => frame["code"]!.GetValue<int>() == 104 && frame["roundId"]!.GetValue<string>() == $"77778-{session + 3}");
        Assert.True(poppedFinish["isJackpot"]!.GetValue<bool>());
        Assert.Equal("""{"player":20000,"jackpot":94027771}""", poppedFinish["win"]!.ToJsonString());
        Assert.Equal(beforePop + 20_000 + 94_027_771, await MainBalanceAsync(host, "bcr001"));

        // The pop, recorded as the core's recorder does once the rules say the gate (step B): the history shows it, and 220 asks it back by
        // the id it was given (r004/C5BCRL_JackpotView.ts:117) — alice, the one of ours who shared it.
        await using (var record = host.Db.Admin.CreateCommand(
            $"INSERT INTO game.live_sunwin_pop (game_id, session_id, popped_at, jackpot, result_raw, jackpot_raw, gates) VALUES ({BaccaratLive}, {session + 3}, '2026-11-16T09:11:05.123Z', 94027771, '{kingNine}', '{C5JackpotShape.SlotlessRaw}', '{{1}}')"))
        {
            Assert.Equal(1, await record.ExecuteNonQueryAsync(Ct));
        }

        await SendC5Async(back, jackpotPage);
        Assert.Equal(
            $$$"""{"count":1,"docs":[{"id":"{{{session + 3}}}","number":{{{session + 3}}},"result":"{{{kingNine}}}","createdAt":"2026-11-16T09:11:05.123Z","jackpotProgressiveAmounts":{"jackpot":94027771}}]}""",
            (await ReceiveC5Async(back, code: 117))["history"]!.ToJsonString());
        await SendC5Async(back, $$"""{"code":220,"gameId":"bacca_77778","tableId":"77778","roundId":"{{session + 3}}","includesPlayerBets":true,"onlyJackpotWinners":true,"playerBetsPageSize":7,"playerBetsPage":1}""");
        Assert.Equal(
            """[{"displayName":"bcrshow1","betAmount":10000,"winJpAmount":94027771}]""",
            (await ReceiveC5Async(back, code: 118))["detail"]!["players"]!["docs"]!.ToJsonString());

        // The ledger agrees with the rounds and the tip: every live check clean.
        var report = await new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, null).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, v => v.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal)
                                                      || v.Check == ReconciliationCheck.NoRoundTransactionOutlivesItsRound);
    }

    /// <summary>The Dealer opens <paramref name="session"/>; the page is told it betting once our round of it is open. Our round's id.</summary>
    private static async Task<long> NextBaccaratRoundAsync(LiveFakeFeed feed, ILiveBetDesk desk, WebSocket page, long session)
    {
        await feed.OpenAsync(BaccaratLive, session, TimeSpan.FromMinutes(1), Ct);
        var round = (await UntilLiveAsync(() => desk.TableOf(BaccaratLive)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null)).Id;
        await ReceiveBaccaratAsync(page, frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() == "betting" && frame["roundNumber"]!.GetValue<long>() == session);
        return round;
    }

    /// <summary>The first frame <paramref name="wanted"/>, the ones before it skipped (a minute and a half of heartbeats at most).</summary>
    private static async Task<JsonObject> ReceiveBaccaratAsync(WebSocket socket, Func<JsonObject, bool> wanted)
    {
        for (var seen = 0; seen < 90; seen++)
        {
            var frame = await ReceiveC5Async(socket);
            if (wanted(frame))
            {
                return frame;
            }
        }

        throw new InvalidOperationException("No such frame in 90.");
    }
}
