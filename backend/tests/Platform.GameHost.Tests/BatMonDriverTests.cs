using Games.BatMon;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.BatMon;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BatMon;
using Platform.Ledger.Tests.BatMon;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol.BatMon;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bát Môn (601) in the host (docs/cong/go88/HOP-DONG-BAT-MON.md §4, §15): its parts registered once; its rounds on the contract's rhythm;
/// no round while its switch is closed; and, open, its driver plays a round to its settlement, paid under the X2 cells its close drew, and
/// opens the next with the next number. Real time on a short schedule.
/// </summary>
public sealed class BatMonDriverTests(PostgresFixture fixture)
{
    /// <summary>Bets for 3 s, the payment at 4 s, the next round at 5 s.</summary>
    private static readonly RoundSchedule Short = new(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(1));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Every_part_of_bat_mon_is_registered_once()
    {
        var services = new ServiceCollection().AddBatMon(new ConfigurationBuilder().Build());

        Type[] parts =
        [
            typeof(BatMonMetrics), typeof(IBatMonRoundStore), typeof(BatMonDriver), typeof(BatMonRoundView), typeof(BatMonNarrator),
            typeof(BatMonBets), typeof(BatMonCommands), typeof(BatMonBotOptions), typeof(BatMonCrowd), typeof(BatMonVirtualTable),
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

        // §4: the close as the client locks (tFB − 3 s), the 6006 as its countdown ends, the next 6005 after the show (tFP), a pop's 5 s more.
        Assert.Equal(TimeSpan.FromSeconds(22), game.Closes);
        Assert.Equal(TimeSpan.FromMilliseconds(BatMonWire.BettingMilliseconds - BatMonWire.DenyMilliseconds), game.Closes);
        Assert.Equal(TimeSpan.FromMilliseconds(BatMonWire.BettingMilliseconds), game.Settles);
        Assert.Equal(TimeSpan.FromSeconds(43), game.Ends);
        Assert.Equal(TimeSpan.FromMilliseconds(BatMonWire.ShowMilliseconds), game.Ends - game.Settles);
        Assert.Equal(TimeSpan.FromMilliseconds(BatMonWire.JackpotShowMilliseconds), game.JackpotExtra);
    }

    [Fact]
    public async Task With_its_switch_closed_no_round_opens()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new BatMonRoundStore(db.App, db.Ledger, TimeProvider.System) { Schedule = Short };
        await using var driver = Driver(store, new GameSwitchStore(db.App));
        await driver.StartAsync(Ct);

        await Task.Delay(TimeSpan.FromSeconds(2), Ct);

        Assert.Null(await store.ReadLatestRoundAsync(Ct));
    }

    [Fact]
    public async Task With_its_switch_open_a_round_is_played_to_its_settlement_paid_under_its_X2_cells_and_the_next_one_opens()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(BatMonGame.GameId, open: true, "the tests", "open for the tests", Ct));
        var store = new BatMonRoundStore(db.App, db.Ledger, TimeProvider.System) { Schedule = Short };
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        await using var driver = Driver(store, new GameSwitchStore(db.App));
        await driver.StartAsync(Ct);

        var round = await RoundAsync(store, null, r => r.Status == BatMonRoundStatus.Open);
        Assert.Null(round.Bonus);
        Assert.Null(round.Outcome);
        (int Gate, long Amount)[] stakes = [.. Enumerable.Range(0, Wheels.Gates).Select(gate => (gate, 1_000L + gate))];
        var taken = await store.PlaceBetAsync(BatMonWorld.Request(round.Id, player, stakes), Ct);
        Assert.Equal(BatMonBetVerdict.Taken, taken.Verdict);

        var settled = await RoundAsync(store, round.Id, r => r.Status == BatMonRoundStatus.Settled);
        var cells = settled.Outcome!.Cells;
        var bonus = settled.Bonus!.Cells;
        var returned = stakes.Sum(stake => ReturnOf(stake.Amount, stake.Gate, cells, bonus));
        Assert.Equal(1_000_000 - stakes.Sum(stake => stake.Amount) + returned, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));

        var next = await RoundAsync(store, null, r => r.Id != round.Id);
        Assert.Equal(round.Counter + 1, next.Counter);
    }

    private static BatMonDriver Driver(BatMonRoundStore store, IGameSwitches switches) =>
        new(store, TimeProvider.System, BatMonMetrics.Unread, new RoundDriverHarness.DriverLog("host-a"), "host-a", RoundDriverHarness.Fast, switches);

    /// <summary>The contract's rule (§2), written out here: 0, or the stake times 1 + the wheels on the gate, an X2 cell counting 2.</summary>
    private static long ReturnOf(long stake, int gate, IReadOnlyList<int> cells, IReadOnlyList<int> bonus)
    {
        var counted = 0;
        for (var wheel = 0; wheel < 4; wheel++)
        {
            if (cells[wheel] % 8 == gate)
            {
                counted += cells[wheel] == bonus[wheel] ? 2 : 1;
            }
        }

        return counted == 0 ? 0 : stake * (1 + counted);
    }

    private static async Task<BatMonRoundRecord> RoundAsync(BatMonRoundStore store, long? roundId, Func<BatMonRoundRecord, bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        BatMonRoundRecord? last = null;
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
