using Games.Slots;
using Games.Slots.MiniPoker;
using Games.Slots.ThanTai;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Slots;

/// <summary>
/// A big slot's spin as one ledger transaction, on real PostgreSQL through the RUNTIME role (docs/THIET-KE-SLOT-LON.md §5.1, §7):
/// free spins kept per stake and spent on the lines that won them, the house betting in the player's place; a bonus round drawn
/// whole and paid with the spin; the same order read back whole; killed at any point; the last free spin spent once by spins at
/// once; every mini slot's spin as it was.
/// </summary>
public sealed class BigSlotSpinStoreTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;
    private const short Game = ThanTaiMachine.Gid;

    private static readonly int[] EveryLine = [.. Enumerable.Range(0, 25)];
    private static readonly int[] TenLines = [.. Enumerable.Range(0, 10)];

    /// <summary>Every line reads Queen, King, Jack, Jack, Jack: nothing pays, nothing is scattered.</summary>
    private static readonly short[] Blank = [7, 6, 8, 8, 8, 7, 6, 8, 8, 8, 7, 6, 8, 8, 8];

    /// <summary>Five Aces on the middle row: line 1 (lid 0) pays 150 stakes, no other line pays.</summary>
    private static readonly short[] Aces = [7, 6, 8, 8, 8, 5, 5, 5, 5, 5, 7, 6, 8, 8, 8];

    /// <summary>Three scatters off every line's run: three free spins, nothing paid.</summary>
    private static readonly short[] Scatters = [7, 6, 8, 9, 8, 7, 6, 8, 8, 8, 7, 6, 9, 8, 9];

    /// <summary>Three bonus symbols the same way: the bonus round, nothing else.</summary>
    private static readonly short[] Cats = [7, 6, 8, 10, 8, 7, 6, 8, 8, 8, 7, 6, 10, 8, 10];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_paid_spin_moves_its_bet_its_pay_and_its_share_of_the_pool_to_the_coin()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var books = await world.BooksAsync();
        var house = await world.HouseAsync(Ct);
        await world.OrderAsync(player, Game, Aces, Ct);

        var taken = (await world.SpinAsync(player, Game, 100, EveryLine, Ct)).Taken!;

        Assert.Equal((2_500L, 2_500L, 15_000L, false), (taken.TotalBet, taken.Charged, taken.Paid, taken.Free));
        Assert.Equal((0, 0, (PickBonusRound?)null, 0L), (taken.FreeSpinsWon, taken.FreeSpinsLeft, taken.Bonus, taken.BonusWon));
        Assert.Equal(EveryLine, taken.PlayedLines);
        Assert.Equal(Funds - 2_500 + 15_000, await world.Players.BalanceAsync(player.Main, Ct));

        // 1% of 2,500 goes in; the house brings the pool to its seed of 500,000, keeps the rest of the bet and pays the line.
        Assert.Equal(500_000 + 25, await world.PoolAsync(Game, 100, Ct));
        Assert.Equal(house + 2_475 - 15_000 - 500_000, await world.HouseAsync(Ct));
        Assert.Equal(books, await world.BooksAsync());
        Assert.Equal(1L, await world.LedgerTransactionsAsync(taken.SpinId));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"""
            SELECT count(*) FROM game.slot_spin
             WHERE id = {taken.SpinId} AND NOT free_spin AND free_spins_won = 0 AND free_spins_left = 0
               AND bonus_won = 0 AND bonus_multiplier IS NULL AND bonus_items IS NULL AND total_bet = 2500 AND contribution = 25 AND won = 15000
            """));
    }

    [Fact]
    public async Task Three_scatters_keep_three_free_spins_at_the_stake_on_the_lines_of_the_spin()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, Game, Scatters, Ct);

        var taken = (await world.SpinAsync(player, Game, 100, TenLines, Ct)).Taken!;

        Assert.Equal((3, 3, 0L, false), (taken.FreeSpinsWon, taken.FreeSpinsLeft, taken.Paid, taken.Free));
        Assert.Equal($"3|{{0,1,2,3,4,5,6,7,8,9}}|{taken.SpinId}", await FreeSpinsAsync(db, player, 100));
        Assert.Equal(Funds - 1_000, await world.Players.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_free_spin_charges_nothing_plays_the_lines_that_won_it_and_the_house_bets_for_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, Game, Scatters, Ct);
        await world.SpinAsync(player, Game, 100, TenLines, Ct);
        var balance = await world.Players.BalanceAsync(player.Main, Ct);
        var pool = await world.PoolAsync(Game, 100, Ct);
        var house = await world.HouseAsync(Ct);
        var books = await world.BooksAsync();
        await world.OrderAsync(player, Game, Aces, Ct);

        // The client names all 25 lines: the free spin plays the ten that won it.
        var taken = (await world.SpinAsync(player, Game, 100, EveryLine, Ct)).Taken!;

        Assert.True(taken.Free);
        Assert.Equal(TenLines, taken.PlayedLines);
        Assert.Equal((1_000L, 0L, 15_000L, 2), (taken.TotalBet, taken.Charged, taken.Paid, taken.FreeSpinsLeft));
        Assert.Equal(balance + 15_000, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(pool + 10, await world.PoolAsync(Game, 100, Ct));
        Assert.Equal(house - 10 - 15_000, await world.HouseAsync(Ct));
        Assert.Equal(books, await world.BooksAsync());
        Assert.Equal($"2|{{0,1,2,3,4,5,6,7,8,9}}|{taken.SpinId}", await FreeSpinsAsync(db, player, 100));
        Assert.Equal("t|{0,1,2,3,4,5,6,7,8,9}|1000|10|2", await db.ScalarAsync<string>(
            $"SELECT (CASE WHEN free_spin THEN 't' ELSE 'f' END) || '|' || lines::text || '|' || total_bet || '|' || contribution || '|' || free_spins_left FROM game.slot_spin WHERE id = {taken.SpinId}"));
    }

    [Fact]
    public async Task Free_spins_won_during_a_free_spin_add_to_those_left()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, Game, Scatters, Ct);
        await world.SpinAsync(player, Game, 100, TenLines, Ct);
        await world.OrderAsync(player, Game, Scatters, Ct);

        var taken = (await world.SpinAsync(player, Game, 100, TenLines, Ct)).Taken!;

        Assert.True(taken.Free);
        Assert.Equal((3, 5), (taken.FreeSpinsWon, taken.FreeSpinsLeft));
        Assert.Equal($"5|{{0,1,2,3,4,5,6,7,8,9}}|{taken.SpinId}", await FreeSpinsAsync(db, player, 100));
    }

    [Fact]
    public async Task Another_stake_neither_spends_nor_changes_the_free_spins_and_the_last_one_runs_out()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, Game, Scatters, Ct);
        var award = (await world.SpinAsync(player, Game, 100, TenLines, Ct)).Taken!;

        await world.OrderAsync(player, Game, Blank, Ct);
        var other = (await world.SpinAsync(player, Game, 1_000, EveryLine, Ct)).Taken!;
        Assert.False(other.Free);
        Assert.Equal(25_000, other.Charged);
        Assert.Equal(0, other.FreeSpinsLeft);
        Assert.Equal($"3|{{0,1,2,3,4,5,6,7,8,9}}|{award.SpinId}", await FreeSpinsAsync(db, player, 100));

        for (var left = 2; left >= 0; left--)
        {
            await world.OrderAsync(player, Game, Blank, Ct);
            var spent = (await world.SpinAsync(player, Game, 100, EveryLine, Ct)).Taken!;
            Assert.True(spent.Free);
            Assert.Equal(left, spent.FreeSpinsLeft);
        }

        await world.OrderAsync(player, Game, Blank, Ct);
        var paid = (await world.SpinAsync(player, Game, 100, EveryLine, Ct)).Taken!;
        Assert.False(paid.Free);
        Assert.Equal(2_500, paid.Charged);
        Assert.StartsWith("0|", await FreeSpinsAsync(db, player, 100), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_bonus_round_is_drawn_whole_and_paid_in_the_spins_transaction()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var books = await world.BooksAsync();
        await world.OrderAsync(player, Game, Cats, Ct);

        var taken = (await world.SpinAsync(player, Game, 100, EveryLine, Ct)).Taken!;

        var round = taken.Bonus!;
        var treasure = ThanTaiMachine.LuckyCatTreasure;
        Assert.True(treasure.Holds(round, 3));
        Assert.Equal(treasure.Pays(round, 100, 25), taken.BonusWon);
        Assert.True(taken.BonusWon >= 2 * 2_500);
        Assert.Equal(taken.BonusWon, taken.Paid);
        Assert.Equal(Funds - 2_500 + taken.BonusWon, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(books, await world.BooksAsync());
        Assert.Equal(
            $"{round.Multiplier}|{{{string.Join(',', round.Items)}}}|{taken.BonusWon}",
            await db.ScalarAsync<string>($"SELECT bonus_multiplier || '|' || bonus_items::text || '|' || bonus_won FROM game.slot_spin WHERE id = {taken.SpinId}"));
    }

    [Fact]
    public async Task Asked_again_the_same_order_tells_the_same_free_spin_and_bonus_round_and_moves_money_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, Game, Scatters, Ct);
        await world.SpinAsync(player, Game, 100, TenLines, Ct);
        await world.OrderAsync(player, Game, Cats, Ct);
        var order = await world.SpinOrderAsync(player, Game, 100, EveryLine, Ct);

        var first = (await world.Store.SpinAsync(order, Ct)).Taken!;
        var balance = await world.Players.BalanceAsync(player.Main, Ct);
        var again = (await world.Store.SpinAsync(order, Ct)).Taken!;

        Assert.True(first.Free);
        Assert.Equal((first.Free, first.FreeSpinsLeft, first.BonusWon, first.Paid, first.TotalBet), (again.Free, again.FreeSpinsLeft, again.BonusWon, again.Paid, again.TotalBet));
        Assert.Equal(first.Bonus!.Multiplier, again.Bonus!.Multiplier);
        Assert.Equal(first.Bonus.Items, again.Bonus.Items);
        Assert.Equal(first.PlayedLines, again.PlayedLines);
        Assert.Equal(first.Symbols, again.Symbols);
        Assert.Equal(balance, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(1L, await world.LedgerTransactionsAsync(order.SpinId));
        Assert.StartsWith("2|", await FreeSpinsAsync(db, player, 100), StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(SlotSpinStoreTests.EveryFaultPoint), MemberType = typeof(SlotSpinStoreTests))]
    public async Task Killed_at_any_point_a_free_spin_is_whole_or_not_at_all_and_the_same_order_settles_it(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, Game, Scatters, Ct);
        await world.SpinAsync(player, Game, 100, TenLines, Ct);
        var balance = await world.Players.BalanceAsync(player.Main, Ct);
        var books = await world.BooksAsync();
        await world.OrderAsync(player, Game, Aces, Ct);
        var order = await world.SpinOrderAsync(player, Game, 100, EveryLine, Ct);
        var terminated = false;
        var fault = new OneShotFault(point, async (connection, ct) => terminated = await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        db.Ledger.FaultInjector = fault.InjectAsync;

        var error = await Record.ExceptionAsync(() => world.Store.SpinAsync(order, Ct));

        db.Ledger.FaultInjector = null;
        Assert.True(fault.Fired, $"The ledger never reached {point}.");
        Assert.True(terminated);
        Assert.True(error is LedgerOutcomeUnknownException or LedgerUnavailableException, $"Not an outcome to ask again about: {error}");
        Assert.Equal(1L, await world.SpinCountAsync());
        Assert.StartsWith("3|", await FreeSpinsAsync(db, player, 100), StringComparison.Ordinal);
        Assert.Equal(balance, await world.Players.BalanceAsync(player.Main, Ct));

        var taken = (await world.Store.SpinAsync(order, Ct)).Taken!;
        Assert.True(taken.Free);
        Assert.Equal(15_000, taken.Paid);
        Assert.StartsWith("2|", await FreeSpinsAsync(db, player, 100), StringComparison.Ordinal);
        Assert.Equal(balance + 15_000, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(books, await world.BooksAsync());
    }

    [Fact]
    public async Task The_last_free_spin_is_spent_once_by_many_spins_at_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, Game, Scatters, Ct);
        await world.SpinAsync(player, Game, 100, TenLines, Ct);
        for (var i = 0; i < 2; i++)
        {
            await world.OrderAsync(player, Game, Blank, Ct);
            await world.SpinAsync(player, Game, 100, TenLines, Ct);
        }

        Assert.StartsWith("1|", await FreeSpinsAsync(db, player, 100), StringComparison.Ordinal);

        // Every spin pays nothing and opens nothing, so the count of free spins is the count spent.
        await world.SetAutoLoseAsync(Game, 10_000, Ct);
        var balance = await world.Players.BalanceAsync(player.Main, Ct);
        var books = await world.BooksAsync();
        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => world.SpinAsync(player, Game, 100, EveryLine, Ct), Ct)));

        Assert.All(results, result => Assert.NotNull(result.Taken));
        Assert.Single(results, result => result.Taken!.Free);
        Assert.Equal(balance - (19 * 2_500), await world.Players.BalanceAsync(player.Main, Ct));
        Assert.StartsWith("0|", await FreeSpinsAsync(db, player, 100), StringComparison.Ordinal);
        Assert.Equal(books, await world.BooksAsync());
    }

    [Fact]
    public async Task A_player_short_of_the_bet_still_spends_a_free_spin_and_then_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(500, Ct);
        await world.OrderAsync(player, Game, Scatters, Ct);
        await world.SpinAsync(player, Game, 100, [0], Ct);
        Assert.Equal(400, await world.Players.BalanceAsync(player.Main, Ct));

        for (var i = 0; i < 3; i++)
        {
            await world.OrderAsync(player, Game, Blank, Ct);
            var free = await world.SpinAsync(player, Game, 100, EveryLine, Ct);
            Assert.True(free.Taken!.Free);
        }

        var refused = await world.SpinAsync(player, Game, 100, EveryLine, Ct);
        Assert.Equal(SlotSpinRefusal.InsufficientFunds, refused.Refusal);
        Assert.Equal(4L, await world.SpinCountAsync());
    }

    [Fact]
    public async Task A_mini_slots_spin_keeps_no_free_spin_and_no_bonus_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        var taken = (await world.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct)).Taken!;

        Assert.False(taken.Free);
        Assert.Equal((0, 0, 0L), (taken.FreeSpinsWon, taken.FreeSpinsLeft, taken.BonusWon));
        Assert.Null(taken.Bonus);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_free_spin"));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM game.slot_spin WHERE id = {taken.SpinId} AND NOT free_spin AND free_spins_won = 0 AND free_spins_left = 0 AND bonus_won = 0 AND bonus_items IS NULL"));
    }

    [Fact]
    public async Task A_bots_terms_on_a_big_slot_are_refused_and_nothing_is_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var bot = await world.BotAsync(Funds, Ct);
        var order = await world.SpinOrderAsync(bot, Game, 100, EveryLine, Ct) with { Bot = new SlotBotTerms(25, Pop: false) };

        var refused = await world.Store.SpinAsync(order, Ct);

        Assert.Equal(SlotSpinRefusal.NotAllowed, refused.Refusal);
        Assert.Equal(0L, await world.SpinCountAsync());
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
