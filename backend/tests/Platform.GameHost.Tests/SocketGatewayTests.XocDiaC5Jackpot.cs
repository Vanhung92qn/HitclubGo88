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
/// Xóc Đĩa Jackpot (329) end to end on the real game host, a real database and the Dealer faked by the core's feed (docs/THIET-KE-XOC-DIA-C5.md
/// §7, §9): the page opens on its ticket and is shown the two jackpot meters the mirror keeps, bets at 329's own rates, never a slot while
/// betting, the Dealer's red faces and the round's slot with the result, the pay to the coin, the jackpot history and a pop's details as the
/// page asks them (empty before any pop of ours), and the ledger reconciles. One host.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const short XocDiaJackpot = 329;

    [Fact]
    public async Task A_xoc_dia_jackpot_page_is_shown_its_meters_and_slot_and_is_paid_at_its_own_rates()
    {
        await using var host = await HostAsync(services: services => services.AddSingleton(TimeProvider.System));
        var store = new LiveRoundStore(host.Db.App);
        var feed = new LiveFakeFeed(store, TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var alice = await host.SignUpAsync("xdj001", "xdjshow1");

        var past = feed.NextSessionId();
        await feed.OpenAsync(XocDiaJackpot, past, TimeSpan.FromMinutes(1), Ct);
        await feed.RevealWithLightningAsync(XocDiaJackpot, past, "2", "", Ct);
        await UntilLiveAsync(() => desk.TableOf(XocDiaJackpot) is { Results: [{ } newest, ..] } table && newest.SessionId == past ? table : null);
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(XocDiaJackpot, open: true, "the tests", "open for the tests", Ct));

        // A round opens with the two meters, as the feed keeps them from the upstream's jackpotAmounts.
        var session = past + 1;
        await feed.OpenAsync(XocDiaJackpot, session, TimeSpan.FromMinutes(1), Ct);
        await store.RecordJackpotAsync(XocDiaJackpot, session, new LiveJackpotSighting(Amount: 625_005_250, MinorAmount: 11_743_270), Ct);
        var round = (await UntilLiveAsync(() => desk.TableOf(XocDiaJackpot)?.Table is { Round: { Status: LiveBetRoundStatus.Open } open, Dealer.JackpotMinor: not null } table
            && open.SessionId == session ? open : null)).Id;

        using var page = await ConnectC5Async(host, $"?gameId=xd_77785&token={await TicketOfAsync(host, alice)}&tableId=77785");
        Assert.Equal("xocdia_77785", (await ReceiveC5Async(page, code: 100))["chatRoomId"]!.GetValue<string>());
        var betting = await ReceiveC5Async(page, code: 101);
        Assert.Equal("betting", betting["state"]!.GetValue<string>());
        Assert.Equal("""{"grandJP":625005250,"minorJP":11743270}""", betting["jackpotAmounts"]!.ToJsonString());
        Assert.False(betting.ContainsKey("jackpot"));

        // Chẵn and 3 Đỏ: totals, then the balance.
        await SendC5Async(page, """{"code":200,"tableId":"77785","bets":[{"type":"odd","amount":10000},{"type":"3_red","amount":20000}],"gameId":"xd_77785"}""");
        Assert.Equal("""{"code":103,"bets":{"3_red":20000,"odd":10000}}""", (await ReceiveC5Async(page, code: 103)).ToJsonString());
        Assert.Equal(Grant - 30_000, await MainBalanceAsync(host, "xdj001"));

        // Our close, then the Dealer: three red faces, and the round's slot (no pop).
        await ShiftLiveRoundAsync(host, round, TimeSpan.FromMinutes(2));
        await ReceiveBauCuaAsync(page, frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() == "locked" && !frame.ContainsKey("jackpot"));
        await feed.RevealWithLightningAsync(XocDiaJackpot, session, "3", "", new LiveFakeJackpot(625_005_250, "minorJP,2,5,1_red", Popped: false), Ct);
        var shown = await ReceiveBauCuaAsync(page, frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() == "result");
        Assert.Equal("3", shown["result"]!.GetValue<string>());
        Assert.Equal("""["minorJP","2","5","1_red"]""", shown["jackpot"]!.ToJsonString());
        Assert.False(shown["isJackpot"]!.GetValue<bool>());

        // Lẻ 1.95, 3 Đỏ 3.9: 19 500 + 78 000 back.
        Assert.Equal("""{"code":104,"result":"3","win":{"3_red":78000,"odd":19500}}""", (await ReceiveC5Async(page, code: 104)).ToJsonString());
        Assert.Equal(Grant - 30_000 + 97_500, await MainBalanceAsync(host, "xdj001"));

        // The jackpot history and a pop's details: none of ours yet — answered, never left waiting.
        await SendC5Async(page, """{"code":219,"tableId":"77785","gameId":"xd_77785","pageSize":5,"page":1}""");
        Assert.Equal("""{"code":117,"history":{"count":0,"docs":[]}}""", (await ReceiveC5Async(page, code: 117)).ToJsonString());
        await SendC5Async(page, $$"""{"code":220,"gameId":"xd_77785","includesPlayerBets":true,"onlyJackpotWinners":true,"playerBetsPage":1,"playerBetsPageSize":20,"roundId":"{{session}}","tableId":"77785"}""");
        var details = (await ReceiveC5Async(page, code: 118))["detail"]!;
        Assert.Equal((session.ToString(System.Globalization.CultureInfo.InvariantCulture), session), (details["id"]!.GetValue<string>(), details["number"]!.GetValue<long>()));
        Assert.Equal("""{"count":0,"docs":[]}""", details["players"]!.ToJsonString());

        var report = await new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, new LiveRulesCatalog()).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, v => v.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal)
                                                      || v.Check == ReconciliationCheck.NoRoundTransactionOutlivesItsRound);
    }
}
