using Games.RussianRoulette;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.RussianRoulette;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.RussianRoulette;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.RussianRoulette;
using Platform.Protocol.RussianRoulette;

namespace Platform.GameHost.Tests;

/// <summary>
/// Russian Roulette (611) in the host (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §4, §7): its parts registered once; its rounds on the
/// contract's rhythm; no round while its switch is closed; and, open, its driver plays a round to its settlement — paid at 1:2 on the
/// gunman and 1:6 on the chamber of the result its open drew and committed to — and, once the show has run, opens the next with the next
/// number. Real time on a short schedule.
/// </summary>
public sealed class RussianRouletteDriverTests(PostgresFixture fixture)
{
    /// <summary>Bets for 3 s, the payment at 4 s. The show after it is the client's, always: no constant of ours sets it.</summary>
    private static readonly RoundSchedule Short = new(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(4));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Every_part_of_russian_roulette_is_registered_once()
    {
        var services = new ServiceCollection().AddRussianRoulette(new ConfigurationBuilder().Build());

        Type[] parts =
        [
            typeof(RussianRouletteMetrics), typeof(IRussianRouletteRoundStore), typeof(RussianRouletteDriver),
            typeof(RussianRouletteRoundView), typeof(IRussianRouletteTableFigures), typeof(RussianRouletteNarrator),
            typeof(RussianRouletteBets), typeof(RussianRouletteCommands),
            typeof(RussianRouletteBotOptions), typeof(RussianRouletteCrowd), typeof(RussianRouletteVirtualTable),
        ];
        foreach (var part in parts)
        {
            Assert.Single(services, descriptor => descriptor.ServiceType == part);
        }
    }

    [Fact]
    public void Its_rounds_are_played_on_the_contracts_rhythm()
    {
        var game = RoundSchedule.Game;

        // §4: the close as the client locks (tFB - tFD), the 8006 as its countdown ends (tFB), the next 8005 after the chamber's show.
        Assert.Equal(TimeSpan.FromSeconds(17), game.Closes);
        Assert.Equal(TimeSpan.FromMilliseconds(RussianRouletteWire.BettingMilliseconds - RussianRouletteWire.DenyMilliseconds), game.Closes);
        Assert.Equal(TimeSpan.FromMilliseconds(RussianRouletteWire.BettingMilliseconds), game.Settles);
        Assert.Equal(TimeSpan.FromSeconds(48), game.EndsFor(1, jackpot: false));
        Assert.Equal(
            TimeSpan.FromMilliseconds(RussianRouletteWire.JackpotShowMilliseconds),
            game.EndsFor(1, jackpot: true) - game.EndsFor(1, jackpot: false));
    }

    [Fact]
    public async Task With_its_switch_closed_no_round_opens()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = Store(db);
        await using var driver = Driver(store, new GameSwitchStore(db.App));
        await driver.StartAsync(Ct);

        await Task.Delay(TimeSpan.FromSeconds(2), Ct);

        Assert.Null(await store.ReadLatestRoundAsync(Ct));
    }

    [Fact]
    public async Task With_its_switch_open_a_round_is_played_to_its_settlement_and_paid_on_the_result_its_open_committed_to()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct);
        var store = Store(db);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        await using var driver = Driver(store, new GameSwitchStore(db.App));
        await driver.StartAsync(Ct);

        var round = await RoundAsync(store, null, r => r.Status == RussianRouletteRoundStatus.Open);
        Assert.Null(round.Reveal);
        Assert.Null(round.EndsAt);
        (int Gate, long Amount)[] stakes =
        [
            (Entries.Green, 1_000), (Entries.Red, 500),
            (1, 1_000), (2, 1_500), (3, 2_000), (4, 2_500), (5, 3_000), (6, 3_500),
        ];
        var taken = await store.PlaceBetAsync(RussianRouletteWorld.Request(round.Id, player, stakes), Ct);
        Assert.Equal(RussianRouletteBetVerdict.Taken, taken.Verdict);

        var settled = await RoundAsync(store, round.Id, r => r.Status == RussianRouletteRoundStatus.Settled);
        var reveal = settled.Reveal!;
        // Nothing steered this round: it shows what its open drew, and its string hashes to the md5 the open published.
        Assert.Equal(ResultSource.Drawn, reveal.Source);
        Assert.Equal(round.Md5, Commitment.HashOf(reveal.ResultText(round.Counter)));
        Assert.Equal((await world.CommitmentAsync(round.Id)).Drawn, reveal.Outcome);
        // The show's end the close wrote is the live chamber's, from the settlement on.
        Assert.Equal(RoundSchedule.ShowsFor(reveal.Outcome.Chamber, jackpot: false), settled.EndsAt!.Value - settled.SettlesAt);

        var returned = stakes.Sum(stake => Paytable.ReturnOf(stake.Gate, stake.Amount, reveal.Outcome));
        Assert.Equal(1_000_000 - stakes.Sum(stake => stake.Amount) + returned, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    /// <summary>
    /// 🔴 The next round opens only once the show has run, and the show is the client's animation, not ours (contract §4): the admin's
    /// set result puts the live chamber on the first — the shortest show, 28 s — so the wait here is the client's own, not a wait a
    /// constant of the tests could shorten.
    /// </summary>
    [Fact]
    public async Task Once_its_show_has_run_the_next_round_opens_with_the_next_number_and_its_own_commitment()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct);
        var store = Store(db);
        await using var driver = Driver(store, new GameSwitchStore(db.App));
        Assert.True(await world.SetResultAsync(Entries.Green, Entries.FirstChamber) > 0);
        await driver.StartAsync(Ct);

        var round = await RoundAsync(store, null, r => r.Status == RussianRouletteRoundStatus.Open);
        var settled = await RoundAsync(store, round.Id, r => r.Status == RussianRouletteRoundStatus.Settled);
        Assert.Equal(ResultSource.AdminSet, settled.Reveal!.Source);
        Assert.Equal(Entries.FirstChamber, settled.Reveal.Outcome.Chamber);

        var next = await RoundAsync(store, null, r => r.Id != round.Id, RoundSchedule.ShowsFor(Entries.FirstChamber, jackpot: false) * 2);
        Assert.Equal(round.Counter + 1, next.Counter);
        Assert.NotEqual(round.Md5, next.Md5);
        // It did not open before the show was over.
        Assert.True(next.OpensAt >= settled.EndsAt!.Value, $"The next round opened at {next.OpensAt}, before the show ended at {settled.EndsAt}.");
    }

    private static RussianRouletteRoundStore Store(TestDatabase db) =>
        new(db.App, db.Ledger, TimeProvider.System, RussianRouletteWorld.SignUpClosed) { Schedule = Short };

    private static RussianRouletteDriver Driver(RussianRouletteRoundStore store, IGameSwitches switches) =>
        new(store, TimeProvider.System, RussianRouletteMetrics.Unread, new RoundDriverHarness.DriverLog("host-a"), "host-a", RoundDriverHarness.Fast, switches);

    private static async Task<RussianRouletteRoundRecord> RoundAsync(
        RussianRouletteRoundStore store, long? roundId, Func<RussianRouletteRoundRecord, bool> condition, TimeSpan? within = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(within ?? TimeSpan.FromSeconds(20));
        RussianRouletteRoundRecord? last = null;
        try
        {
            while (true)
            {
                last = roundId is { } id ? await store.ReadRoundAsync(id, Ct) : await store.ReadLatestRoundAsync(Ct);
                if (last is { } round && condition(round))
                {
                    return round;
                }

                await Task.Delay(50, timeout.Token);
            }
        }
        catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
        {
            throw new Xunit.Sdk.XunitException($"The round never got there. Last read: {last}" + Environment.NewLine + RoundDriverHarness.DriverLog.Lines);
        }
    }
}
