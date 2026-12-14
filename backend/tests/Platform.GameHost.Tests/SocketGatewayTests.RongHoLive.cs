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
/// Rồng Hổ Live (320) end to end on the real game host, a real database and the Dealer faked by the core's feed (docs/THIET-KE-RONG-HO-LIVE.md
/// §8): the page opens on its ticket and is told the table, bets and is answered after the COMMIT (406 when short of coins), a second page sees
/// our money on the table, a page that comes back mid-round sees its bets, the round locks with ONE locked then waiting, a suited tie shows its
/// one result frame then 104 paying Hoà 11×, Hoà đồng hoa 51× and Rồng half to the coin, the gap after it is starting, the next round starts
/// with a starting before its betting, the history answers, the room chats, a tip moves real coins to the house (108) and the room is told,
/// the day's tippers rank, a refunded round tells its result with nothing won, and the ledger reconciles. One host for all of it.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const short RongHoLive = 320;

    [Fact]
    public async Task A_rong_ho_live_page_is_told_the_table_bets_is_paid_on_the_dealers_result_and_the_ledger_reconciles()
    {
        await using var host = await HostAsync(services: services => services.AddSingleton(TimeProvider.System));
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var alice = await host.SignUpAsync("rhl001", "rhlshow1");
        var bob = await host.SignUpAsync("rhl002", "rhlshow2");

        // A past result, while the game is still closed: the page's road is drawn from the Dealer's results.
        var past = feed.NextSessionId();
        await feed.OpenAsync(RongHoLive, past, TimeSpan.FromMinutes(1), Ct);
        await feed.RevealAsync(RongHoLive, past, "dragon", Ct);
        await UntilLiveAsync(() => desk.TableOf(RongHoLive) is { Results: [{ } newest, ..] } table && newest.SessionId == past ? table : null);
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(RongHoLive, open: true, "the tests", "open for the tests", Ct));

        var session = past + 1;
        await feed.OpenAsync(RongHoLive, session, TimeSpan.FromMinutes(1), Ct);
        var round = (await UntilLiveAsync(() => desk.TableOf(RongHoLive)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null)).Id;

        // The opening: 100 (no balance: the page reads it over REST), then the round betting, its seconds to our close.
        using var page = await ConnectC5Async(host, $"?gameId=dt_314&token={await TicketOfAsync(host, alice)}&tableId=314");
        Assert.Equal(
            $$$"""{"code":100,"tableId":"314","user":"rhlshow1","roundNumber":{{{session}}},"roundId":"{{{session}}}","dealerName":"Fake","players":0,"history":[{"roundId":"{{{past}}}","roundNumber":{{{past}}},"result":"dragon"}],"userBets":{}}""",
            (await ReceiveC5Async(page, code: 100)).ToJsonString());
        var betting = await ReceiveC5Async(page, code: 101);
        Assert.Equal("betting", betting["state"]!.GetValue<string>());
        Assert.InRange(betting["timer"]!.GetValue<int>(), 50, 57);

        // Two gates in one request: the player's totals on each, after the COMMIT, as the ledger has them.
        await SendC5Async(page, """{"code":200,"tableId":"314","gameId":"dt_314","bets":[{"type":"dragon","amount":100000},{"type":"tie","amount":10000}]}""");
        Assert.Equal("""{"code":103,"bets":{"dragon":100000,"tie":10000}}""", (await ReceiveC5Async(page, code: 103)).ToJsonString());
        Assert.Equal(Grant - 110_000, await MainBalanceAsync(host, "rhl001"));
        await SendC5Async(page, """{"code":200,"tableId":"314","gameId":"dt_314","bets":[{"type":"dragon","amount":10000}]}""");
        Assert.Equal("""{"code":103,"bets":{"dragon":110000,"tie":10000}}""", (await ReceiveC5Async(page, code: 103)).ToJsonString());

        // Refused bets move nothing: more than the wallet holds is the page's 406; below the least, a frame the page does not read.
        await SendC5Async(page, $$"""{"code":200,"tableId":"314","gameId":"dt_314","bets":[{"type":"tiger","amount":{{Grant}}}]}""");
        Assert.Equal("""{"code":406}""", (await ReceiveC5Async(page, code: 406)).ToJsonString());
        await SendC5Async(page, """{"code":200,"tableId":"314","gameId":"dt_314","bets":[{"type":"tiger","amount":5000}]}""");
        await ReceiveC5Async(page, code: 1);
        Assert.Equal(Grant - 120_000, await MainBalanceAsync(host, "rhl001"));

        // A second page sees our players' money on the table, and how many bet; its player bets on Hoà đồng hoa. The table is read again every
        // 500 ms: one read between the two bets above shows Rồng at 100,000 — the page waits for the read that holds both.
        using var other = await ConnectC5Async(host, $"?gameId=dt_314&token={await TicketOfAsync(host, bob)}&tableId=314");
        var seen = await ReceiveRongHoAsync(other, frame => Is(frame, 101) && frame["tableBets"]?["dragon"]?.GetValue<long>() == 110_000);
        Assert.Equal(("""{"dragon":110000,"tie":10000}""", 1), (seen["tableBets"]!.ToJsonString(), seen["players"]!.GetValue<int>()));
        await SendC5Async(other, """{"code":200,"tableId":"314","gameId":"dt_314","bets":[{"type":"suited_tie","amount":10000}]}""");
        Assert.Equal("""{"code":103,"bets":{"suited_tie":10000}}""", (await ReceiveRongHoAsync(other, frame => Is(frame, 103))).ToJsonString());

        // Back mid-round: the opening shows the page its own bets.
        page.Abort();
        using var back = await ConnectC5Async(host, $"?gameId=dt_314&token={await TicketOfAsync(host, alice)}&tableId=314");
        Assert.Equal("""{"dragon":110000,"tie":10000}""", (await ReceiveC5Async(back, code: 100))["userBets"]!.ToJsonString());

        // Our close: the driver closes the round; the page is told locked ONCE (it says "Ngưng cược" at each), then waiting.
        await ShiftLiveRoundAsync(host, round, TimeSpan.FromMinutes(2));
        var locked = await ReceiveRongHoAsync(back, frame => Is(frame, 101) && frame["state"]!.GetValue<string>() == "locked");
        Assert.False(locked.ContainsKey("timer"));
        var after = await ReceiveC5Async(back, code: 101);
        Assert.Equal(("waiting", 0), (after["state"]!.GetValue<string>(), after["timer"]!.GetValue<int>()));
        Assert.Equal("waiting", (await ReceiveC5Async(back, code: 101))["state"]!.GetValue<string>());

        // The Dealer's suited tie: the one result frame, then 104 — Rồng half back, Hoà 11×, after the settlement — then the gap, starting.
        await feed.RevealAsync(RongHoLive, session, "suited_tie", Ct);
        var result = await ReceiveRongHoAsync(back, frame => Is(frame, 101) && frame["state"]!.GetValue<string>() is "result");
        Assert.Equal("suited_tie", result["result"]!.GetValue<string>());
        Assert.Equal(
            $$$"""{"code":104,"tableId":"314","roundId":"{{{session}}}","result":"suited_tie","win":{"dragon":55000,"tie":110000}}""",
            (await ReceiveC5Async(back)).ToJsonString());
        Assert.Equal("starting", (await ReceiveC5Async(back, code: 101))["state"]!.GetValue<string>());
        Assert.Equal(Grant - 120_000 + 165_000, await MainBalanceAsync(host, "rhl001"));
        Assert.Equal(
            $$$"""{"code":104,"tableId":"314","roundId":"{{{session}}}","result":"suited_tie","win":{"suited_tie":510000}}""",
            (await ReceiveRongHoAsync(other, frame => Is(frame, 104))).ToJsonString());
        Assert.Equal(Grant - 10_000 + 510_000, await MainBalanceAsync(host, "rhl002"));

        // The page's popup: its own bets of the round, priced gate by gate (the stake included).
        await SendC5Async(back, """{"code":211,"tableId":"314","gameId":"dt_314"}""");
        var history = (await ReceiveC5Async(back, code: 106))["bets"]!.AsArray();
        Assert.Equal(
            ["dragon:110000:55000:suited_tie", "tie:10000:110000:suited_tie"],
            history.Select(bet => $"{bet!["betOption"]}:{bet["betAmount"]}:{bet["winAmount"]}:{bet["roundResult"]}"));
        Assert.All(history, bet => Assert.Equal(session, bet!["roundNumber"]!.GetValue<long>()));

        // Our chat room, the one the bundle's CONFIG names: a line comes back to the whole room, its sender too.
        using var aliceChat = await ChatAsync(host, await TicketOfAsync(host, alice), "dragontiger_314");
        using var bobChat = await ChatAsync(host, await TicketOfAsync(host, bob), "dragontiger_314");
        foreach (var chat in new[] { aliceChat, bobChat })
        {
            await SendC5Async(chat, """{"type":"FRONT_ROOM_DATA"}""");
            await ReceiveChatAsync(chat, "BACK_ROOM_DATA");
        }

        await SendC5Async(bobChat, """{"type":"FRONT_MESSAGE","body":{"senderUserId":"rhlshow2","message":"Hoà đồng hoa ngon","type":"MESSAGE"}}""");
        Assert.Equal("BACK_MESSAGE rhlshow2 MESSAGE Hoà đồng hoa ngon", ChatLineOf(await ReceiveChatAsync(aliceChat, "BACK_MESSAGE")));
        Assert.Equal("BACK_MESSAGE rhlshow2 MESSAGE Hoà đồng hoa ngon", ChatLineOf(await ReceiveChatAsync(bobChat, "BACK_MESSAGE")));

        // A tip, a gift of the page's, in real coins: 108 (the page reads its balance), and the room is told who tipped what.
        var beforeTip = await MainBalanceAsync(host, "rhl001");
        await SendC5Async(back, """{"code":201,"tableId":"314","roomId":"dragontiger_314","amount":10000,"gameId":"dt_314"}""");
        Assert.Equal("""{"code":108}""", (await ReceiveC5Async(back, code: 108)).ToJsonString());
        Assert.Equal(beforeTip - 10_000, await MainBalanceAsync(host, "rhl001"));
        // owner 2026-11-17: the tip's label is the dealer it names (the fake feed's "Fake"), not the amount label.
        Assert.Equal("BACK_USER_EVENT rhlshow1 DEALER_TIPS 10000-Fake", ChatLineOf(await ReceiveChatAsync(bobChat, "BACK_USER_EVENT")));

        // Not one of the gifts ⇒ 412; more than the wallet holds ⇒ 413; nothing moved.
        await SendC5Async(back, """{"code":201,"tableId":"314","roomId":"dragontiger_314","amount":3000,"gameId":"dt_314"}""");
        await ReceiveC5Async(back, code: 412);
        await SendC5Async(back, """{"code":201,"tableId":"314","roomId":"dragontiger_314","amount":20000000,"gameId":"dt_314"}""");
        await ReceiveC5Async(back, code: 413);
        Assert.Equal(beforeTip - 10_000, await MainBalanceAsync(host, "rhl001"));

        // The day's tippers, as the page's ranking reads them.
        await SendC5Async(back, """{"code":216,"type":"day","date":"2026-11-17","tableId":"314","gameId":"dt_314"}""");
        Assert.Equal("""{"code":114,"data":[{"displayName":"rhlshow1","amount":10000}]}""", (await ReceiveC5Async(back, code: 114)).ToJsonString());

        // The next round: the page is told starting before its betting (it clears last round's bets only then) — then a bet, refunded by the
        // operator: its result, when it comes, tells nothing won.
        var refunded = session + 1;
        await feed.OpenAsync(RongHoLive, refunded, TimeSpan.FromMinutes(1), Ct);
        var third = (await UntilLiveAsync(() => desk.TableOf(RongHoLive)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == refunded ? open : null)).Id;
        var states = new List<string>();
        await ReceiveRongHoAsync(back, frame =>
        {
            if (Is(frame, 101))
            {
                states.Add($"{frame["roundNumber"]}:{frame["state"]}");
            }

            return Is(frame, 101) && frame["state"]!.GetValue<string>() == "betting";
        });
        // The gap's first starting was read above, right after the 104: what comes before the next round's betting is only more of it.
        Assert.Equal($"{refunded}:betting", states[^1]);
        Assert.All(states[..^1], state => Assert.Equal($"{session}:starting", state));
        await SendC5Async(back, """{"code":200,"tableId":"314","gameId":"dt_314","bets":[{"type":"tiger","amount":10000}]}""");
        Assert.Equal("""{"code":103,"bets":{"tiger":10000}}""", (await ReceiveC5Async(back, code: 103)).ToJsonString());
        await ShiftLiveRoundAsync(host, third, TimeSpan.FromMinutes(2));
        await UntilLiveAsync(() => desk.TableOf(RongHoLive)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == third ? closed : null);
        Assert.True(await host.Services.GetRequiredService<LiveBetStore>().VoidByOperatorAsync(third, "the tests", Ct));
        Assert.Equal(beforeTip - 10_000, await MainBalanceAsync(host, "rhl001"));
        await feed.RevealAsync(RongHoLive, refunded, "tiger", Ct);
        Assert.Equal(
            $$$"""{"code":104,"tableId":"314","roundId":"{{{refunded}}}","result":"tiger","win":{}}""",
            (await ReceiveRongHoAsync(back, frame => Is(frame, 104))).ToJsonString());

        // The ledger agrees with the rounds and the tip: every live check clean.
        var report = await new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, null).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, v => v.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal)
                                                      || v.Check == ReconciliationCheck.NoRoundTransactionOutlivesItsRound);
    }

    private static bool Is(JsonObject frame, int code) => frame["code"]!.GetValue<int>() == code;

    /// <summary>The first frame <paramref name="wanted"/>, the ones before it skipped (a minute and a half of heartbeats at most).</summary>
    private static async Task<JsonObject> ReceiveRongHoAsync(WebSocket socket, Func<JsonObject, bool> wanted)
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
