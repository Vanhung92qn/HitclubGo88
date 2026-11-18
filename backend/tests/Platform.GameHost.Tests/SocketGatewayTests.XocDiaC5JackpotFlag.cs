using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// Xóc Đĩa Jackpot (329): the upstream raises its pop flag on a slot of three alike NUMBERS whose bonus gate the bowl wins (the prod mirror,
/// 17–18/11: 7 such flags, each a won bonus gate) — its multiplier, no pop; no tier pops, no share is ever kept. The page of a player who bet
/// such a round is told its 104 and its balance all the same, at once: the seat waited for a share there, for good (docs/NHAT-KY.md
/// 2026-11-18). One host, a real database, the Dealer faked by the core's feed.
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task A_xoc_dia_jackpot_round_flagged_on_a_number_slot_still_tells_the_player_its_win_and_balance()
    {
        await using var host = await HostAsync(services: services => services.AddSingleton(TimeProvider.System));
        var store = new LiveRoundStore(host.Db.App);
        var feed = new LiveFakeFeed(store, TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var alice = await host.SignUpAsync("xdjf001", "xdjflag1");

        var past = feed.NextSessionId();
        await feed.OpenAsync(XocDiaJackpot, past, TimeSpan.FromMinutes(1), Ct);
        await feed.RevealWithLightningAsync(XocDiaJackpot, past, "2", "", Ct);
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

        // 3 Trắng (1_red — the slot's bonus gate) and Chẵn.
        await SendC5Async(page, """{"code":200,"tableId":"77785","bets":[{"type":"1_red","amount":20000},{"type":"even","amount":10000}],"gameId":"xd_77785"}""");
        await ReceiveC5Async(page, code: 103);
        Assert.Equal($$"""{"code":102,"balance":{{Grant - 30_000}}}""", (await ReceiveC5Async(page, code: 102)).ToJsonString());

        // The Dealer: one red face on the slot "3,3,3,1_red", flagged as the upstream flags it (round 862091 of 18/11); its result carries
        // the slot's lightning, X3 on 1_red (live-core-15).
        await ShiftLiveRoundAsync(host, round, TimeSpan.FromMinutes(2));
        await feed.RevealWithLightningAsync(XocDiaJackpot, session, "1", "1_red=3", new LiveFakeJackpot(409_169_910, "3,3,3,1_red", Popped: true), Ct);
        var shown = await ReceiveBauCuaAsync(page, frame => frame["code"]!.GetValue<int>() == 101 && frame["state"]!.GetValue<string>() == "result");
        Assert.Equal("""["3","3","3","1_red"]""", shown["jackpot"]!.ToJsonString());
        Assert.True(shown["isJackpot"]!.GetValue<bool>());

        // 1_red at X3 (1 + 2.9 × 3 = 9.7): 194 000 back; Chẵn lost. The 104 comes, then the balance — no share waited for.
        Assert.Equal("""{"code":104,"result":"1","win":{"1_red":194000}}""", (await ReceiveC5Async(page, code: 104)).ToJsonString());
        Assert.Equal($$"""{"code":102,"balance":{{Grant - 30_000 + 194_000}}}""", (await ReceiveC5Async(page, code: 102)).ToJsonString());
        Assert.Equal(Grant - 30_000 + 194_000, await MainBalanceAsync(host, "xdjf001"));
    }
}
