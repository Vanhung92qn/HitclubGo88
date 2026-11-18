using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.Baccarat.LongBao;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;

namespace Platform.GameHost.Tests;

/// <summary>
/// Baccarat Long Bảo (328) end to end on the real game host, a real database and the Dealer faked by the core's feed
/// (docs/THIET-KE-BACCARAT-LONG-BAO.md §9, G2): the page opens on its ticket and is told the table (no lightning, both card strings always
/// there), bets on the new gates as it sends them (no gameId) and is answered after the COMMIT, refused bets move nothing, a second page sees
/// our money on the table, a page that comes back mid-round sees its bets, the round locks, the Dealer's result shows with its cards and pays
/// to the coin — the Banker's Dragon Bonus by its margin, a perfect pair —, the win ranking and the history answer, the room chats with the
/// page's 49-character line, a tip moves real coins to the house, a tie gives Player back, a result whose cards contradict it is refunded,
/// never shown, and its round ended for the page before the next, and the ledger reconciles. One host for all of it.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const short LongBao = 328;

    private const string LongBaoQuery = "&tableId=77779&gameId=bacca_77779";

    /// <summary>Player 10-K draws a 10 (0); the Banker's 3-3 of hearts (6) stands on a drawn 0: the Banker by 6, its pair a perfect one.</summary>
    private const string BankerBySixOnAPerfectPair =
        "s1v10-s4v13-s3v10|s2v3-s2v3|banker::1.95-banker_dragon:dragon_6:5-banker_pair::12-either_pair::6-perfect_pair:1_pair:25";

    [Fact]
    public async Task A_baccarat_long_bao_page_is_told_the_table_bets_is_paid_on_the_dealers_cards_and_the_ledger_reconciles()
    {
        const string past = "s4v12-s3v5-s1v12|s4v8-s2v8|banker::1.95-banker_pair::12-either_pair::6";
        Assert.NotNull(BaccaratLongBaoResult.TryRead(past));
        Assert.NotNull(BaccaratLongBaoResult.TryRead(BankerBySixOnAPerfectPair));

        await using var host = await HostAsync(services: services => services.AddSingleton(TimeProvider.System));
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var alice = await host.SignUpAsync("lgb001", "lgbshow1");
        var bob = await host.SignUpAsync("lgb002", "lgbshow2");

        // A past result, while the game is still closed, for the page's road.
        var pastSession = feed.NextSessionId();
        await feed.OpenAsync(LongBao, pastSession, TimeSpan.FromMinutes(1), Ct);
        await feed.RevealAsync(LongBao, pastSession, past, Ct);
        await UntilLiveAsync(() => desk.TableOf(LongBao) is { Results: [{ } newest, ..] } table && newest.SessionId == pastSession ? table : null);
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(LongBao, open: true, "the tests", "open for the tests", Ct));

        var session = pastSession + 1;
        await feed.OpenAsync(LongBao, session, TimeSpan.FromMinutes(1), Ct);
        var round = (await UntilLiveAsync(() => desk.TableOf(LongBao)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null)).Id;

        // The opening: 100 (its chat room, its road newest first, its bets), then the round betting to our close.
        using var page = await ConnectC5Async(host, $"?token={await TicketOfAsync(host, alice)}{LongBaoQuery}");
        var initial = await ReceiveC5Async(page, code: 100);
        Assert.Equal("lgbshow1", initial["user"]!.GetValue<string>());
        Assert.Equal("baccarat_77779", initial["chatRoomId"]!.GetValue<string>());
        Assert.Equal($$"""[{"result":"{{past}}","roundId":"77779-{{pastSession}}","roundNumber":{{pastSession}}}]""", initial["history"]!.ToJsonString());
        Assert.Equal("""{}""", initial["userBets"]!.ToJsonString());
        var betting = await ReceiveC5Async(page, code: 101);
        Assert.Equal("betting", betting["state"]!.GetValue<string>());
        Assert.InRange(betting["timer"]!.GetValue<int>(), 50, 57);
        Assert.Equal($"77779-{session}", betting["roundId"]!.GetValue<string>());
        Assert.Equal($"77779-{pastSession}", betting["lastRoundId"]!.GetValue<string>());
        Assert.Equal(("", ""), (betting["playerCards"]!.GetValue<string>(), betting["bankerCards"]!.GetValue<string>()));
        Assert.Equal("""{}""", betting["multipliers"]!.ToJsonString());
        Assert.Equal("""{}""", betting["tableBets"]!.ToJsonString());

        // A bet on four gates as the page sends it (no gameId): the player's totals, after the COMMIT, as the ledger has it.
        await SendC5Async(page, """{"code":200,"tableId":"77779","bets":[{"type":"banker","amount":10000},{"type":"banker_dragon","amount":20000},{"type":"either_pair","amount":10000},{"type":"perfect_pair","amount":10000}]}""");
        Assert.Equal(
            """{"code":103,"bets":{"banker":10000,"either_pair":10000,"perfect_pair":10000,"banker_dragon":20000}}""",
            (await ReceiveC5Async(page, code: 103)).ToJsonString());
        Assert.Equal(Grant - 50_000, await MainBalanceAsync(host, "lgb001"));

        // Refused bets move nothing, each said in the page's words (406, shown as it is).
        await SendC5Async(page, """{"code":200,"tableId":"77779","bets":[{"type":"player","amount":5000}]}""");
        Assert.Equal("Cược tối thiểu 10K", (await ReceiveC5Async(page, code: 406))["message"]!.GetValue<string>());
        await SendC5Async(page, $$"""{"code":200,"tableId":"77779","bets":[{"type":"player","amount":{{Grant}}}]}""");
        Assert.Equal("Số dư không đủ để đặt cược!", (await ReceiveC5Async(page, code: 406))["message"]!.GetValue<string>());
        await SendC5Async(page, """{"code":200,"tableId":"77779","bets":[{"type":"dragon","amount":10000}]}""");
        Assert.Equal("Cược không hợp lệ", (await ReceiveC5Async(page, code: 406))["message"]!.GetValue<string>());
        Assert.Equal(Grant - 50_000, await MainBalanceAsync(host, "lgb001"));

        // A second page sees our players' money on the table, and how many bet; then bets on the Player.
        using var other = await ConnectC5Async(host, $"?token={await TicketOfAsync(host, bob)}{LongBaoQuery}");
        var seen = await ReceiveBaccaratAsync(other, frame => frame["code"]!.GetValue<int>() == 101 && frame["tableBets"]!["banker_dragon"]?.GetValue<long>() == 20_000);
        Assert.Equal("""{"banker":10000,"either_pair":10000,"perfect_pair":10000,"banker_dragon":20000}""", seen["tableBets"]!.ToJsonString());
        Assert.Equal(1, seen["players"]!.GetValue<int>());
        await SendC5Async(other, """{"code":200,"tableId":"77779","bets":[{"type":"player","amount":10000}]}""");
        Assert.Equal("""{"code":103,"bets":{"player":10000}}""", (await ReceiveBaccaratAsync(other, frame => frame["code"]!.GetValue<int>() == 103)).ToJsonString());

        // Back mid-round: the opening shows the page its own bets.
        page.Abort();
        using var back = await ConnectC5Async(host, $"?token={await TicketOfAsync(host, alice)}{LongBaoQuery}");
        Assert.Equal(
            """{"banker":10000,"either_pair":10000,"perfect_pair":10000,"banker_dragon":20000}""",
            (await ReceiveC5Async(back, code: 100))["userBets"]!.ToJsonString());

        // Our close: the driver closes the round, the page reads locked — no timer, as the upstream's locked.
        await ShiftLiveRoundAsync(host, round, TimeSpan.FromMinutes(2));
        var locked = await ReceiveBaccaratAsync(back, frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() == "locked");
        Assert.False(locked.ContainsKey("timer"));

        // The Dealer: the Banker by 6 on a perfect pair. Shown with its cards as the page reads them, no timer; then each gate it paid.
        await feed.RevealAsync(LongBao, session, BankerBySixOnAPerfectPair, Ct);
        var shown = await ReceiveBaccaratAsync(back, frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() == "result");
        Assert.Equal(BankerBySixOnAPerfectPair, shown["result"]!.GetValue<string>());
        Assert.Equal(("s1v10-s4v13-s3v10", "s2v3-s2v3"), (shown["playerCards"]!.GetValue<string>(), shown["bankerCards"]!.GetValue<string>()));
        Assert.False(shown.ContainsKey("timer"));
        Assert.Equal(
            $$$"""{"code":104,"tableId":"77779","roundId":"77779-{{{session}}}","result":"{{{BankerBySixOnAPerfectPair}}}","cards":{"player":["s1v10","s4v13","s3v10"],"banker":["s2v3","s2v3"]},"win":{"banker":19500,"either_pair":60000,"perfect_pair":250000,"banker_dragon":100000},"win_options":["banker","banker_dragon:dragon_6","banker_pair","either_pair","perfect_pair:1_pair"],"multipliers":{}}""",
            (await ReceiveC5Async(back, code: 104)).ToJsonString());
        Assert.Equal(Grant - 50_000 + 429_500, await MainBalanceAsync(host, "lgb001"));
        Assert.Equal("""{}""", (await ReceiveBaccaratAsync(other, frame => frame["code"]!.GetValue<int>() == 104))["win"]!.ToJsonString());
        Assert.Equal(Grant - 10_000, await MainBalanceAsync(host, "lgb002"));

        // The page's win ranking, on the game host: the day's real winner, Alice +379 500.
        using (var web = host.Server.CreateClient())
        {
            Assert.Equal(
                """{"status":0,"code":0,"data":[{"displayName":"lgbshow1","total":379500}]}""",
                await web.GetStringAsync(new Uri("/api100/gameapi/public/ranking?gameId=328", UriKind.Relative), Ct));
        }

        // The page's popup: its own bets of the round, gate by gate, what each brought back with the stake.
        await SendC5Async(back, """{"code":211,"tableId":"77779"}""");
        var history = (await ReceiveC5Async(back, code: 106))["bets"]!.AsArray();
        Assert.Equal(
            ["banker:WIN:10000:19500", "either_pair:WIN:10000:60000", "perfect_pair:WIN:10000:250000", "banker_dragon:WIN:20000:100000"],
            history.Select(bet => $"{bet!["betOption"]!.GetValue<string>()}:{bet["status"]!.GetValue<string>()}:{bet["betAmount"]!.GetValue<long>()}:{bet["winAmount"]!.GetValue<long>()}"));
        Assert.All(history, bet => Assert.Equal((session, BankerBySixOnAPerfectPair), (bet!["roundNumber"]!.GetValue<long>(), bet["roundResult"]!.GetValue<string>())));

        // Our chat room, the one the opening named: a line comes back to the whole room; a line of 50 characters is refused (the page's own limit).
        using var aliceChat = await ChatAsync(host, await TicketOfAsync(host, alice), "baccarat_77779");
        using var bobChat = await ChatAsync(host, await TicketOfAsync(host, bob), "baccarat_77779");
        foreach (var chat in new[] { aliceChat, bobChat })
        {
            await SendC5Async(chat, """{"type":"FRONT_ROOM_DATA"}""");
            await ReceiveChatAsync(chat, "BACK_ROOM_DATA");
        }

        await SendC5Async(bobChat, """{"type":"FRONT_MESSAGE","body":{"message":"Long Bảo Cái về","senderUserId":"lgbshow2","type":"MESSAGE"}}""");
        Assert.Equal("BACK_MESSAGE lgbshow2 MESSAGE Long Bảo Cái về", ChatLineOf(await ReceiveChatAsync(aliceChat, "BACK_MESSAGE")));
        Assert.Equal("BACK_MESSAGE lgbshow2 MESSAGE Long Bảo Cái về", ChatLineOf(await ReceiveChatAsync(bobChat, "BACK_MESSAGE")));
        await SendC5Async(aliceChat, $$$"""{"type":"FRONT_MESSAGE","body":{"message":"{{{new string('a', 50)}}}","senderUserId":"lgbshow1","type":"MESSAGE"}}""");
        Assert.Equal("MESSAGE_LENGTH_EXCEEDED", (await ReceiveChatAsync(aliceChat, "BACK_ERROR"))["body"]!["type"]!.GetValue<string>());

        // A tip, a gift of the page's, in real coins: the room is told who tipped which dealer (the page reads its balance on its own line).
        var beforeTip = await MainBalanceAsync(host, "lgb001");
        await SendC5Async(back, """{"code":201,"roomId":"baccarat_77779","tableId":"77779","amount":10000}""");
        Assert.Equal("BACK_USER_EVENT lgbshow1 DEALER_TIPS 10000-Fake", ChatLineOf(await ReceiveChatAsync(bobChat, "BACK_USER_EVENT")));
        Assert.Equal(beforeTip - 10_000, await MainBalanceAsync(host, "lgb001"));
        await SendC5Async(back, """{"code":201,"roomId":"baccarat_77779","tableId":"77779","amount":3000}""");
        Assert.Equal("Quà tặng không hợp lệ", (await ReceiveC5Async(back, code: 406))["message"]!.GetValue<string>());
        Assert.Equal(beforeTip - 10_000, await MainBalanceAsync(host, "lgb001"));

        // The day's tippers — an array, which is what opens the page's chat.
        await SendC5Async(back, """{"code":216,"tableId":"77779","type":"day","gameId":"bacca_77779","date":"2026-11-18"}""");
        Assert.Equal("""[{"displayName":"lgbshow1","amount":10000}]""", (await ReceiveC5Async(back, code: 114))["data"]!.ToJsonString());

        // A tie not on naturals (6–6 on three cards each): the Player stake comes back, the tie pays nine, the Long Bảo loses.
        var tied = await NextLongBaoRoundAsync(feed, desk, back, session + 1);
        await SendC5Async(back, """{"code":200,"tableId":"77779","bets":[{"type":"player","amount":10000},{"type":"tie","amount":10000},{"type":"player_dragon","amount":10000}]}""");
        Assert.Equal("""{"code":103,"bets":{"player":10000,"tie":10000,"player_dragon":10000}}""", (await ReceiveC5Async(back, code: 103)).ToJsonString());
        var beforeTie = await MainBalanceAsync(host, "lgb001");
        await ShiftLiveRoundAsync(host, tied, TimeSpan.FromMinutes(2));
        await UntilLiveAsync(() => desk.TableOf(LongBao)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == tied ? closed : null);
        await feed.RevealAsync(LongBao, session + 1, "s1v11-s1v4-s2v2|s4v1-s2v2-s1v3|tie::9", Ct);
        Assert.Equal("""{"player":10000,"tie":90000}""", (await ReceiveBaccaratAsync(back, frame => frame["code"]!.GetValue<int>() == 104))["win"]!.ToJsonString());
        Assert.Equal(beforeTie + 100_000, await MainBalanceAsync(host, "lgb001"));

        // A result whose cards say the Banker won while it says the Player: no result of this game — the round is refunded, never shown;
        // when the next round opens, the page is told the refunded one ended (showResults), so it clears its table as after a 104.
        var contradicted = await NextLongBaoRoundAsync(feed, desk, back, session + 2);
        await SendC5Async(back, """{"code":200,"tableId":"77779","bets":[{"type":"player","amount":10000}]}""");
        Assert.Equal("""{"code":103,"bets":{"player":10000}}""", (await ReceiveC5Async(back, code: 103)).ToJsonString());
        var beforeContradiction = await MainBalanceAsync(host, "lgb001");
        await ShiftLiveRoundAsync(host, contradicted, TimeSpan.FromMinutes(2));
        await UntilLiveAsync(() => desk.TableOf(LongBao)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == contradicted ? closed : null);
        const string contradiction = "s4v12-s3v5-s1v12|s4v8-s2v8|player::2-banker_pair::12-either_pair::6";
        Assert.Equal("winner_disagrees", BaccaratLongBaoRules.Diagnose(contradiction)!.Code);
        await feed.RevealAsync(LongBao, session + 2, contradiction, Ct);
        await UntilLiveAsync(() => desk.TableOf(LongBao)?.Table.Round is { Status: LiveBetRoundStatus.Voided } voided && voided.Id == contradicted ? voided : null);
        Assert.Equal(beforeContradiction + 10_000, await MainBalanceAsync(host, "lgb001"));
        var afterwards = await ReceiveBaccaratAsync(back, frame => frame["code"]!.GetValue<int>() == 101 && frame["roundNumber"]!.GetValue<long>() == session + 2 && frame["state"]!.GetValue<string>() == "locked");
        Assert.False(afterwards.ContainsKey("result"));

        await feed.OpenAsync(LongBao, session + 3, TimeSpan.FromMinutes(1), Ct);
        var ended = await ReceiveBaccaratAsync(back, frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() != "locked");
        Assert.Equal(("showResults", session + 2), (ended["state"]!.GetValue<string>(), ended["roundNumber"]!.GetValue<long>()));
        Assert.DoesNotContain(
            ended["lastRoundId"]!.GetValue<string>().Split('-')[1], ended["roundId"]!.GetValue<string>().Split('-')[1], StringComparison.Ordinal);
        var next = await ReceiveBaccaratAsync(back, frame => frame["code"]!.GetValue<int>() == 101);
        Assert.Equal(("betting", session + 3), (next["state"]!.GetValue<string>(), next["roundNumber"]!.GetValue<long>()));

        // The ledger agrees with the rounds and the tip: every live check clean.
        var report = await new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, null).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, v => v.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal)
                                                      || v.Check == ReconciliationCheck.NoRoundTransactionOutlivesItsRound);
    }

    /// <summary>The Dealer opens <paramref name="session"/>; the page is told it betting once our round of it is open. Our round's id.</summary>
    private static async Task<long> NextLongBaoRoundAsync(LiveFakeFeed feed, ILiveBetDesk desk, WebSocket page, long session)
    {
        await feed.OpenAsync(LongBao, session, TimeSpan.FromMinutes(1), Ct);
        var round = (await UntilLiveAsync(() => desk.TableOf(LongBao)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null)).Id;
        await ReceiveBaccaratAsync(page, frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() == "betting" && frame["roundNumber"]!.GetValue<long>() == session);
        return round;
    }
}
