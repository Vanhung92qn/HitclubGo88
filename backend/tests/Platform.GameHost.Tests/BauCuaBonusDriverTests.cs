using Games.BauCua;
using Games.BauCua.Bonus;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.BauCua;
using Platform.GameHost.Games.BauCua.Bonus;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BauCua;
using Platform.Ledger.Tests.BauCua;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bầu Cua Bonus (3012) in the host (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §2, §15): its parts registered under 3012 alone, as every
/// version's; its production table; no round without a bonus table, its switch open or not; and, with one, the family's driver over the
/// version's store plays a round to its settlement with the cells its close drew. Real time on a short schedule.
/// </summary>
public sealed class BauCuaBonusDriverTests(PostgresFixture fixture)
{
    /// <summary>Two cells a round: one die paying 5 (weight 3), or three paying 150 (weight 1).</summary>
    private static readonly BonusSetting Approved = new(new BonusTable(cellsPerRound: 2, [new BonusRow(1, 5, 3), new BonusRow(3, 150, 1)]));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Every_own_part_of_bau_cua_bonus_is_registered_once_under_its_games_key()
    {
        var services = new ServiceCollection().AddBauCuaBonus(new ConfigurationBuilder().Build());

        Type[] parts =
        [
            typeof(BauCuaOptions), typeof(BauCuaBotOptions), typeof(BauCuaMetrics), typeof(IBauCuaRoundStore), typeof(BauCuaHistoryStore),
            typeof(BauCuaRoundView), typeof(BauCuaBetWriter), typeof(BauCuaDriver), typeof(BauCuaCrowd), typeof(BauCuaVirtualTable),
            typeof(BauCuaBotChatter), typeof(IBauCuaBonusCells),
        ];
        foreach (var part in parts)
        {
            Assert.Equal((object)BauCuaBonusOptions.GameId, Assert.Single(services, descriptor => descriptor.ServiceType == part).ServiceKey);
        }
    }

    [Fact]
    public void Its_rounds_are_played_on_the_contracts_rhythm_under_the_versions_table()
    {
        var production = BauCuaBonusOptions.Production;
        var schedule = production.Schedule;

        Assert.Equal(BauCuaBonusGame.GameId, production.GameId);
        // §4: 34 s, T + 15 s the close, T + 19 s the settlement, T + 32 s the end — T its 23005.
        Assert.Equal(TimeSpan.FromSeconds(34), schedule.Start + schedule.Betting + schedule.Locked + schedule.Reveal + schedule.Finish);
        Assert.Equal(TimeSpan.FromSeconds(15), schedule.Betting);
        Assert.Equal(TimeSpan.FromSeconds(4), schedule.Locked + schedule.Reveal);
        Assert.Same(BauCuaBonusGame.Table, production.Bonus!.Table);
        Assert.True(production.Bonus.Plays);
        Assert.Equal(101, production.Bonus.HighestReturn);
    }

    [Fact]
    public async Task Without_an_approved_table_no_bonus_round_opens_though_its_switch_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        // A store told of no bonus at all: only the driver's own check stands between it and a round.
        var world = await BauCuaWorld.CreateAsync(
            db, BauCuaBonusOptions.GameId, database => new BauCuaRoundStore(database.App, database.Ledger, TimeProvider.System, BauCuaBonusOptions.GameId), Ct);
        var log = new RoundDriverHarness.DriverLog("host-a");
        await using var driver = new BauCuaDriver(
            world.Store, Short(new BonusSetting(null)), new CryptoRandomSource(), TimeProvider.System, BauCuaMetrics.Unread, log, "host-a",
            RoundDriverHarness.Fast, new GameSwitchStore(db.App));
        await driver.StartAsync(Ct);

        await Task.Delay(TimeSpan.FromSeconds(2), Ct);

        Assert.Null(await world.Store.ReadLatestRoundAsync(Ct));
        Assert.Single(log.Records, record => record.Message.Contains("no bonus table is approved", StringComparison.Ordinal));
    }

    [Fact]
    public async Task With_an_approved_table_a_bonus_round_is_played_to_its_settlement_and_paid_under_the_cells_its_close_drew()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(
            db,
            BauCuaBonusOptions.GameId,
            database => new BauCuaRoundStore(database.App, database.Ledger, TimeProvider.System, BauCuaBonusOptions.GameId, bonus: Approved),
            Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        await using var driver = new BauCuaDriver(
            world.Store, Short(Approved), new CryptoRandomSource(), TimeProvider.System, BauCuaMetrics.Unread, new RoundDriverHarness.DriverLog("host-a"),
            "host-a", RoundDriverHarness.Fast, new GameSwitchStore(db.App));
        await driver.StartAsync(Ct);

        var round = await RoundAsync(world, null, r => r.Status == BauCuaRoundStatus.Open && DateTimeOffset.UtcNow >= r.Times.Betting);
        // The store decides on the database's clock: its betting begun there too, however far this machine's runs ahead of it.
        while (!await db.ScalarAsync<bool>(
            $"SELECT clock_timestamp() >= to_timestamp({round.Times.Betting.ToUnixTimeMilliseconds()} / 1000.0)"))
        {
            await Task.Delay(20, Ct);
        }

        Assert.Empty(await world.Store.ReadBonusAsync(round.Id, Ct));
        var stakes = Gates.All.Select(gate => ((int)gate, 1_000L + (int)gate)).ToArray();
        var request = BauCuaWorld.Request(player, 1, stakes);
        var answer = (await world.BetAsync(round.Id, Ct, request)).Answers[request.RequestId];
        Assert.Equal((BauCuaBetFate.Taken, (BetRefusal?)null), (answer.Fate, answer.Refusal));

        var settled = await RoundAsync(world, round.Id, r => r.Status == BauCuaRoundStatus.Settled);
        var cells = await world.Store.ReadBonusAsync(round.Id, Ct);
        Assert.Equal(2, cells.Count);
        Assert.NotEqual(cells[0].Gate, cells[1].Gate);
        Assert.All(cells, cell => Assert.Contains(new BonusRow(cell.Dice, cell.Payout, cell.Dice == 1 ? 3 : 1), Approved.Table!.Rows));
        var returned = stakes.Sum(stake => stake.Item2 * Paytable.ReturnMultiple((Animal)stake.Item1, settled.Dice, cells));
        Assert.Equal(1_000_000 - stakes.Sum(stake => stake.Item2) + returned, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    /// <summary>
    /// A round of about 5.9 s: 0.5 start, 4 betting — room for a bet on a loaded machine —, 0.3 lock, 0.6 result, 0.5 finish; the limits
    /// judged under <paramref name="bonus"/>.
    /// </summary>
    private static BauCuaOptions Short(BonusSetting bonus) => BauCuaBonusOptions.Production with
    {
        Schedule = new RoundSchedule(
            start: TimeSpan.FromMilliseconds(500),
            betting: TimeSpan.FromSeconds(4),
            locked: TimeSpan.FromMilliseconds(300),
            reveal: TimeSpan.FromMilliseconds(600),
            finish: TimeSpan.FromMilliseconds(500)),
        Limits = new GateLimits([.. Enumerable.Repeat(BauCuaBonusOptions.GateLimit, Gates.Count)], bonus.HighestReturn),
        Bonus = bonus,
    };

    private static async Task<BauCuaRoundRecord> RoundAsync(BauCuaWorld world, long? roundId, Func<BauCuaRoundRecord, bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        BauCuaRoundRecord? last = null;
        try
        {
            while (true)
            {
                last = roundId is { } id ? await world.Store.ReadRoundAsync(id, Ct) : await world.Store.ReadLatestRoundAsync(Ct);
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
