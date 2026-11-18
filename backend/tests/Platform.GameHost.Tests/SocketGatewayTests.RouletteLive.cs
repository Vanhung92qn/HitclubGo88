using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;

namespace Platform.GameHost.Tests;

/// <summary>
/// Roulette C5 (435) end to end on the real game host, a real database and the Dealer faked by the core's feed (docs/THIET-KE-ROULETTE-C5.md
/// §9): the page opens on its ticket and is told the table, bets on inside and outside gates and is answered after the COMMIT, the page's
/// 32-number guard and refusals move nothing, a second page sees our money on the table, a page back mid-round is told its bets after the
/// first 101, the Dealer locks its round before our close (live-core-11) — the page reads 'locked', then 'waiting' with the lucky numbers
/// once named, and a bet is refused though our round still reads open —, the Dealer's result with its lucky numbers shows and pays a lucky
/// straight bet its multiplier to the coin, the win ranking lists the day's winners, the history answers, the room chats, a tip moves real
/// coins and the room is told, the day's tippers rank, a refunded round tells nothing won, a result the rules cannot pay (a multiplier the
/// core keeps but the page's guide does not print) is refunded rather than paid on a guess, and the ledger reconciles.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const short RouletteLive = 435;

    private const string RouletteLiveQuery = "&tableId=77886&gameId=lctp_roulette_77886";

    [Fact]
    public async Task A_roulette_c5_page_is_told_the_table_bets_is_paid_its_lucky_multiplier_and_the_ledger_reconciles()
    {
        await using var host = await HostAsync(services: services => services.AddSingleton(TimeProvider.System));
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var alice = await host.SignUpAsync("rlc001", "rlcshow1");
        var bob = await host.SignUpAsync("rlc002", "rlcshow2");

        // A past result, while the game is still closed: the page's history and statistics read it.
        var past = feed.NextSessionId();
        await feed.OpenAsync(RouletteLive, past, TimeSpan.FromMinutes(1), Ct);
        await feed.RevealWithLightningAsync(RouletteLive, past, "7", "straight:7=50", Ct);
        await UntilLiveAsync(() => desk.TableOf(RouletteLive) is { Results: [{ } newest, ..] } table && newest.SessionId == past ? table : null);
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(RouletteLive, open: true, "the tests", "open for the tests", Ct));

        var session = past + 1;
        await feed.OpenAsync(RouletteLive, session, TimeSpan.FromMinutes(1), Ct);
        var round = (await UntilLiveAsync(() => desk.TableOf(RouletteLive)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null)).Id;

        // The page's own message budget (live-core-13): two messages a chip, up to 32 numbers — not the core's default.
        Assert.Equal(new C5MessageBudget(60, TimeSpan.FromMilliseconds(100)),
            host.Services.GetServices<IC5LiveGame>().Single(game => game.GameId == RouletteLive).MessageBudget);

        // The opening: 100, then the round betting, its seconds to our close (the Dealer's minute less the 3 s margin).
        using var page = await ConnectC5Async(host, $"?token={await TicketOfAsync(host, alice)}{RouletteLiveQuery}");
        Assert.Equal(
            $$$"""{"code":100,"gameId":"lctp_roulette_77886","tableId":"77886","user":"rlcshow1","balance":{{{Grant}}},"roundNumber":{{{session}}},"roundId":"77886-{{{session}}}","state":"betting","history":[""" +
            $$$"""{"roundId":"77886-{{{past}}}","roundNumber":{{{past}}},"result":"7","multipliers":{"straight:7":50}}],"players":0,"chatRoomId":"roulette_77886"}""",
            (await ReceiveC5Async(page, code: 100)).ToJsonString());
        var betting = await ReceiveC5Async(page, code: 101);
        Assert.Equal("betting", betting["state"]!.GetValue<string>());
        Assert.InRange(betting["timer"]!.GetValue<int>(), 50, 57);

        // A bet on four gates, inside and outside: the player's totals on each, then the balance — after the COMMIT, as the ledger has it.
        await SendC5Async(page, """{"code":200,"tableId":"77886","gameId":"lctp_roulette_77886","bets":[{"type":"straight:19","amount":10000},{"type":"split:16_19","amount":10000},{"type":"red","amount":50000},{"type":"black","amount":20000}]}""");
        Assert.Equal("""{"code":103,"bets":{"straight:19":10000,"split:16_19":10000,"red":50000,"black":20000}}""", (await ReceiveC5Async(page, code: 103)).ToJsonString());
        Assert.Equal($$"""{"code":102,"balance":{{Grant - 90_000}}}""", (await ReceiveC5Async(page, code: 102)).ToJsonString());
        Assert.Equal(Grant - 90_000, await MainBalanceAsync(host, "rlc001"));

        // The page's guard (RL3): 33 straight numbers with the one it holds ⇒ "Bet limit reached", nothing moved.
        var straights = string.Join(',', Enumerable.Range(20, 32).Select(n => $$"""{"type":"straight:{{n % 37}}","amount":10000}"""));
        await SendC5Async(page, $$"""{"code":200,"tableId":"77886","gameId":"lctp_roulette_77886","bets":[{{straights}}]}""");
        Assert.Equal("""{"code":407,"message":"Bet limit reached"}""", (await ReceiveC5Async(page, code: 407)).ToJsonString());

        // Refused bets move nothing: below the least; more than the wallet holds; a gate the page does not have.
        await SendC5Async(page, """{"code":200,"tableId":"77886","gameId":"lctp_roulette_77886","bets":[{"type":"odd","amount":5000}]}""");
        await ReceiveC5Async(page, code: 1);
        await SendC5Async(page, $$"""{"code":200,"tableId":"77886","gameId":"lctp_roulette_77886","bets":[{"type":"odd","amount":{{Grant}}}]}""");
        Assert.Equal("Số dư của bạn không đủ", (await ReceiveC5Async(page, code: 1))["message"]!.GetValue<string>());
        await SendC5Async(page, """{"code":200,"tableId":"77886","gameId":"lctp_roulette_77886","bets":[{"type":"trio:0_3_2","amount":10000}]}""");
        Assert.Equal("Cược không hợp lệ", (await ReceiveC5Async(page, code: 1))["message"]!.GetValue<string>());
        Assert.Equal(Grant - 90_000, await MainBalanceAsync(host, "rlc001"));

        // A second page sees our players' money on the table, and how many bet (the tables are read every 500 ms).
        using var other = await ConnectC5Async(host, $"?token={await TicketOfAsync(host, bob)}{RouletteLiveQuery}");
        var seen = await ReceiveRouletteAsync(other, frame => frame["code"]!.GetValue<int>() == 101 && frame["tableBets"]!["black"]?.GetValue<long>() == 20_000);
        Assert.Equal("""{"straight:19":10000,"split:16_19":10000,"red":50000,"black":20000}""", seen["tableBets"]!.ToJsonString());
        Assert.Equal(1, seen["players"]!.GetValue<int>());

        // The second player bets 10 000 on the 19 too.
        await SendC5Async(other, """{"code":200,"tableId":"77886","gameId":"lctp_roulette_77886","bets":[{"type":"straight:19","amount":10000}]}""");
        Assert.Equal("""{"code":103,"bets":{"straight:19":10000}}""", (await ReceiveRouletteAsync(other, frame => frame["code"]!.GetValue<int>() == 103)).ToJsonString());

        // Back mid-round: 100 (no bets of its own: the page reads none there), a 101, then its bets in a 103.
        page.Abort();
        using var back = await ConnectC5Async(host, $"?token={await TicketOfAsync(host, alice)}{RouletteLiveQuery}");
        Assert.False((await ReceiveC5Async(back, code: 100)).ContainsKey("userBets"));
        Assert.Equal(101, (await ReceiveC5Async(back))["code"]!.GetValue<int>());
        Assert.Equal("""{"code":103,"bets":{"straight:19":10000,"split:16_19":10000,"red":50000,"black":20000}}""", (await ReceiveC5Async(back)).ToJsonString());

        // The Dealer locks its round before our close (live-core-11): the page stops betting on the lock — 'locked' while the Dealer names
        // nothing, then 'waiting' with the lucky numbers once named —, and a bet is refused, nothing moved, though our round still reads open.
        Assert.True(await feed.LockAsync(RouletteLive, session, null, Ct));
        var locked = await ReceiveRouletteAsync(back, frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() == "locked");
        Assert.False(locked.ContainsKey("timer"));
        Assert.False(locked.ContainsKey("multipliers"));
        Assert.True(await feed.LockAsync(RouletteLive, session, "straight:19=200,straight:33=40", Ct));
        var waiting = await ReceiveRouletteAsync(back, frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() == "waiting");
        Assert.Equal("""{"straight:19":200,"straight:33":40}""", waiting["multipliers"]!.ToJsonString());
        Assert.False(waiting.ContainsKey("timer"));
        Assert.Equal(LiveBetRoundStatus.Open, desk.TableOf(RouletteLive)!.Table.Round!.Status);
        await SendC5Async(back, """{"code":200,"tableId":"77886","gameId":"lctp_roulette_77886","bets":[{"type":"straight:33","amount":10000}]}""");
        await ReceiveRouletteAsync(back, frame => frame["code"]!.GetValue<int>() == 1);
        Assert.Equal(Grant - 90_000, await MainBalanceAsync(host, "rlc001"));

        // Our close: the round's window moved into the past; the driver closes it, the page still reads 'waiting' with the lucky numbers.
        await ShiftLiveRoundAsync(host, round, TimeSpan.FromMinutes(2));
        await UntilLiveAsync(() => desk.TableOf(RouletteLive)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == round ? closed : null);
        Assert.Equal("waiting", (await ReceiveRouletteAsync(back, frame => frame["code"]!.GetValue<int>() == 101))["state"]!.GetValue<string>());

        // The Dealer's result: 19, a lucky number at ×200 — recorded with the multipliers of the frame that brought it. Shown with its lucky
        // numbers, then each gate's win after the settlement — the straight bet 200 stakes, the split 18, red 2 — then the balance.
        await feed.RevealWithLightningAsync(RouletteLive, session, "19", "straight:19=200,straight:33=40", Ct);
        var shown = await ReceiveRouletteAsync(back, frame => frame["code"]!.GetValue<int>() == 101 && frame["result"] is not null);
        Assert.Equal(("19", """{"straight:19":200,"straight:33":40}"""), (shown["result"]!.GetValue<string>(), shown["multipliers"]!.ToJsonString()));
        Assert.True(shown["state"]!.GetValue<string>() is "result" or "starting", shown.ToJsonString());
        Assert.Equal(
            $$$"""{"code":104,"gameId":"lctp_roulette_77886","roundId":"77886-{{{session}}}","tableId":"77886","result":"19","win_options":["straight:19","red","odd","high","dozen_2","column_1"],"win":{"straight:19":2000000,"split:16_19":180000,"red":100000}}""",
            (await ReceiveC5Async(back, code: 104)).ToJsonString());
        Assert.Equal($$"""{"code":102,"balance":{{Grant + 2_190_000}}}""", (await ReceiveC5Async(back, code: 102)).ToJsonString());
        Assert.Equal(Grant + 2_190_000, await MainBalanceAsync(host, "rlc001"));
        Assert.Equal("""{"straight:19":2000000}""", (await ReceiveRouletteAsync(other, frame => frame["code"]!.GetValue<int>() == 104))["win"]!.ToJsonString());
        Assert.Equal(Grant + 1_990_000, await MainBalanceAsync(host, "rlc002"));

        // The page's win ranking, on the game host (C5Ranking, a table of C5GameOptions.All): the day's real winners by net — Alice
        // +2 190 000, Bob +1 990 000 — and no racer (the virtual top is off here), though the lane's racers are the ranking's for game 435.
        Assert.Single(host.Services.GetServices<IC5VirtualRacers>(), racers => racers.GameId == RouletteLive);
        using (var web = host.Server.CreateClient())
        {
            Assert.Equal(
                """{"status":0,"code":0,"data":[{"displayName":"rlcshow1","total":2190000},{"displayName":"rlcshow2","total":1990000}]}""",
                await web.GetStringAsync(new Uri("/api100/gameapi/public/ranking?gameId=435", UriKind.Relative), Ct));
        }

        // The page's popup: its own bets of the round, priced gate by gate, the number as the result.
        await SendC5Async(back, """{"code":211,"tableId":"77886","gameId":"lctp_roulette_77886"}""");
        var history = (await ReceiveC5Async(back, code: 106))["bets"]!.AsArray();
        Assert.Equal(
            ["straight:19:WIN:10000:2000000", "split:16_19:WIN:10000:180000", "red:WIN:50000:100000", "black:LOSE:20000:0"],
            history.Select(bet => $"{bet!["betOption"]!.GetValue<string>()}:{bet["status"]!.GetValue<string>()}:{bet["betAmount"]!.GetValue<long>()}:{bet["winAmount"]!.GetValue<long>()}"));
        Assert.All(history, bet => Assert.Equal((session, "19"), (bet!["roundNumber"]!.GetValue<long>(), bet["roundResult"]!.GetValue<string>())));

        // Our chat room, the one the opening named: a line comes back to the whole room, its sender too.
        using var aliceChat = await ChatAsync(host, await TicketOfAsync(host, alice), "roulette_77886");
        using var bobChat = await ChatAsync(host, await TicketOfAsync(host, bob), "roulette_77886");
        foreach (var chat in new[] { aliceChat, bobChat })
        {
            await SendC5Async(chat, """{"type":"FRONT_ROOM_DATA"}""");
            await ReceiveChatAsync(chat, "BACK_ROOM_DATA");
        }

        await SendC5Async(bobChat, """{"type":"FRONT_MESSAGE","body":{"message":"Đỏ đi ae","senderUserId":"rlcshow2","type":"MESSAGE"}}""");
        Assert.Equal("BACK_MESSAGE rlcshow2 MESSAGE Đỏ đi ae", ChatLineOf(await ReceiveChatAsync(aliceChat, "BACK_MESSAGE")));
        Assert.Equal("BACK_MESSAGE rlcshow2 MESSAGE Đỏ đi ae", ChatLineOf(await ReceiveChatAsync(bobChat, "BACK_MESSAGE")));

        // A word longer than the page shows (8), a line longer than its box (40): refused to its sender alone.
        await SendC5Async(bobChat, """{"type":"FRONT_MESSAGE","body":{"message":"ngonnnnnn","senderUserId":"rlcshow2","type":"MESSAGE"}}""");
        Assert.Equal("MESSAGE_LENGTH_EXCEEDED", (await ReceiveChatAsync(bobChat, "BACK_ERROR"))["body"]!["type"]!.GetValue<string>());
        await SendC5Async(bobChat, """{"type":"FRONT_MESSAGE","body":{"message":"mot hai ba bon nam sau bay tam chin muoi x","senderUserId":"rlcshow2","type":"MESSAGE"}}""");
        Assert.Equal("MESSAGE_LENGTH_EXCEEDED", (await ReceiveChatAsync(bobChat, "BACK_ERROR"))["body"]!["type"]!.GetValue<string>());

        // A tip, a gift of the page's, in real coins: the balance after it — and the room is told who tipped which dealer.
        await SendC5Async(back, """{"amount":10000,"code":201,"roomId":"roulette_77886","tableId":"77886","gameId":"lctp_roulette_77886"}""");
        Assert.Equal($$"""{"code":102,"balance":{{Grant + 2_180_000}}}""", (await ReceiveC5Async(back, code: 102)).ToJsonString());
        Assert.Equal(Grant + 2_180_000, await MainBalanceAsync(host, "rlc001"));
        Assert.Equal("BACK_USER_EVENT rlcshow1 DEALER_TIPS 10000-Fake", ChatLineOf(await ReceiveChatAsync(bobChat, "BACK_USER_EVENT")));

        // Not one of the gifts: refused, nothing moved.
        await SendC5Async(back, """{"amount":3000,"code":201,"roomId":"roulette_77886","tableId":"77886","gameId":"lctp_roulette_77886"}""");
        Assert.Equal("Quà tặng không hợp lệ", (await ReceiveC5Async(back, code: 1))["message"]!.GetValue<string>());
        Assert.Equal(Grant + 2_180_000, await MainBalanceAsync(host, "rlc001"));

        // The day's tippers, as the page's ranking reads them.
        await SendC5Async(back, """{"code":216,"tableId":"77886","type":"day","date":"2026-11-18","gameId":"lctp_roulette_77886"}""");
        Assert.Equal("""{"code":114,"data":[{"displayName":"rlcshow1","amount":10000}]}""", (await ReceiveRouletteAsync(back, frame => frame["code"]!.GetValue<int>() == 114 && frame["data"]!.AsArray().Count > 0)).ToJsonString());

        // A round refunded by the operator: its result, when it comes, tells nothing won — and the refunded balance.
        var refunded = session + 1;
        await feed.OpenAsync(RouletteLive, refunded, TimeSpan.FromMinutes(1), Ct);
        var third = (await UntilLiveAsync(() => desk.TableOf(RouletteLive)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == refunded ? open : null)).Id;
        await ReceiveRouletteAsync(back, frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() == "betting");
        await SendC5Async(back, """{"code":200,"tableId":"77886","gameId":"lctp_roulette_77886","bets":[{"type":"dozen_3","amount":10000}]}""");
        Assert.Equal("""{"code":103,"bets":{"dozen_3":10000}}""", (await ReceiveRouletteAsync(back, frame => frame["code"]!.GetValue<int>() == 103)).ToJsonString());
        Assert.Equal(Grant + 2_170_000, await MainBalanceAsync(host, "rlc001"));
        await ShiftLiveRoundAsync(host, third, TimeSpan.FromMinutes(2));
        await UntilLiveAsync(() => desk.TableOf(RouletteLive)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == third ? closed : null);
        Assert.True(await host.Services.GetRequiredService<LiveBetStore>().VoidByOperatorAsync(third, "the tests", Ct));
        Assert.Equal(Grant + 2_180_000, await MainBalanceAsync(host, "rlc001"));
        await feed.RevealWithLightningAsync(RouletteLive, refunded, "30", "", Ct);
        Assert.Equal("{}", (await ReceiveRouletteAsync(back, frame => frame["code"]!.GetValue<int>() == 104))["win"]!.ToJsonString());

        // A result the rules cannot pay — a lucky multiplier the core keeps (1..10 000) but the page's guide does not print (30..1000) —: the
        // round is refunded, never paid on a guess.
        var bare = refunded + 1;
        await feed.OpenAsync(RouletteLive, bare, TimeSpan.FromMinutes(1), Ct);
        var fourth = (await UntilLiveAsync(() => desk.TableOf(RouletteLive)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == bare ? open : null)).Id;
        await ReceiveRouletteAsync(back, frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() == "betting" && frame["roundNumber"]!.GetValue<long>() == bare);
        await SendC5Async(back, """{"code":200,"tableId":"77886","gameId":"lctp_roulette_77886","bets":[{"type":"straight:12","amount":10000}]}""");
        await ReceiveRouletteAsync(back, frame => frame["code"]!.GetValue<int>() == 103);
        Assert.Equal(Grant + 2_170_000, await MainBalanceAsync(host, "rlc001"));
        await ShiftLiveRoundAsync(host, fourth, TimeSpan.FromMinutes(2));
        await UntilLiveAsync(() => desk.TableOf(RouletteLive)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == fourth ? closed : null);
        await feed.RevealWithLightningAsync(RouletteLive, bare, "12", "straight:12=2000", Ct);
        await UntilLiveAsync(() => desk.TableOf(RouletteLive)?.Table.Round is { Status: LiveBetRoundStatus.Voided } voided && voided.Id == fourth ? voided : null);
        Assert.Equal(Grant + 2_180_000, await MainBalanceAsync(host, "rlc001"));

        // The ledger agrees with the rounds and the tip: every live check clean.
        var report = await new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, null).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, v => v.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal)
                                                      || v.Check == ReconciliationCheck.NoRoundTransactionOutlivesItsRound);
    }

    /// <summary>The first frame <paramref name="wanted"/>, the ones before it skipped (a minute and a half of heartbeats at most).</summary>
    private static async Task<JsonObject> ReceiveRouletteAsync(WebSocket socket, Func<JsonObject, bool> wanted)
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
