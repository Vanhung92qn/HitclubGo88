using Games.Slots;
using Games.Slots.ThuyCung;
using Platform.Infrastructure.Games;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Slots;

/// <summary>
/// Thủy Cung's spins through the family's store, on real PostgreSQL through the RUNTIME role (docs/THIET-KE-SLOT-LON.md §16, C3):
/// a "Kho báu" paid in the spin's transaction to the coin by the client's own sum; clams keeping free spins by the best line, on
/// the spin's lines; five tridents popping the pool and the house bringing it back to its seed.
/// </summary>
public sealed class ThuyCungSpinStoreTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;
    private const short Game = ThuyCungMachine.Gid;

    private static readonly ThuyCungMachine Machine = new();
    private static readonly int[] EveryLine = [.. Enumerable.Range(0, 20)];
    private static readonly int[] TenLines = [.. Enumerable.Range(0, 10)];

    // A grid is sbs: row 0 (the bottom) first, five cells a row. The bottom and top rows below hold Mascot, Anglerfish,
    // OrangeFish, Mascot, Anglerfish: no line through them runs past its second reel.

    /// <summary>Three bottles from reel 1 on the middle row (line 1, lid 0): it pays ×1 and opens a round of three; nothing else.</summary>
    private static readonly short[] Bottles = [2, 3, 4, 2, 3, 0, 0, 0, 4, 2, 2, 3, 4, 2, 3];

    /// <summary>Four clams from reel 1 on the middle row: five free spins; nothing paid.</summary>
    private static readonly short[] FourClams = [2, 3, 4, 2, 3, 6, 6, 6, 6, 2, 2, 3, 4, 2, 3];

    /// <summary>Five clams on the middle row, four on the top one: many lines of 15 and of 5 - the best, 15, is kept.</summary>
    private static readonly short[] ClamsEverywhere = [2, 3, 4, 2, 3, 6, 6, 6, 6, 6, 6, 6, 6, 6, 3];

    /// <summary>Five tridents on the middle row: the pop, nothing else.</summary>
    private static readonly short[] Tridents = [2, 3, 4, 2, 3, 1, 1, 1, 1, 1, 2, 3, 4, 2, 3];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_treasure_round_is_paid_in_the_spins_transaction_to_the_coin_by_the_clients_own_sum()
    {
        var rules = Machine.Evaluate(Bottles, 100, EveryLine);
        Assert.Equal((100L, 3, 0, false), (rules.Won, rules.BonusSymbols, rules.FreeSpins, rules.Jackpot));
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var books = await world.BooksAsync();
        var house = await world.HouseAsync(Ct);
        await world.OrderAsync(player, Game, Bottles, Ct);

        var taken = (await world.SpinAsync(player, Game, 100, EveryLine, Ct)).Taken!;

        // The client's sum (MIBBonusView.ts:286-289): every item's price × the line's stake × 1 + the compasses. A round of three
        // bottles: a pearl holds 5 line stakes, a pot its own price.
        var round = taken.Bonus!;
        var compasses = round.Items.Count(item => item == TreasureBonus.Compass);
        var held = round.Items.Sum(item => item switch
        {
            TreasureBonus.Compass => 0,
            TreasureBonus.Pearl => 5,
            _ => ThuyCungMachine.Treasure.Pots[item - 1],
        });
        Assert.InRange(round.Items.Count, 3, 5);
        Assert.Equal(1 + compasses, round.Multiplier);
        Assert.True(ThuyCungMachine.Treasure.Holds(round, 3));
        Assert.Equal(held * 100L * round.Multiplier, taken.BonusWon);
        Assert.Equal((2_000L, 2_000L, 100L, 100L + taken.BonusWon), (taken.TotalBet, taken.Charged, taken.Won, taken.Paid));

        Assert.Equal(Funds - 2_000 + 100 + taken.BonusWon, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(500_000 + 20, await world.PoolAsync(Game, 100, Ct));
        Assert.Equal(house + 2_000 - 20 - 100 - taken.BonusWon - 500_000, await world.HouseAsync(Ct));
        Assert.Equal(books, await world.BooksAsync());
        Assert.Equal(1L, await world.LedgerTransactionsAsync(taken.SpinId));
        Assert.Equal(
            $"{round.Multiplier}|{{{string.Join(',', round.Items)}}}|{taken.BonusWon}|100|2000|0",
            await db.ScalarAsync<string>(
                $"SELECT bonus_multiplier || '|' || bonus_items::text || '|' || bonus_won || '|' || won || '|' || total_bet || '|' || free_spins_won FROM game.slot_spin WHERE id = {taken.SpinId}"));
    }

    [Fact]
    public async Task Clams_keep_free_spins_by_the_best_line_on_the_spins_lines_and_the_next_spin_spends_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var books = await world.BooksAsync();
        await world.OrderAsync(player, Game, FourClams, Ct);

        var won = (await world.SpinAsync(player, Game, 100, TenLines, Ct)).Taken!;

        Assert.Equal((1_000L, 0L, 5, 5, false), (won.Charged, won.Paid, won.FreeSpinsWon, won.FreeSpinsLeft, won.Free));
        Assert.Equal($"5|{{{string.Join(',', TenLines)}}}|{won.SpinId}", await FreeSpinsAsync(db, player, 100));

        // The next spin at the stake, on every line asked: free, on the ten lines that won it, the house betting for it.
        var free = (await world.SpinAsync(player, Game, 100, EveryLine, Ct)).Taken!;

        Assert.Equal((true, 0L, 1_000L), (free.Free, free.Charged, free.TotalBet));
        Assert.Equal(TenLines, free.PlayedLines);
        Assert.Equal(4 + free.FreeSpinsWon, free.FreeSpinsLeft);
        Assert.Equal(Funds - 1_000 + free.Paid, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(books, await world.BooksAsync());

        // Five clams on one line and four on others: 15, the best line's, not their sum.
        await world.OrderAsync(player, Game, ClamsEverywhere, Ct);
        var best = (await world.SpinAsync(player, Game, 1_000, EveryLine, Ct)).Taken!;
        Assert.Equal((15, 15, 0L), (best.FreeSpinsWon, best.FreeSpinsLeft, best.Paid));
        Assert.Equal(15, Machine.Evaluate(ClamsEverywhere, 1_000, EveryLine).FreeSpins);
    }

    [Fact]
    public async Task Five_tridents_pop_the_pool_and_the_house_brings_it_back_to_its_seed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var books = await world.BooksAsync();
        var house = await world.HouseAsync(Ct);
        await world.OrderAsync(player, Game, Tridents, Ct);

        var taken = (await world.SpinAsync(player, Game, 100, EveryLine, Ct)).Taken!;

        // The pool's first spin: the house brings it to its seed of 500,000, the spin puts in 1% of 2,000, the pop takes it all,
        // and the house brings it back to its seed.
        Assert.Equal((0L, 500_020L, 500_020L), (taken.Won, taken.JackpotWon, taken.Paid));
        Assert.Equal([new LineWin(0, 0, true)], taken.Lines);
        Assert.Equal(Funds - 2_000 + 500_020, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(500_000, await world.PoolAsync(Game, 100, Ct));
        Assert.Equal(house + 2_000 - 20 - 1_000_000, await world.HouseAsync(Ct));
        Assert.Equal(books, await world.BooksAsync());
        Assert.Equal(500_020L, await db.ScalarAsync<long>($"SELECT jackpot_won FROM game.slot_spin WHERE id = {taken.SpinId}"));
    }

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
