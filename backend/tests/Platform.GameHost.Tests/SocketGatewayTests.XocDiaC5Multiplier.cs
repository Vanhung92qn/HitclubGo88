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
/// Xóc Đĩa Jackpot's (329) slot multiplier end to end on the real game host, a real database and the Dealer faked by the core's feed — the
/// owner's choice (A) of 2026-11-18, live-core-15 (docs/THIET-KE-XOC-DIA-C5.md §7). A round whose three reels show one number X keeps
/// <c>"&lt;reds&gt;|&lt;bonus gate&gt;=&lt;X&gt;"</c> as its result: the bonus gate the bowl wins pays the stake and its profit X times over
/// (the upstream's own 118: 1_red at X3 = 9.7 the stake), the round's other winning gate its bare rate, a losing gate nothing; the page is
/// told the red faces and the slot — the upstream's pop flag on it too, no pop — and its 104 at once with the multiplied win; the ledger
/// reconciles on the stored result. A round of no multiplier (<c>"4|"</c>) pays the bare rates. One host.
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task A_xoc_dia_jackpot_round_whose_slot_names_a_multiplier_pays_its_bonus_gate_x_times_its_profit()
    {
        await using var host = await HostAsync(services: services => services.AddSingleton(TimeProvider.System));
        var store = new LiveRoundStore(host.Db.App);
        var feed = new LiveFakeFeed(store, TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var alice = await host.SignUpAsync("xdjx001", "xdjmult1");

        var past = feed.NextSessionId();
        await feed.OpenAsync(XocDiaJackpot, past, TimeSpan.FromMinutes(1), Ct);
        await feed.RevealWithLightningAsync(XocDiaJackpot, past, "2", "", new LiveFakeJackpot(400_000_000, "6,minorJP,minorJP,2_red", Popped: false), Ct);
        await UntilLiveAsync(() => desk.TableOf(XocDiaJackpot) is { Results: [{ } newest, ..] } table && newest.SessionId == past ? table : null);
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(XocDiaJackpot, open: true, "the tests", "open for the tests", Ct));

        var session = past + 1;
        await feed.OpenAsync(XocDiaJackpot, session, TimeSpan.FromMinutes(1), Ct);
        await store.RecordJackpotAsync(XocDiaJackpot, session, new LiveJackpotSighting(Amount: 409_169_910, MinorAmount: 21_222_370), Ct);
        var round = (await UntilLiveAsync(() => desk.TableOf(XocDiaJackpot)?.Table is { Round: { Status: LiveBetRoundStatus.Open } open, Dealer.JackpotMinor: not null } table
            && open.SessionId == session ? open : null)).Id;

        using var page = await ConnectC5Async(host, $"?gameId=xd_77785&token={await TicketOfAsync(host, alice)}&tableId=77785");
        await ReceiveC5Async(page, code: 100);
        Assert.Equal("betting", (await ReceiveC5Async(page, code: 101))["state"]!.GetValue<string>());

        // Lẻ, 3 Trắng (1_red, the slot's bonus gate) and Chẵn.
        await SendC5Async(page, """{"code":200,"tableId":"77785","bets":[{"type":"odd","amount":10000},{"type":"1_red","amount":20000},{"type":"even","amount":10000}],"gameId":"xd_77785"}""");
        await ReceiveC5Async(page, code: 103);
        Assert.Equal(Grant - 40_000, await MainBalanceAsync(host, "xdjx001"));

        // Our close; the Dealer locks with the slot "3,3,3,1_red" (X3 on 1_red), then shows one red face — the upstream flags such a round.
        await ShiftLiveRoundAsync(host, round, TimeSpan.FromMinutes(2));
        await ReceiveBauCuaAsync(page, frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() == "locked" && !frame.ContainsKey("jackpot"));
        await feed.RevealWithLightningAsync(XocDiaJackpot, session, "1", "1_red=3", new LiveFakeJackpot(409_169_910, "3,3,3,1_red", Popped: true), Ct);
        var shown = await ReceiveBauCuaAsync(page, frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() == "result");
        Assert.Equal("1", shown["result"]!.GetValue<string>());
        Assert.Equal("""["3","3","3","1_red"]""", shown["jackpot"]!.ToJsonString());

        // 1_red at X3: 20 000 × (1 + 2.9 × 3) = 194 000; Lẻ at its rate 19 500; Chẵn lost. Told at once — no share waited for on a flag of a
        // number, which is no pop.
        Assert.Equal("""{"code":104,"result":"1","win":{"1_red":194000,"odd":19500}}""", (await ReceiveC5Async(page, code: 104)).ToJsonString());
        Assert.Equal(Grant - 40_000 + 194_000 + 19_500, await MainBalanceAsync(host, "xdjx001"));
        Assert.Equal("1|1_red=3", await host.Db.ScalarAsync<string>($"SELECT result_raw FROM game.live_bet_round WHERE id = {round}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_jackpot_share WHERE game_id = {XocDiaJackpot} AND session_id = {session}"));

        // A round of no multiplier pays the bare rates: 1_red on one red face at 3.9.
        var plain = session + 1;
        await feed.OpenAsync(XocDiaJackpot, plain, TimeSpan.FromMinutes(1), Ct);
        await store.RecordJackpotAsync(XocDiaJackpot, plain, new LiveJackpotSighting(Amount: 409_536_150, MinorAmount: 21_379_330), Ct);
        var second = (await UntilLiveAsync(() => desk.TableOf(XocDiaJackpot)?.Table is { Round: { Status: LiveBetRoundStatus.Open } open } table
            && open.SessionId == plain ? open : null)).Id;
        await ReceiveBauCuaAsync(page, frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() == "betting" && frame["roundNumber"]!.GetValue<long>() == plain);
        await SendC5Async(page, """{"code":200,"tableId":"77785","bets":[{"type":"1_red","amount":20000}],"gameId":"xd_77785"}""");
        await ReceiveC5Async(page, code: 103);
        await ShiftLiveRoundAsync(host, second, TimeSpan.FromMinutes(2));
        await feed.RevealWithLightningAsync(XocDiaJackpot, plain, "1", "", new LiveFakeJackpot(409_536_150, "3,3,5,1_red", Popped: false), Ct);
        Assert.Equal("""{"code":104,"result":"1","win":{"1_red":78000}}""", (await ReceiveC5Async(page, code: 104)).ToJsonString());
        Assert.Equal(Grant - 60_000 + 194_000 + 19_500 + 78_000, await MainBalanceAsync(host, "xdjx001"));

        var report = await new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, new LiveRulesCatalog()).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, v => v.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal)
                                                      || v.Check == ReconciliationCheck.NoRoundTransactionOutlivesItsRound);
    }
}
