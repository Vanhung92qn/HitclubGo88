using System.Net.WebSockets;
using System.Text.Json.Nodes;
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
/// Tài Xỉu Jackpot (327) end to end on the real game host, a real database and the Dealer faked by the core's feed
/// (docs/THIET-KE-TAI-XIU-JACKPOT.md §8): the page opens on its ticket and is told the table, bets on both sides of a pair and is answered after
/// the COMMIT, a second page sees our money and players on each gate, a page that comes back mid-round sees its bets, the round locks, the Dealer's
/// result shows in "starting" and pays 1.95 to the coin, the win ranking lists the day's real winner, the history answers, the room chats, a tip
/// moves real coins to the house and the room is told, the day's tippers rank, the next round's betting comes after a "starting", a refunded round
/// tells its result with nothing won, and the ledger reconciles. One host for all of it (each costs ~50 s to stop).
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const short TaiXiuJackpot = 327;

    [Fact]
    public async Task A_tai_xiu_jackpot_page_is_told_the_table_bets_is_paid_on_the_dealers_result_and_the_ledger_reconciles()
    {
        await using var host = await HostAsync(services: services => services.AddSingleton(TimeProvider.System));
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var alice = await host.SignUpAsync("txj001", "txjshow1");
        var bob = await host.SignUpAsync("txj002", "txjshow2");

        // A past result, while the game is still closed: the page's road must not start empty.
        var past = feed.NextSessionId();
        await feed.OpenAsync(TaiXiuJackpot, past, TimeSpan.FromMinutes(1), Ct);
        await feed.RevealAsync(TaiXiuJackpot, past, "1,1,5", Ct);
        await UntilLiveAsync(() => desk.TableOf(TaiXiuJackpot) is { Results: [{ } newest, ..] } table && newest.SessionId == past ? table : null);
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(TaiXiuJackpot, open: true, "the tests", "open for the tests", Ct));

        var session = past + 1;
        await feed.OpenAsync(TaiXiuJackpot, session, TimeSpan.FromMinutes(1), Ct);

        // The upstream's running jackpot, as the core's feed keeps it on the open Dealer round (V433): display only, on the page's frames.
        var mirror = new LiveRoundStore(host.Db.App);
        await mirror.RecordJackpotAsync(TaiXiuJackpot, session, new LiveJackpotSighting(Amount: 5_000_000_000), Ct);
        var round = (await UntilLiveAsync(() => desk.TableOf(TaiXiuJackpot)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null)).Id;

        // The opening: 100 in the page's own parameter order, then the round betting, its seconds to our close (the Dealer's minute less 3 s).
        using var page = await ConnectC5Async(host, $"?gameId=sb_77782&token={await TicketOfAsync(host, alice)}&tableId=77782");
        var initial = await ReceiveC5Async(page, code: 100);
        Assert.Equal(("txjshow1", session, "betting"), (initial["user"]!.GetValue<string>(), initial["roundNumber"]!.GetValue<long>(), initial["state"]!.GetValue<string>()));
        Assert.True(initial.ContainsKey("dealerName"));
        Assert.Equal($$"""[{"roundNumber":{{past}},"result":"1,1,5"}]""", initial["history"]!.ToJsonString());
        Assert.Equal("{}", initial["userBets"]!.ToJsonString());
        Assert.Equal("""{"big":0,"small":0,"even":0,"odd":0}""", initial["tableBets"]!.ToJsonString());
        var betting = await ReceiveC5Async(page, code: 101);
        Assert.Equal("betting", betting["state"]!.GetValue<string>());
        Assert.InRange(betting["timer"]!.GetValue<int>(), 45, 57);

        // Tài and Lẻ, then Xỉu too — both sides of a pair (the owner's Q3): the player's totals, after the COMMIT, as the ledger has them.
        await SendC5Async(page, """{"code":200,"tableId":"77782","gameId":"sb_77782","bets":[{"type":"big","amount":10000},{"type":"odd","amount":30000}]}""");
        Assert.Equal("""{"code":103,"bets":{"big":10000,"odd":30000}}""", (await ReceiveC5Async(page, code: 103)).ToJsonString());
        await SendC5Async(page, """{"code":200,"tableId":"77782","gameId":"sb_77782","bets":[{"type":"small","amount":20000}]}""");
        Assert.Equal("""{"code":103,"bets":{"big":10000,"small":20000,"odd":30000}}""", (await ReceiveC5Async(page, code: 103)).ToJsonString());
        Assert.Equal(Grant - 60_000, await MainBalanceAsync(host, "txj001"));

        // Refused bets move nothing: below the least (said, the page reads none of it); more than the wallet holds (the page's own 406).
        await SendC5Async(page, """{"code":200,"tableId":"77782","gameId":"sb_77782","bets":[{"type":"even","amount":5000}]}""");
        Assert.Equal("Cược tối thiểu 10K", (await ReceiveC5Async(page, code: 1))["message"]!.GetValue<string>());
        await SendC5Async(page, $$"""{"code":200,"tableId":"77782","gameId":"sb_77782","bets":[{"type":"even","amount":{{Grant}}}]}""");
        Assert.Equal("""{"code":406}""", (await ReceiveC5Async(page, code: 406)).ToJsonString());
        Assert.Equal(Grant - 60_000, await MainBalanceAsync(host, "txj001"));

        // A second page sees our players' money and number on each gate.
        using var other = await ConnectC5Async(host, $"?gameId=sb_77782&token={await TicketOfAsync(host, bob)}&tableId=77782");
        var seen = await ReceiveTaiXiuJackpotAsync(other, frame => frame["code"]!.GetValue<int>() == 101 && frame["tableBets"]!["odd"]!.GetValue<long>() == 30_000);
        Assert.Equal("""{"big":10000,"small":20000,"even":0,"odd":30000}""", seen["tableBets"]!.ToJsonString());
        Assert.Equal("""{"big":1,"small":1,"even":0,"odd":1}""", seen["tableBetsPlayers"]!.ToJsonString());
        await SendC5Async(other, """{"code":200,"tableId":"77782","gameId":"sb_77782","bets":[{"type":"even","amount":10000}]}""");
        Assert.Equal("""{"code":103,"bets":{"even":10000}}""", (await ReceiveTaiXiuJackpotAsync(other, frame => frame["code"]!.GetValue<int>() == 103)).ToJsonString());

        // Back mid-round: the opening shows the page its own bets.
        page.Abort();
        using var back = await ConnectC5Async(host, $"?gameId=sb_77782&token={await TicketOfAsync(host, alice)}&tableId=77782");
        Assert.Equal("""{"big":10000,"small":20000,"odd":30000}""", (await ReceiveC5Async(back, code: 100))["userBets"]!.ToJsonString());

        // Every frame this page reads from here on goes through OnBack, which keeps the states of its last two round updates, waited for or
        // skipped: what the page was in before the one waited for.
        string? lastState = null;
        string? stateBefore = null;
        Task<JsonObject> OnBack(Func<JsonObject, bool> wanted) => ReceiveTaiXiuJackpotAsync(back, frame =>
        {
            if (frame["code"]!.GetValue<int>() == 101)
            {
                stateBefore = lastState;
                lastState = frame["state"]!.GetValue<string>();
            }

            return wanted(frame);
        });

        // Our close: the round's window moved into the past; the driver closes it, the page stops betting.
        await ShiftLiveRoundAsync(host, round, TimeSpan.FromMinutes(2));
        var stopped = await OnBack(frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() is "locked" or "waiting");
        Assert.Equal(0, stopped["timer"]!.GetValue<int>());
        Assert.Equal(5_000_000_000, stopped["jackpotAmounts"]!["jackpot"]!.GetValue<long>());

        // The slot the Dealer's round stopped on, kept from the upstream's lock: the page's reels stop on it, the result frames carry it.
        await mirror.RecordJackpotAsync(TaiXiuJackpot, session, new LiveJackpotSighting(Raw: "1,1"), Ct);

        // The Dealer's result, 2-5-6 = 13: Tài and Lẻ. Shown in "starting" with it, then the win of each gate after the settlement (1.95, the
        // stake included), to the coin in the ledger. The other page, whose Chẵn lost, is told the result with nothing won.
        await feed.RevealAsync(TaiXiuJackpot, session, "2,5,6", Ct);
        var shown = await OnBack(frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() == "starting");
        Assert.Equal("2,5,6", shown["result"]!.GetValue<string>());
        Assert.Equal("""["1","1"]""", shown["jackpot"]!.ToJsonString());
        Assert.Equal(
            """{"code":104,"result":"2,5,6","isJackpot":false,"win_options":["big","odd"],"win":{"big":19500,"odd":58500},"jackpot":["1","1"]}""",
            (await OnBack(frame => frame["code"]!.GetValue<int>() == 104)).ToJsonString());
        Assert.Equal(Grant + 18_000, await MainBalanceAsync(host, "txj001"));
        Assert.Equal(
            """{"code":104,"result":"2,5,6","isJackpot":false,"win_options":["big","odd"],"win":{},"jackpot":["1","1"]}""",
            (await ReceiveTaiXiuJackpotAsync(other, frame => frame["code"]!.GetValue<int>() == 104)).ToJsonString());

        // The page's win ranking, on the game host (live-core-7): the day's real winner — Alice +18 000; Bob lost.
        using (var web = host.Server.CreateClient())
        {
            Assert.Equal(
                """{"status":0,"code":0,"data":[{"displayName":"txjshow1","total":18000}]}""",
                await web.GetStringAsync(new Uri("/api100/gameapi/public/ranking?gameId=327", UriKind.Relative), Ct));
        }

        // The page's bet history: its own bets of the round, a gate an entry, priced by the rules.
        await SendC5Async(back, """{"code":211,"tableId":"77782","gameId":"sb_77782"}""");
        var history = (await OnBack(frame => frame["code"]!.GetValue<int>() == 106))["bets"]!.AsArray();
        Assert.Equal(
            ["big:WIN:10000:19500", "small:LOSE:20000:0", "odd:WIN:30000:58500"],
            history.Select(bet => $"{bet!["betOption"]}:{bet["status"]}:{bet["betAmount"]}:{bet["winAmount"]}"));
        Assert.All(history, bet => Assert.Equal((session, "2,5,6"), (bet!["roundNumber"]!.GetValue<long>(), bet["roundResult"]!.GetValue<string>())));

        // Our chat room, the page's own: a line comes back to the whole room, its sender too; a line longer than the page's box is refused.
        using var aliceChat = await ChatAsync(host, await TicketOfAsync(host, alice), "sicbo_77782");
        using var bobChat = await ChatAsync(host, await TicketOfAsync(host, bob), "sicbo_77782");
        foreach (var chat in new[] { aliceChat, bobChat })
        {
            await SendC5Async(chat, """{"type":"FRONT_ROOM_DATA"}""");
            await ReceiveChatAsync(chat, "BACK_ROOM_DATA");
        }

        await SendC5Async(bobChat, """{"type":"FRONT_MESSAGE","body":{"senderUserId":"txjshow2","message":"Tài đi ae","type":"MESSAGE"}}""");
        Assert.Equal("BACK_MESSAGE txjshow2 MESSAGE Tài đi ae", ChatLineOf(await ReceiveChatAsync(aliceChat, "BACK_MESSAGE")));
        Assert.Equal("BACK_MESSAGE txjshow2 MESSAGE Tài đi ae", ChatLineOf(await ReceiveChatAsync(bobChat, "BACK_MESSAGE")));
        await SendC5Async(bobChat, $$$"""{"type":"FRONT_MESSAGE","body":{"senderUserId":"txjshow2","message":"{{{new string('a', 151)}}}","type":"MESSAGE"}}""");
        Assert.Equal("MESSAGE_LENGTH_EXCEEDED", (await ReceiveChatAsync(bobChat, "BACK_ERROR"))["body"]!["type"]!.GetValue<string>());

        // A tip, a gift of the page's, in real coins: 108 (the page reads its balance again), and the room is told who tipped what.
        await SendC5Async(back, """{"code":201,"tableId":"77782","roomId":"sicbo_77782","amount":10000,"gameId":"sb_77782"}""");
        Assert.Equal("""{"code":108}""", (await OnBack(frame => frame["code"]!.GetValue<int>() == 108)).ToJsonString());
        Assert.Equal(Grant + 8_000, await MainBalanceAsync(host, "txj001"));
        // owner 2026-11-17: the tip's label is the dealer it names (the fake feed's "Fake"), not the amount label.
        Assert.Equal("BACK_USER_EVENT txjshow1 DEALER_TIPS 10000-Fake", ChatLineOf(await ReceiveChatAsync(bobChat, "BACK_USER_EVENT")));

        // Not one of the gifts; more than the wallet holds (the page's own 413): refused, nothing moved.
        await SendC5Async(back, """{"code":201,"tableId":"77782","roomId":"sicbo_77782","amount":3000,"gameId":"sb_77782"}""");
        Assert.Equal("Quà tặng không hợp lệ", (await OnBack(frame => frame["code"]!.GetValue<int>() == 1))["message"]!.GetValue<string>());
        await SendC5Async(back, """{"code":201,"tableId":"77782","roomId":"sicbo_77782","amount":20000000,"gameId":"sb_77782"}""");
        Assert.Equal("""{"code":413}""", (await OnBack(frame => frame["code"]!.GetValue<int>() == 413)).ToJsonString());
        Assert.Equal(Grant + 8_000, await MainBalanceAsync(host, "txj001"));

        // The day's tippers; the jackpot history (no pop of ours before the core's step B of the C5 jackpot).
        await SendC5Async(back, """{"code":216,"type":"day","date":"2026-11-17"}""");
        Assert.Equal("""{"code":114,"data":[{"displayName":"txjshow1","amount":10000}]}""", (await OnBack(frame => frame["code"]!.GetValue<int>() == 114)).ToJsonString());
        await SendC5Async(back, """{"code":219,"tableId":"77782","page":1,"pageSize":5,"gameId":"sb_77782"}""");
        Assert.Equal("""{"code":117,"history":{"count":0,"docs":[]}}""", (await OnBack(frame => frame["code"]!.GetValue<int>() == 117)).ToJsonString());

        // The next round: its betting comes after a "starting" (the page clears the last round's labels and its "Ngưng cược" mark only there).
        var refunded = session + 1;
        await feed.OpenAsync(TaiXiuJackpot, refunded, TimeSpan.FromMinutes(1), Ct);
        var third = (await UntilLiveAsync(() => desk.TableOf(TaiXiuJackpot)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == refunded ? open : null)).Id;
        await OnBack(frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() == "betting"
            && frame["roundNumber"]!.GetValue<long>() == refunded);
        Assert.Equal("starting", stateBefore);

        // A round refunded by the operator: its result, when it comes, tells nothing won — and the balance is back.
        await SendC5Async(back, """{"code":200,"tableId":"77782","gameId":"sb_77782","bets":[{"type":"small","amount":10000}]}""");
        Assert.Equal("""{"code":103,"bets":{"small":10000}}""", (await OnBack(frame => frame["code"]!.GetValue<int>() == 103)).ToJsonString());
        Assert.Equal(Grant - 2_000, await MainBalanceAsync(host, "txj001"));
        await ShiftLiveRoundAsync(host, third, TimeSpan.FromMinutes(2));
        await UntilLiveAsync(() => desk.TableOf(TaiXiuJackpot)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == third ? closed : null);
        Assert.True(await host.Services.GetRequiredService<LiveBetStore>().VoidByOperatorAsync(third, "the tests", Ct));
        Assert.Equal(Grant + 8_000, await MainBalanceAsync(host, "txj001"));
        await feed.RevealAsync(TaiXiuJackpot, refunded, "3,3,3", Ct);
        Assert.Equal(
            """{"code":104,"result":"3,3,3","isJackpot":false,"win_options":["small","odd"],"win":{}}""",
            (await OnBack(frame => frame["code"]!.GetValue<int>() == 104)).ToJsonString());

        // The ledger agrees with the rounds and the tip: every live check clean.
        var report = await new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, null).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, v => v.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal)
                                                      || v.Check == ReconciliationCheck.NoRoundTransactionOutlivesItsRound);
    }

    /// <summary>The first frame <paramref name="wanted"/>, the ones before it skipped (a minute and a half of heartbeats at most).</summary>
    private static async Task<JsonObject> ReceiveTaiXiuJackpotAsync(WebSocket socket, Func<JsonObject, bool> wanted)
    {
        for (var seen = 0; seen < 120; seen++)
        {
            var frame = await ReceiveC5Async(socket);
            if (wanted(frame))
            {
                return frame;
            }
        }

        throw new InvalidOperationException("No such frame in 120.");
    }
}
