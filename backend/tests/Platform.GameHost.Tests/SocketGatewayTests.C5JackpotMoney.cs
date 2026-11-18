using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.C5;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;

namespace Platform.GameHost.Tests;

/// <summary>
/// The C5 jackpot's step B end to end on the real game host and a real database: Baccarat 324, Tài Xỉu JP 327 and Xóc Đĩa JP 329 with their
/// lanes' own rules and registrations — no stand-in. A fake Dealer opens a round with its meter, the host's driver opens ours, a player bets
/// the gate that will pop, the driver closes the round (asking the lane's virtual table what it showed: off here, so none — the player shares
/// it all), the Dealer pops at the result with the pool its 104 froze, and the driver pays the pop before it settles. What is proven here is
/// the wiring a lane or the core could leave half done: rules that are jackpot rules, the lane's ILiveShownStakes reaching the driver (no
/// guests known ⇒ GuestsUnknown, nothing paid), the money tables' checks admitting the game, the pool read at the result — not the open meter.
/// </summary>
public sealed partial class SocketGatewayTests
{
    /// <summary>
    /// Each game's pop as its live capture had it: the gate bet and popped, the Dealer's result, the slot (324's placeholder), the open meter,
    /// the 104's pool (324 of 18/11, 327 of 17/11, 329's MINOR of 18/11).
    /// </summary>
    public static TheoryData<short, short, string, string, long, long> C5Pops() => new()
    {
        { 324, global::Games.Baccarat.Live.BaccaratLiveGates.Stored(global::Games.Baccarat.Gate.Banker), "2-0-s1v3:s1v11-s2v9:s2v13-", C5JackpotShape.SlotlessRaw, 222_930_300, 223_394_180 },
        { 327, (short)global::Games.TaiXiu.C5Jackpot.TaiXiuC5JackpotGate.Tai, "6,6,6", "6,6", 88_411_900, 88_634_800 },
        { 329, global::Games.XocDia.C5.XocDiaC5Gates.GateOf(global::Games.XocDia.Gate.FourRed), "4", "minorJP,minorJP,minorJP,4_red", 382_673_580, 45_473_620 },
    };

    [Theory]
    [MemberData(nameof(C5Pops))]
    public async Task A_C5_jackpot_pop_pays_the_player_on_its_gate_the_pool_at_the_result_through_the_lanes_own_wiring(
        short game, short gate, string result, string slot, long openMeter, long pool)
    {
        await using var host = await HostAsync(services: services => services.AddSingleton(TimeProvider.System));
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(game, open: true, "the tests", "open for the tests", Ct));
        var player = await host.SignUpAsync($"c5jp{game}", $"c5jpshow{game}");
        var session = await host.Identity.AuthenticateAccessTokenAsync(player.Tokens.AccessToken, Ct);
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var rules = new LiveRulesCatalog().RulesOf(game)!;
        const long Stake = 100_000;

        var dealer = feed.NextSessionId();
        await feed.OpenAsync(game, dealer, TimeSpan.FromMinutes(1), new LiveFakeJackpot(openMeter, slot), Ct);
        var round = (await UntilLiveAsync(() => desk.TableOf(game)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == dealer ? open : null)).Id;
        var answer = await desk.BetAsync(game, session!.PlayerId, session.LoginId, [new LiveBetLine(gate, Stake)], Ct);
        Assert.Equal(LiveBetFate.Taken, answer.Placement.Answer?.Fate);

        // Our close: the driver asks the lane's virtual table (off: it showed nobody) and keeps that it knows — the lane's registration reached it.
        await ShiftLiveRoundAsync(host, round, TimeSpan.FromMinutes(2));
        await UntilLiveAsync(() => desk.TableOf(game)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == round ? closed : null);
        Assert.True(await host.Db.ScalarAsync<bool>($"SELECT known FROM game.live_guest_close WHERE round_id = {round}"));

        // The Dealer pops at the result, its 104 carrying the pool; the driver pays it, then settles.
        var jackpot = new LiveFakeJackpot(openMeter, slot, AmountAtResult: pool);
        _ = LiveRoundStore.CarriesLightning.Contains(game)
            ? await feed.RevealWithLightningAsync(game, dealer, result, LightningOfSlot(game, slot), jackpot, Ct)
            : await feed.RevealAsync(game, dealer, result, jackpot, Ct);
        await UntilLiveAsync(() => desk.TableOf(game)?.Table.Round is { Status: LiveBetRoundStatus.Settled } settled && settled.Id == round ? settled : null);

        // The whole pool to the one on the popped gate, read at the result (not the open meter), then the gate's return.
        Assert.Equal(
            $"{(short)LiveJackpotReason.Shared} {pool} {Stake} {pool}",
            await host.Db.ScalarAsync<string>($"SELECT reason || ' ' || jackpot || ' ' || staked || ' ' || paid FROM game.live_jackpot_pop WHERE round_id = {round}"));
        var returned = Stake * rules.Returns(result)![gate] / 10_000;
        Assert.Equal(Grant - Stake + pool + returned, await MainBalanceAsync(host, $"c5jp{game}"));

        var report = await new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, new LiveRulesCatalog()).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, v => v.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal));
    }

    /// <summary>The lightning the core's feed composes a lightning table's result with, from its slot (329: the lane's own rule).</summary>
    private static string LightningOfSlot(int game, string slot) =>
        C5GameOptions.All.Single(options => options.GameId == game).SlotLightning!(slot)!;
}
