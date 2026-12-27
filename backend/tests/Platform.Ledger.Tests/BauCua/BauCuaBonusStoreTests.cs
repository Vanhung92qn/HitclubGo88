using Games.BauCua;
using Games.BauCua.Bonus;
using Microsoft.Extensions.Configuration;
using Platform.Infrastructure.Games.BauCua;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.BauCua;

/// <summary>
/// Bầu Cua Bonus (3012) in the family's store (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §2, §7, §8): no cell while bets are taken, the
/// cells drawn by the close's own transaction, a cell paying its payout plus the stake only on its exact number of dice, the admin's
/// levers judged under the cells, and no round at all while the version has no approved table. On real PostgreSQL through the runtime
/// role, every money result read back from the ledger; amounts worked out by hand. The tables here are the tests' own: the version's
/// table waits for the owner (contract A16).
/// </summary>
public sealed class BauCuaBonusStoreTests(PostgresFixture fixture)
{
    private const short BonusGameId = 3012;

    private const int Deer = (int)Animal.Deer;
    private const int Gourd = (int)Animal.Gourd;
    private const int Rooster = (int)Animal.Rooster;
    private const int Fish = (int)Animal.Fish;
    private const int Crab = (int)Animal.Crab;
    private const int Shrimp = (int)Animal.Shrimp;

    /// <summary>Two cells a round; a roll of 0, 1 or 2 on the line picks 1 die x5, 2 dice x10 or 3 dice x100.</summary>
    internal static readonly BonusTable TwoCells = new(2, [new BonusRow(1, 5, 1), new BonusRow(2, 10, 1), new BonusRow(3, 100, 1)]);

    /// <summary>One cell a round, always 3 dice x100.</summary>
    internal static readonly BonusTable OneTripleCell = new(1, [new BonusRow(3, 100, 1)]);

    private static readonly IConfiguration SignUpClosed = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" })
        .Build();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_round_takes_its_cells_only_at_the_close_and_pays_a_cell_its_payout_plus_the_stake_on_its_exact_dice()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        // Cell 1: Crab (index 4 of six), line 1 -> 2 dice x10. Cell 2: Deer (index 0 of the five left), line 1 -> 2 dice x10.
        var draws = new ScriptedDraws(4, 1, 0, 1);
        var world = await BonusWorldAsync(db, new BonusSetting(TwoCells), draws);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var dice = new Dice(Animal.Crab, Animal.Crab, Animal.Deer);
        var round = await world.BettingAsync(lease, dice, Ct);
        var a = await world.Players.PlayerAsync(100_000, Ct);
        var b = await world.Players.PlayerAsync(100_000, Ct);
        var c = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(
            round.Id,
            Ct,
            BauCuaWorld.Request(a, 1, (Crab, 10_000), (Fish, 2_000)),
            BauCuaWorld.Request(b, 1, (Deer, 5_000)),
            BauCuaWorld.Request(c, 1, (Gourd, 1_000)));
        var houseBefore = await world.HouseCapitalAsync();

        Assert.Empty(await world.Store.ReadBonusAsync(round.Id, Ct));
        Assert.Equal(0, draws.Taken);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));

        BonusCell[] drawn = [new(Animal.Crab, 2, 10), new(Animal.Deer, 2, 10)];
        Assert.Equal(drawn, await world.Store.ReadBonusAsync(round.Id, Ct));
        Assert.Equal(drawn, (await world.Store.ReadBonusAsync([round.Id], Ct))[round.Id]);
        Assert.Equal(4, draws.Taken);
        // The cells change no die: the dice drawn at the open stand.
        Assert.Equal(dice, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Dice);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        // A: Crab shows on exactly 2 dice, its cell's number: 10,000 x (10 + 1) = 110,000 back; Fish lost: 100,000 - 12,000 + 110,000.
        Assert.Equal(198_000, await world.BalanceAsync(a.Main, Ct));
        // B: Deer shows once, its cell asks 2 dice: the classic 2x, 10,000 back: 100,000 - 5,000 + 10,000.
        Assert.Equal(105_000, await world.BalanceAsync(b.Main, Ct));
        // C: Gourd lost.
        Assert.Equal(99_000, await world.BalanceAsync(c.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        // Staked 18,000, paid 120,000: the house is 102,000 down.
        Assert.Equal(houseBefore - 102_000, await world.HouseCapitalAsync());
        Assert.Equal(120_000L, await db.ScalarAsync<long>($"SELECT sum(returned)::bigint FROM game.baucua_round_player WHERE round_id = {round.Id}"));

        // Asked again: paid once.
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(198_000, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(drawn, await world.Store.ReadBonusAsync(round.Id, Ct));
    }

    [Fact]
    public async Task Without_an_approved_table_the_version_opens_no_round_though_its_switch_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BonusWorldAsync(db, new BonusSetting(null), new ScriptedDraws());
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        Assert.Null(await world.Store.OpenAsync(lease, BauCuaWorld.Schedule, BauCuaWorld.MinimumStake, new Dice(Animal.Deer, Animal.Deer, Animal.Deer), Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.baucua_round WHERE game_id = {BonusGameId}"));
    }

    [Fact]
    public async Task FourReels_beside_it_on_the_same_tables_takes_no_cell_and_pays_its_classic_odds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var bonus = await BonusWorldAsync(db, new BonusSetting(TwoCells), new ScriptedDraws(4, 2, 0, 2));
        var fourReels = await BauCuaWorld.CreateAsync(db, Ct);
        var bonusLease = await bonus.LeaseAsync(cancellationToken: Ct);
        var fourReelsLease = await fourReels.LeaseAsync(cancellationToken: Ct);
        var triple = new Dice(Animal.Crab, Animal.Crab, Animal.Crab);
        var bonusRound = await bonus.BettingAsync(bonusLease, triple, Ct);
        var fourReelsRound = await fourReels.BettingAsync(fourReelsLease, triple, Ct);
        var player = await fourReels.Players.PlayerAsync(100_000, Ct);
        await fourReels.BetAsync(fourReelsRound.Id, Ct, BauCuaWorld.Request(player, 1, (Crab, 10_000)));
        await bonus.BetAsync(bonusRound.Id, Ct, BauCuaWorld.Request(player, 1, (Crab, 1_000)));

        await bonus.ShiftAsync(bonusRound.Id, TimeSpan.FromSeconds(22), Ct);
        await fourReels.ShiftAsync(fourReelsRound.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True(await bonus.Store.CloseAsync(bonusLease, bonusRound.Id, Ct));
        Assert.True(await fourReels.Store.CloseAsync(fourReelsLease, fourReelsRound.Id, Ct));
        await bonus.ShiftAsync(bonusRound.Id, TimeSpan.FromSeconds(10), Ct);
        await fourReels.ShiftAsync(fourReelsRound.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await bonus.Store.SettleAsync(bonusLease, bonusRound.Id, Ct));
        Assert.True(await fourReels.Store.SettleAsync(fourReelsLease, fourReelsRound.Id, Ct));

        Assert.Equal([new BonusCell(Animal.Crab, 3, 100), new BonusCell(Animal.Deer, 3, 100)], await bonus.Store.ReadBonusAsync(bonusRound.Id, Ct));
        Assert.Empty(await fourReels.Store.ReadBonusAsync(fourReelsRound.Id, Ct));
        Assert.Empty(await fourReels.Store.ReadBonusAsync([fourReelsRound.Id], Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.baucua_round WHERE bonus_gates IS NOT NULL"));
        // 2012: Crab triple, 10,000 x 4 = 40,000. Bonus: the Crab cell asks 3 dice, 1,000 x 101 = 101,000.
        // 100,000 - 10,000 + 40,000 - 1,000 + 101,000.
        Assert.Equal(230_000, await fourReels.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task Auto_lose_judges_the_worst_dice_under_the_cells_drawn_in_the_same_close()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        // The one cell lands on Deer (index 0): Deer x3 pays x101.
        var world = await BonusWorldAsync(db, new BonusSetting(OneTripleCell), new ScriptedDraws(0, 0), SignUpClosed);
        await OwnerAsync(
            db,
            $"INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by, updated_at) VALUES ({BonusGameId}, true, 100, 'admin:tester', now())");
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, new Dice(Animal.Shrimp, Animal.Fish, Animal.Crab), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        // Classic odds: the least the player gets back is Deer x3 (4 x 1,000), and only it. Under the cell Deer x3 pays 101,000:
        // the least is Gourd x3, 4 x 1,100.
        await world.BetAsync(
            round.Id,
            Ct,
            BauCuaWorld.Request(player, 1, (Deer, 1_000), (Gourd, 1_100), (Rooster, 1_200), (Fish, 1_300), (Crab, 1_400), (Shrimp, 1_500)));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));

        Assert.Equal(new Dice(Animal.Gourd, Animal.Gourd, Animal.Gourd), (await world.Store.ReadRoundAsync(round.Id, Ct))!.Dice);
        Assert.Equal([new BonusCell(Animal.Deer, 3, 100)], await world.Store.ReadBonusAsync(round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(100_000 - 7_500 + 4_400, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_pending_set_result_lays_its_dice_with_the_cells_and_is_marked_applied_by_the_close()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BonusWorldAsync(db, new BonusSetting(OneTripleCell), new ScriptedDraws(3, 0), SignUpClosed);
        await OwnerAsync(
            db,
            $"INSERT INTO game.baucua_result_override (game_id, die1, die2, die3, created_by) VALUES ({BonusGameId}, {Fish}, {Fish}, {Fish}, 'admin:tester')");
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, new Dice(Animal.Deer, Animal.Gourd, Animal.Crab), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(player, 1, (Fish, 1_000)));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Equal(new Dice(Animal.Fish, Animal.Fish, Animal.Fish), (await world.Store.ReadRoundAsync(round.Id, Ct))!.Dice);
        Assert.Equal([new BonusCell(Animal.Fish, 3, 100)], await world.Store.ReadBonusAsync(round.Id, Ct));
        Assert.Equal(round.Id, await db.ScalarAsync<long>($"SELECT applied_round_id FROM game.baucua_result_override WHERE game_id = {BonusGameId} AND status = 2"));
        // Fish x3 under its cell: 1,000 x 101.
        Assert.Equal(100_000 - 1_000 + 101_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_set_result_that_lights_its_own_cells_lays_them_in_place_of_the_draw_and_pays_by_them()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        // The draw would light Crab and Deer (indexes 4 and 0), both 2 dice x10; the set lights Gourd and Shrimp instead.
        var draws = new ScriptedDraws(4, 1, 0, 1);
        var world = await BonusWorldAsync(db, new BonusSetting(TwoCells), draws, SignUpClosed);
        await OwnerAsync(
            db,
            "INSERT INTO game.baucua_result_override (game_id, die1, die2, die3, created_by, bonus_gates, bonus_dice, bonus_payouts)"
            + $" VALUES ({BonusGameId}, {Gourd}, {Gourd}, {Rooster}, 'admin:tester',"
            + $" ARRAY[{Gourd}, {Shrimp}]::smallint[], ARRAY[2, 1]::smallint[], ARRAY[10, 5]::integer[])");
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, new Dice(Animal.Deer, Animal.Deer, Animal.Deer), Ct);
        var a = await world.Players.PlayerAsync(100_000, Ct);
        var b = await world.Players.PlayerAsync(100_000, Ct);
        var c = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(
            round.Id,
            Ct,
            BauCuaWorld.Request(a, 1, (Gourd, 10_000)),
            BauCuaWorld.Request(b, 1, (Rooster, 5_000)),
            BauCuaWorld.Request(c, 1, (Shrimp, 1_000)));
        var houseBefore = await world.HouseCapitalAsync();

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Equal(new Dice(Animal.Gourd, Animal.Gourd, Animal.Rooster), (await world.Store.ReadRoundAsync(round.Id, Ct))!.Dice);
        Assert.Equal([new BonusCell(Animal.Gourd, 2, 10), new BonusCell(Animal.Shrimp, 1, 5)], await world.Store.ReadBonusAsync(round.Id, Ct));
        Assert.Equal(round.Id, await db.ScalarAsync<long>($"SELECT applied_round_id FROM game.baucua_result_override WHERE game_id = {BonusGameId} AND status = 2"));

        // A won on the set's cell: Gourd on exactly 2 dice, 10,000 x (10 + 1).
        Assert.Equal(100_000 - 10_000 + 110_000, await world.BalanceAsync(a.Main, Ct));
        // B won the classic way: Rooster shows once and has no cell of its own, 5,000 x 2.
        Assert.Equal(100_000 - 5_000 + 10_000, await world.BalanceAsync(b.Main, Ct));
        // C lost: Shrimp has a cell, but no die shows it - a cell pays nothing of its own.
        Assert.Equal(99_000, await world.BalanceAsync(c.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        // Staked 16,000, paid 120,000.
        Assert.Equal(houseBefore - 104_000, await world.HouseCapitalAsync());
    }

    [Fact]
    public async Task A_cell_a_set_leaves_blank_takes_its_payout_from_the_version_table()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        // Four numbers for the draw the set replaces, then one for each blank payout: this table has one line for each number of dice.
        var draws = new ScriptedDraws(4, 1, 0, 1, 0, 0);
        var world = await BonusWorldAsync(db, new BonusSetting(TwoCells), draws, SignUpClosed);
        await OwnerAsync(
            db,
            "INSERT INTO game.baucua_result_override (game_id, die1, die2, die3, created_by, bonus_gates, bonus_dice, bonus_payouts)"
            + $" VALUES ({BonusGameId}, {Gourd}, {Gourd}, {Rooster}, 'admin:tester',"
            + $" ARRAY[{Gourd}, {Shrimp}]::smallint[], ARRAY[2, 1]::smallint[], ARRAY[NULL, NULL]::integer[])");
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, new Dice(Animal.Deer, Animal.Deer, Animal.Deer), Ct);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));

        Assert.Equal([new BonusCell(Animal.Gourd, 2, 10), new BonusCell(Animal.Shrimp, 1, 5)], await world.Store.ReadBonusAsync(round.Id, Ct));
        Assert.Equal(6, draws.Taken);
    }

    internal static Task<BauCuaWorld> BonusWorldAsync(TestDatabase db, BonusSetting setting, ScriptedDraws draws, IConfiguration? configuration = null) =>
        BauCuaWorld.CreateAsync(
            db,
            BonusGameId,
            database => new BauCuaRoundStore(database.App, database.Ledger, TimeProvider.System, BonusGameId, configuration, setting, draws),
            Ct);

    /// <summary>A statement as the OWNER: the admin's writes (a lever armed, a result set) the runtime role may not make.</summary>
    private static async Task OwnerAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    /// <summary>Hands out the numbers given, each checked against the range asked; counts how many were taken.</summary>
    internal sealed class ScriptedDraws(params int[] numbers) : IRandomSource
    {
        private readonly Queue<int> _numbers = new(numbers);

        public int Taken { get; private set; }

        public int NextBelow(int exclusiveMax)
        {
            var next = _numbers.Count > 0 ? _numbers.Dequeue() : throw new InvalidOperationException("The script has run out of draws.");
            Assert.InRange(next, 0, exclusiveMax - 1);
            Taken++;
            return next;
        }
    }
}
