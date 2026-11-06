using System.Globalization;
using Games.Slots;
using Games.Slots.Avenger;
using Platform.Infrastructure.Games;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using static Games.Slots.Avenger.AvengerMachine;

namespace Platform.Ledger.Tests.Slots;

/// <summary>
/// Avenger's spins through the family's store, on real PostgreSQL through the RUNTIME role (docs/THIET-KE-SLOT-LON.md §17, D3): the
/// six-stone round paid in the spin's transaction to the coin by the client's own sum; free spin symbols anywhere keeping free spins
/// on all 20 lines; Jackpot · Wild · Jackpot · Wild · Jackpot popping the pool once; every grid a drawn spin keeps with its wild reels
/// covered whole.
/// </summary>
public sealed class AvengerSpinStoreTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;
    private const short Game = Gid;

    private static readonly AvengerMachine Machine = new();
    private static readonly int[] EveryLine = [.. Enumerable.Range(0, LineCount)];

    /// <summary>What an item of the round holds, in line stakes: its id (AV7).</summary>
    private static readonly int[] Prices = [1, 2, 3, 5, 8];

    // A grid is sbs: row 0 (the bottom) first, five cells a row. The rows hold Groot, Ant-Man, Hammer, Groot, Ant-Man, so that no line
    // runs past its first reel; the cells below change some of them.

    /// <summary>Four gauntlets on four rows and reels: the round at rate ×1; nothing paid on a line.</summary>
    private static readonly short[] FourGauntlets = [Gauntlet, AntMan, Hammer, Groot, AntMan, Groot, AntMan, Gauntlet, Groot, AntMan, Groot, Gauntlet, Hammer, Groot, Gauntlet];

    /// <summary>A fifth gauntlet: the round at rate ×2.</summary>
    private static readonly short[] FiveGauntlets = [Gauntlet, AntMan, Hammer, Gauntlet, AntMan, Groot, AntMan, Gauntlet, Groot, AntMan, Groot, Gauntlet, Hammer, Groot, Gauntlet];

    /// <summary>Three free spin symbols on three rows and reels: five free spins; nothing paid.</summary>
    private static readonly short[] ThreeFree = [Free, AntMan, Hammer, Groot, AntMan, Groot, AntMan, Free, Groot, AntMan, Groot, AntMan, Hammer, Groot, Free];

    /// <summary>Six free spin symbols: twenty free spins, as five.</summary>
    private static readonly short[] SixFree = [Free, AntMan, Free, Groot, AntMan, Groot, Free, Hammer, Free, AntMan, Groot, AntMan, Free, Groot, Free];

    /// <summary>Jackpots on the top row of reels 1, 3, 5 and both wild reels covered: lines 1, 8 and 16 (lid 0, 7, 15) make the pattern.</summary>
    private static readonly short[] Pop = [Groot, WildMarvel, Hammer, WildIronMan, AntMan, Groot, WildMarvel, Hammer, WildIronMan, AntMan, AvengerMachine.Jackpot, WildMarvel, AvengerMachine.Jackpot, WildIronMan, AvengerMachine.Jackpot];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_stone_round_is_paid_in_the_spins_transaction_to_the_coin_at_the_rate_of_its_gauntlets()
    {
        Assert.Equal((0L, 4, 0, false), Rules(FourGauntlets));
        Assert.Equal((0L, 5, 0, false), Rules(FiveGauntlets));
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var books = await world.BooksAsync();
        var house = await world.HouseAsync(Ct);

        await world.OrderAsync(player, Game, FourGauntlets, Ct);
        var four = (await world.SpinAsync(player, Game, 100, EveryLine, Ct)).Taken!;
        await world.OrderAsync(player, Game, FiveGauntlets, Ct);
        var five = (await world.SpinAsync(player, Game, 100, EveryLine, Ct)).Taken!;

        // The client's sum (DiabloBonusView.ts:105, 108): rate × the line's stake × the prices of the items, an item's id its price.
        foreach (var (taken, gauntlets, rate) in new[] { (four, 4, 1), (five, 5, 2) })
        {
            var round = taken.Bonus!;
            Assert.Equal(rate, round.Multiplier);
            Assert.InRange(round.Items.Count, 3, StoneBonus.Stones);
            Assert.All(round.Items, item => Assert.Contains((int)item, Prices));
            Assert.True(Stones.Holds(round, gauntlets));
            Assert.Equal(round.Items.Sum(item => (long)item) * 100 * rate, taken.BonusWon);
            Assert.Equal((2_000L, 2_000L, 0L, taken.BonusWon, 0), (taken.TotalBet, taken.Charged, taken.Won, taken.Paid, taken.FreeSpinsWon));
            Assert.Equal(1L, await world.LedgerTransactionsAsync(taken.SpinId));
            Assert.Equal(
                $"{rate}|{{{string.Join(',', round.Items)}}}|{taken.BonusWon}|0|2000|0",
                await db.ScalarAsync<string>(
                    $"SELECT bonus_multiplier || '|' || bonus_items::text || '|' || bonus_won || '|' || won || '|' || total_bet || '|' || free_spins_won FROM game.slot_spin WHERE id = {taken.SpinId}"));
        }

        Assert.Equal(Funds - 4_000 + four.BonusWon + five.BonusWon, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(500_000 + 40, await world.PoolAsync(Game, 100, Ct));
        Assert.Equal(house + 4_000 - 40 - four.BonusWon - five.BonusWon - 500_000, await world.HouseAsync(Ct));
        Assert.Equal(books, await world.BooksAsync());
    }

    [Fact]
    public async Task Free_spin_symbols_anywhere_keep_free_spins_on_all_twenty_lines_and_the_next_spin_spends_one()
    {
        Assert.Equal((0L, 0, 5, false), Rules(ThreeFree));
        Assert.Equal((0L, 0, 20, false), Rules(SixFree));
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var books = await world.BooksAsync();
        await world.OrderAsync(player, Game, ThreeFree, Ct);

        var won = (await world.SpinAsync(player, Game, 100, EveryLine, Ct)).Taken!;

        Assert.Equal((2_000L, 0L, 5, 5, false), (won.Charged, won.Paid, won.FreeSpinsWon, won.FreeSpinsLeft, won.Free));
        Assert.Equal($"5|{{{string.Join(',', EveryLine)}}}|{won.SpinId}", await FreeSpinsAsync(db, player, 100));

        // The next spin at the stake: free, on the 20 lines, the house betting for it.
        var free = (await world.SpinAsync(player, Game, 100, EveryLine, Ct)).Taken!;

        Assert.Equal((true, 0L, 2_000L), (free.Free, free.Charged, free.TotalBet));
        Assert.Equal(EveryLine, free.PlayedLines);
        Assert.Equal(4 + free.FreeSpinsWon, free.FreeSpinsLeft);
        Assert.Equal(Funds - 2_000 + free.Paid, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(books, await world.BooksAsync());

        // Six free spin symbols, at another stake: twenty, as five.
        await world.OrderAsync(player, Game, SixFree, Ct);
        var most = (await world.SpinAsync(player, Game, 1_000, EveryLine, Ct)).Taken!;
        Assert.Equal((20, 20, 0L, 20_000L), (most.FreeSpinsWon, most.FreeSpinsLeft, most.Paid, most.Charged));
        Assert.Equal(books, await world.BooksAsync());
    }

    [Fact]
    public async Task The_jackpots_pattern_pops_the_pool_once_and_the_house_brings_it_back_to_its_seed()
    {
        Assert.Equal((0L, 0, 0, true), Rules(Pop));
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var books = await world.BooksAsync();
        var house = await world.HouseAsync(Ct);
        await world.OrderAsync(player, Game, Pop, Ct);

        var taken = (await world.SpinAsync(player, Game, 100, EveryLine, Ct)).Taken!;

        // Three lines make the pattern; the first pops, the others pay nothing. The pool's first spin: the house brings it to its
        // seed of 500,000, the spin puts in 1% of 2,000, the pop takes it all, and the house brings it back to its seed.
        Assert.Equal([new LineWin(0, 0, true)], taken.Lines);
        Assert.Equal((0L, 500_020L, 500_020L), (taken.Won, taken.JackpotWon, taken.Paid));
        Assert.Equal(Funds - 2_000 + 500_020, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(500_000, await world.PoolAsync(Game, 100, Ct));
        Assert.Equal(house + 2_000 - 20 - 1_000_000, await world.HouseAsync(Ct));
        Assert.Equal(books, await world.BooksAsync());
        Assert.Equal(500_020L, await db.ScalarAsync<long>($"SELECT jackpot_won FROM game.slot_spin WHERE id = {taken.SpinId}"));
    }

    [Fact]
    public async Task Every_grid_a_drawn_spin_keeps_has_its_wild_reels_covered_whole()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var books = await world.BooksAsync();
        const int Spins = 120;
        for (var spin = 0; spin < Spins; spin++)
        {
            Assert.NotNull((await world.SpinAsync(player, Game, 100, EveryLine, Ct)).Taken);
        }

        // What the history shows is the grid the spin was paid on: a wild reel holds its wild in all three cells or in none. The
        // check has seen covered reels: with ~10% of a wild reel covered, 120 spins all without one is a chance of 1 in 10^10.
        var kept = await db.ScalarAsync<string>($"SELECT string_agg(symbols::text, ';' ORDER BY id) FROM game.slot_spin WHERE game_id = {Game}");
        var grids = kept.Split(';').Select(Grid).ToList();
        Assert.Equal(Spins, grids.Count);
        Assert.All(grids, grid => Assert.True(Machine.Accepts(grid), string.Join(',', grid)));
        var covered = grids.Sum(grid => (grid[1] == WildMarvel ? 1 : 0) + (grid[3] == WildIronMan ? 1 : 0));
        Assert.InRange(covered, 1, 2 * Spins);
        Assert.Equal(books, await world.BooksAsync());
    }

    private static (long Won, int BonusSymbols, int FreeSpins, bool Jackpot) Rules(short[] grid)
    {
        Assert.True(Machine.Accepts(grid));
        var outcome = Machine.Evaluate(grid, 100, EveryLine);
        return (outcome.Won, outcome.BonusSymbols, outcome.FreeSpins, outcome.Jackpot);
    }

    private static short[] Grid(string kept) =>
        [.. kept.Trim('{', '}').Split(',').Select(cell => short.Parse(cell, CultureInfo.InvariantCulture))];

    private static async Task<SlotWorld> WorldAsync(TestDatabase db)
    {
        var world = await SlotWorld.CreateAsync(db, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Game, open: true, "the tests", "open for the tests", Ct));
        return world;
    }

    /// <summary>remaining|lines|last_spin_id of the player's free spins at the stake.</summary>
    private static Task<string> FreeSpinsAsync(TestDatabase db, TestPlayer player, long stake) => db.ScalarAsync<string>(
        $"SELECT remaining || '|' || lines::text || '|' || last_spin_id FROM game.slot_free_spin WHERE player_id = {player.Id} AND game_id = {Game} AND stake = {stake}");
}
