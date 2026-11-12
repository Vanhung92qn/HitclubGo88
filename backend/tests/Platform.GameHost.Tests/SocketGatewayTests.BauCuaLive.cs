using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.GameHost.Games.BauCua.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bầu Cua Live (323) end to end on the real game host, a real database and the Dealer faked by the core's feed (docs/THIET-KE-BAU-CUA-LIVE.md
/// §8): the page opens on its ticket and is told the table, bets and is answered after the COMMIT, a second page sees our money on the table,
/// a page that comes back mid-round sees its bets, the round locks, the Dealer's result shows and pays to the coin, the history and the
/// ranking answer, a tip moves nothing (yet), a refunded round tells its result with nothing won, and the ledger reconciles. One host for
/// all of it (each costs ~50 s to stop).
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const short BauCuaLive = 323;

    /// <summary>The round's three bets as the page's bet history must show them (gate order; what each brought back).</summary>
    private static readonly string[] BauCuaLiveHistory = ["deer:LOSE:60000:0", "chicken:WIN:10000:30000", "crab:WIN:20000:40000"];

    [Fact]
    public async Task A_bau_cua_live_page_is_told_the_table_bets_is_paid_on_the_dealers_result_and_the_ledger_reconciles()
    {
        await using var host = await HostAsync(services: services =>
        {
            // The tables' sweep, the driver and the heartbeat on real time: this test moves no clock. The game is the lane's own, as
            // LiveGameCatalog registers it, with its real rules.
            services.AddSingleton(TimeProvider.System);
        });
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var alice = await host.SignUpAsync("bcl001", "bclshow1");
        var bob = await host.SignUpAsync("bcl002", "bclshow2");

        // A past result, while the game is still closed: the page's history must not be empty (C5BCLRoundHistoryPanel.ts:243).
        var past = feed.NextSessionId();
        await feed.OpenAsync(BauCuaLive, past, TimeSpan.FromMinutes(1), Ct);
        await feed.RevealAsync(BauCuaLive, past, "gourd-gourd-chicken", Ct);
        // The tables read the results again only while the newest Dealer round has its own (LiveTables.ReadAsync): the Dealer shows a
        // result for seconds before its next round, so a host always sees it — this test waits for it, as the next round comes at once.
        await UntilLiveAsync(() => desk.TableOf(BauCuaLive) is { Results: [{ } newest, ..] } table && newest.SessionId == past ? table : null);
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(BauCuaLive, open: true, "the tests", "open for the tests", Ct));

        var session = past + 1;
        await feed.OpenAsync(BauCuaLive, session, TimeSpan.FromMinutes(1), Ct);
        var round = (await UntilLiveAsync(() => desk.TableOf(BauCuaLive)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null)).Id;

        // The opening: 100, then the round betting, its seconds to our close (the Dealer's minute less the 3 s margin).
        using var page = await ConnectC5Async(host, $"?token={await TicketOfAsync(host, alice)}&tableId=77784&gameId=bc_77784");
        var initial = await ReceiveC5Async(page, code: 100);
        Assert.Equal(
            $$$"""{"code":100,"user":"bclshow1","balance":{{{Grant}}},"roundNumber":{{{session}}},"tableId":"77784","chatRoomId":"bau_cua_77784","history":[{"roundNumber":{{{past}}},"result":"gourd-gourd-chicken"}],"players":0,"userBets":{}}""",
            initial.ToJsonString());
        var betting = await ReceiveC5Async(page, code: 101);
        Assert.Equal("betting", betting["state"]!.GetValue<string>());
        Assert.InRange(betting["timer"]!.GetValue<int>(), 50, 57);

        // A bet on three animals: the player's totals on each gate, then the balance — after the COMMIT, as the ledger has it.
        await SendC5Async(page, """{"code":200,"tableId":"77784","bets":[{"type":"chicken","amount":10000},{"type":"crab","amount":20000},{"type":"deer","amount":50000}],"gameId":"bc_77784"}""");
        Assert.Equal("""{"code":103,"bets":{"deer":50000,"chicken":10000,"crab":20000}}""", (await ReceiveC5Async(page, code: 103)).ToJsonString());
        Assert.Equal($$"""{"code":102,"balance":{{Grant - 80_000}}}""", (await ReceiveC5Async(page, code: 102)).ToJsonString());
        Assert.Equal(Grant - 80_000, await MainBalanceAsync(host, "bcl001"));

        // Another bet on a gate it already holds: told its total there, not the line.
        await SendC5Async(page, """{"code":200,"tableId":"77784","bets":[{"type":"deer","amount":10000}],"gameId":"bc_77784"}""");
        Assert.Equal("""{"code":103,"bets":{"deer":60000,"chicken":10000,"crab":20000}}""", (await ReceiveC5Async(page, code: 103)).ToJsonString());
        Assert.Equal($$"""{"code":102,"balance":{{Grant - 90_000}}}""", (await ReceiveC5Async(page, code: 102)).ToJsonString());

        // Refused bets move nothing: below the least; more than the wallet holds.
        await SendC5Async(page, """{"code":200,"tableId":"77784","bets":[{"type":"fish","amount":5000}],"gameId":"bc_77784"}""");
        await ReceiveC5Async(page, code: 1);
        await SendC5Async(page, $$"""{"code":200,"tableId":"77784","bets":[{"type":"fish","amount":{{Grant}}}],"gameId":"bc_77784"}""");
        Assert.Equal("Số dư của bạn không đủ", (await ReceiveC5Async(page, code: 1))["message"]!.GetValue<string>());
        Assert.Equal(Grant - 90_000, await MainBalanceAsync(host, "bcl001"));

        // A second page sees our players' money on the table, and how many bet.
        using var other = await ConnectC5Async(host, $"?token={await TicketOfAsync(host, bob)}&tableId=77784&gameId=bc_77784");
        var seen = await ReceiveBauCuaAsync(other, frame => frame["code"]!.GetValue<int>() == 101 && frame["tableBets"]!.AsObject().Count == 3);
        Assert.Equal("""{"deer":60000,"chicken":10000,"crab":20000}""", seen["tableBets"]!.ToJsonString());
        Assert.Equal(1, seen["players"]!.GetValue<int>());

        // Back mid-round: the opening shows the page its own bets.
        page.Abort();
        using var back = await ConnectC5Async(host, $"?token={await TicketOfAsync(host, alice)}&tableId=77784&gameId=bc_77784");
        Assert.Equal("""{"deer":60000,"chicken":10000,"crab":20000}""", (await ReceiveC5Async(back, code: 100))["userBets"]!.ToJsonString());

        // Our close: the round's window moved into the past; the driver closes it, the page reads locked.
        await ShiftLiveRoundAsync(host, round, TimeSpan.FromMinutes(2));
        var locked = await ReceiveBauCuaAsync(back, frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() == "locked");
        Assert.False(locked.ContainsKey("timer"));

        // The Dealer's result: two chickens and a crab. Shown as an array, then the win of each gate after the settlement, then the balance.
        await feed.RevealAsync(BauCuaLive, session, "chicken-chicken-crab", Ct);
        var shown = await ReceiveBauCuaAsync(back, frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() == "showResults");
        Assert.Equal("""["chicken","chicken","crab"]""", shown["result"]!.ToJsonString());
        Assert.Equal("""{"code":104,"result":"chicken-chicken-crab","win":{"chicken":30000,"crab":40000}}""", (await ReceiveC5Async(back, code: 104)).ToJsonString());
        Assert.Equal($$"""{"code":102,"balance":{{Grant - 20_000}}}""", (await ReceiveC5Async(back, code: 102)).ToJsonString());
        Assert.Equal(Grant - 20_000, await MainBalanceAsync(host, "bcl001"));
        Assert.Equal("""{"code":104,"result":"chicken-chicken-crab","win":{}}""", (await ReceiveBauCuaAsync(other, frame => frame["code"]!.GetValue<int>() == 104)).ToJsonString());

        // The page's popups: its own bets of the round, priced gate by gate; the tip ranking; a tip moves nothing yet.
        await SendC5Async(back, """{"code":211,"tableId":"77784","gameId":"bc_77784"}""");
        var history = (await ReceiveC5Async(back, code: 106))["bets"]!.AsArray();
        Assert.Equal(
            BauCuaLiveHistory,
            history.Select(bet => $"{bet!["betOption"]!.GetValue<string>()}:{bet["status"]!.GetValue<string>()}:{bet["betAmount"]!.GetValue<long>()}:{bet["winAmount"]!.GetValue<long>()}"));
        Assert.All(history, bet => Assert.Equal((session, "chicken-chicken-crab"), (bet!["roundNumber"]!.GetValue<long>(), bet["roundResult"]!.GetValue<string>())));
        await SendC5Async(back, """{"code":216,"tableId":"77784","type":"day","date":"2026-11-13","gameId":"bc_77784"}""");
        Assert.Equal("""{"code":114,"data":[]}""", (await ReceiveC5Async(back, code: 114)).ToJsonString());
        await SendC5Async(back, """{"amount":1000,"code":201,"roomId":"bau_cua_77784","tableId":"77784","gameId":"bc_77784"}""");
        await ReceiveC5Async(back, code: 1);
        Assert.Equal(Grant - 20_000, await MainBalanceAsync(host, "bcl001"));

        // A round refunded by the operator: its result, when it comes, tells nothing won — and the refunded balance.
        var refunded = session + 1;
        await feed.OpenAsync(BauCuaLive, refunded, TimeSpan.FromMinutes(1), Ct);
        var third = (await UntilLiveAsync(() => desk.TableOf(BauCuaLive)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == refunded ? open : null)).Id;
        await ReceiveBauCuaAsync(back, frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() == "betting");
        await SendC5Async(back, """{"code":200,"tableId":"77784","bets":[{"type":"fish","amount":10000}],"gameId":"bc_77784"}""");
        Assert.Equal("""{"code":103,"bets":{"fish":10000}}""", (await ReceiveC5Async(back, code: 103)).ToJsonString());
        Assert.Equal($$"""{"code":102,"balance":{{Grant - 30_000}}}""", (await ReceiveC5Async(back, code: 102)).ToJsonString());
        Assert.Equal(Grant - 30_000, await MainBalanceAsync(host, "bcl001"));
        await ShiftLiveRoundAsync(host, third, TimeSpan.FromMinutes(2));
        await UntilLiveAsync(() => desk.TableOf(BauCuaLive)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == third ? closed : null);
        Assert.True(await host.Services.GetRequiredService<LiveBetStore>().VoidByOperatorAsync(third, "the tests", Ct));
        Assert.Equal(Grant - 20_000, await MainBalanceAsync(host, "bcl001"));
        await feed.RevealAsync(BauCuaLive, refunded, "fish-fish-fish", Ct);
        Assert.Equal("""{"code":104,"result":"fish-fish-fish","win":{}}""", (await ReceiveBauCuaAsync(back, frame => frame["code"]!.GetValue<int>() == 104)).ToJsonString());
        Assert.Equal($$"""{"code":102,"balance":{{Grant - 20_000}}}""", (await ReceiveC5Async(back, code: 102)).ToJsonString());

        // The ledger agrees with the rounds: every live check clean.
        var report = await new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, null).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, v => v.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal)
                                                      || v.Check == ReconciliationCheck.NoRoundTransactionOutlivesItsRound);
    }

    /// <summary>The first frame <paramref name="wanted"/>, the ones before it skipped (a minute of heartbeats at most).</summary>
    private static async Task<JsonObject> ReceiveBauCuaAsync(WebSocket socket, Func<JsonObject, bool> wanted)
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
