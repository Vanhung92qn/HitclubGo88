using Games.Slots;
using Games.Slots.HaiTac;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using static Games.Slots.HaiTac.HaiTacMachine;

namespace Platform.Ledger.Tests.Slots;

/// <summary>
/// Hải Tặc's chain of free spins through the family's store, on real PostgreSQL through the RUNTIME role (docs/THIET-KE-SLOT-LON.md §18, E3):
/// a paid spin of four Free symbols opens a chain of eight; each free spin is drawn from the chain's state, its stuck reels Wild, and paid
/// to the coin by the free table; the reels it sticks go with the player's free spins to the next one; five Free symbols double every
/// line of the chain and nothing else; the chain ends clean. Its free spins take no lever (HT15). X2 of a win stops at three picks.
/// Paid spins are laid by an operator's order; free spins, which take no order, by the draws themselves (<see cref="Laid"/>).
/// </summary>
public sealed class HaiTacSpinStoreTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;
    private const long Stake = 1_000;
    private const short Game = Gid;

    /// <summary>What a spin of every line costs: the house bets it for a free spin, and the pool takes 1% of it either way.</summary>
    private const long TotalBet = Stake * LineCount;

    private static readonly HaiTacMachine Machine = new();
    private static readonly int[] EveryLine = [.. Enumerable.Range(0, LineCount)];

    // Paid grids are sbs: the bottom row first. Rows of Nines and Tens run on no line.

    /// <summary>Four Free symbols, on reels 1, 3, 5 of the bottom row and reel 1 of the top: a chain of 8 at ×1; nothing on a line.</summary>
    private static readonly short[] FourFree = [Free, Ten, Free, Ten, Free, Ten, Eight, Nine, Eight, Ten, Free, Ten, Nine, Ten, Nine];

    /// <summary>A fifth, on reel 5 of the top row: the chain at ×2.</summary>
    private static readonly short[] FiveFree = [Free, Ten, Free, Ten, Free, Ten, Eight, Nine, Eight, Ten, Free, Ten, Nine, Ten, Free];

    /// <summary>Five Aces on the middle row: line 1 pays 200, lines 16 and 17 (lid 15, 16) Ace · Ace for 2 each - 204 line stakes.</summary>
    private static readonly short[] Aces = [Nine, Ten, Nine, Ten, Nine, Ace, Ace, Ace, Ace, Ace, Nine, Ten, Nine, Ten, Nine];

    // Free spins' grids as laid, before the cover: three rows alike, so every line reads them the same.

    /// <summary>Coin · Pouch · Book · Coin · Pouch on every row: nothing; with reels 2 and 3 stuck, Coin runs four (80).</summary>
    private static readonly short[] Plain = Rows(Coin, Pouch, Book, Coin, Pouch);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_chain_of_eight_sticks_its_reels_spin_by_spin_and_pays_each_to_the_coin()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, store, laid) = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var books = await world.BooksAsync();

        await world.OrderAsync(player, Game, FourFree, Ct);
        var opened = (await store.SpinAsync(await world.SpinOrderAsync(player, Game, Stake, EveryLine, Ct), Ct)).Taken!;
        Assert.True(opened is { Free: false, Charged: TotalBet, Paid: 0, FreeSpinsWon: ChainSpins, FreeSpinsLeft: ChainSpins });
        Assert.Equal("8|0|1", await FreeRowAsync(db, player));
        Assert.Equal("0|1", await SpinChainAsync(db, opened.SpinId));

        // Spin by spin: what is laid, the reels stuck once it is spun, what it pays at ×1. A Wild laid anywhere on reel 2, 3 or 4 covers it.
        (short[] Laid, int Stuck, long Paid)[] chain =
        [
            (WithWild(Plain, row: 2, reel: 1), 0b0010, 0),                         // reel 2 sticks: Coin · Wild · Book, a run of two
            (Plain, 0b0010, 0),                                                     // reel 2 stays Wild, though no Wild is laid
            (WithWild(Plain, row: 1, reel: 2), 0b0110, LineCount * 80 * Stake),     // reel 3 sticks: Coin · Wild · Wild · Coin, four
            (Plain, 0b0110, LineCount * 80 * Stake),
            (WithWild(Rows(Pouch, Coin, Coin, Coin, Book), row: 0, reel: 3), 0b1110, LineCount * 35 * Stake), // reel 4: four Pouches
            (Plain, 0b1110, LineCount * 80 * Stake),
            (Plain, 0b1110, LineCount * 80 * Stake),
            (Plain, 0b1110, LineCount * 80 * Stake),
        ];

        var wallet = await world.Players.BalanceAsync(player.Main, Ct);
        long chainPaid = 0;
        for (var spin = 0; spin < chain.Length; spin++)
        {
            var (raw, stuck, paid) = chain[spin];
            laid.Lay(FreeReels, raw);
            var taken = (await store.SpinAsync(await world.SpinOrderAsync(player, Game, Stake, EveryLine, Ct), Ct)).Taken!;
            var shown = Covered(raw, stuck);

            Assert.Equal(shown, taken.Symbols);
            Assert.Equal(paid, taken.Paid);
            Assert.Equal(Machine.EvaluateFree(shown, Stake, EveryLine, 1).Lines, taken.Lines);
            Assert.True(taken is { Free: true, Charged: 0, TotalBet: TotalBet, FreeSpinsWon: 0, Jackpot: false, Bonus: null });
            Assert.Equal(ChainSpins - 1 - spin, taken.FreeSpinsLeft);
            Assert.Equal($"{stuck}|1", await SpinChainAsync(db, taken.SpinId));
            Assert.Equal(1L, await world.LedgerTransactionsAsync(taken.SpinId));
            chainPaid += paid;
            Assert.Equal(wallet + chainPaid, await world.Players.BalanceAsync(player.Main, Ct));

            // The player's free spins carry the chain on, and are back to no chain at all once it ends.
            Assert.Equal(spin < chain.Length - 1 ? $"{ChainSpins - 1 - spin}|{stuck}|1" : "0|0|1", await FreeRowAsync(db, player));
        }

        Assert.Equal(0, laid.Left);
        Assert.Equal(10_875_000, chainPaid);

        // Every spin, paid or free, put its 1% in the pool, the first one onto the seed; the books balance.
        Assert.Equal(5_000 * Stake + (9 * TotalBet / 100), await world.PoolAsync(Game, Stake, Ct));
        Assert.Equal(books, await world.BooksAsync());

        // The chain spent, the next spin is paid again, and starts no chain.
        await world.OrderAsync(player, Game, Aces, Ct);
        var next = (await store.SpinAsync(await world.SpinOrderAsync(player, Game, Stake, EveryLine, Ct), Ct)).Taken!;
        Assert.True(next is { Free: false, Charged: TotalBet, FreeSpinsLeft: 0 });
        Assert.Equal("0|0|1", await FreeRowAsync(db, player));
    }

    [Fact]
    public async Task Five_free_symbols_double_every_line_of_the_chain_and_a_spin_asked_again_reads_back_the_same()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, store, laid) = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        // The spin of five Free symbols is paid as it is (nothing here), never doubled; its chain is.
        await world.OrderAsync(player, Game, FiveFree, Ct);
        var opened = (await store.SpinAsync(await world.SpinOrderAsync(player, Game, Stake, EveryLine, Ct), Ct)).Taken!;
        Assert.True(opened is { Free: false, FreeSpinsWon: ChainSpins });
        Assert.Equal("8|0|2", await FreeRowAsync(db, player));
        Assert.Equal("0|1", await SpinChainAsync(db, opened.SpinId));

        // Reels 2 and 3 covered by Wilds laid on the middle row: Coin runs four on each line, 80 line stakes, twice.
        var raw = WithWild(WithWild(Plain, row: 1, reel: 1), row: 1, reel: 2);
        laid.Lay(FreeReels, raw);
        var wallet = await world.Players.BalanceAsync(player.Main, Ct);
        var order = await world.SpinOrderAsync(player, Game, Stake, EveryLine, Ct);
        var free = (await store.SpinAsync(order, Ct)).Taken!;

        Assert.Equal(EveryLine.Select(lid => new LineWin(lid, 2 * 80 * Stake, false)), free.Lines);
        Assert.Equal(LineCount * 2 * 80 * Stake, free.Paid);
        Assert.Equal(wallet + free.Paid, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal("6|2", await SpinChainAsync(db, free.SpinId));
        Assert.Equal("7|6|2", await FreeRowAsync(db, player));

        // Asked again with the same order: the spin it applied, read on the free table at ×2, not a second one, and no draw.
        var again = (await store.SpinAsync(order, Ct)).Taken!;
        Assert.Equal((free.SpinId, free.Paid, free.FreeSpinsLeft, true), (again.SpinId, again.Paid, again.FreeSpinsLeft, again.Free));
        Assert.Equal(free.Lines, again.Lines);
        Assert.Equal(free.Symbols, again.Symbols);
        Assert.Equal(1L, await world.LedgerTransactionsAsync(free.SpinId));
        Assert.Equal(wallet + free.Paid, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal("7|6|2", await FreeRowAsync(db, player));
        Assert.Equal(0, laid.Left);
    }

    [Fact]
    public async Task An_order_and_the_auto_lose_wait_for_the_next_paid_spin_and_spare_the_chain()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, store, laid) = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, Game, FourFree, Ct);
        Assert.Equal(ChainSpins, (await store.SpinAsync(await world.SpinOrderAsync(player, Game, Stake, EveryLine, Ct), Ct)).Taken!.FreeSpinsLeft);

        // Every spin of the game to lose, and an order for this player's next spin: the chain plays as drawn, and wins.
        await world.SetAutoLoseAsync(Game, PayRates.Scale, Ct);
        await world.OrderAsync(player, Game, Aces, Ct);
        for (var spin = 0; spin < ChainSpins; spin++)
        {
            var raw = spin == 0 ? WithWild(WithWild(Plain, row: 0, reel: 1), row: 2, reel: 2) : Plain;
            laid.Lay(FreeReels, raw);
            var taken = (await store.SpinAsync(await world.SpinOrderAsync(player, Game, Stake, EveryLine, Ct), Ct)).Taken!;
            Assert.True(taken.Free);
            Assert.Equal(LineCount * 80 * Stake, taken.Paid);
            Assert.Equal("1", await db.ScalarAsync<string>($"SELECT outcome_from::text FROM game.slot_spin WHERE id = {taken.SpinId}"));
            Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_force WHERE player_id = {player.Id} AND status = 1"));
        }

        // The order is the next paid spin's: forced, then consumed.
        var paid = (await store.SpinAsync(await world.SpinOrderAsync(player, Game, Stake, EveryLine, Ct), Ct)).Taken!;
        Assert.False(paid.Free);
        Assert.Equal(Aces, paid.Symbols);
        Assert.Equal(204 * Stake, paid.Paid);
        Assert.Equal("2", await db.ScalarAsync<string>($"SELECT outcome_from::text FROM game.slot_spin WHERE id = {paid.SpinId}"));
        Assert.Equal($"2|{paid.SpinId}", await db.ScalarAsync<string>($"SELECT status || '|' || applied_spin_id FROM game.slot_force WHERE player_id = {player.Id} ORDER BY id DESC LIMIT 1"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_force WHERE player_id = {player.Id} AND status = 1"));
        Assert.Equal(0, laid.Left);
    }

    [Fact]
    public async Task Two_free_spins_racing_are_spun_one_after_the_other_each_from_the_chain_the_other_left()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, store, laid) = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var books = await world.BooksAsync();
        await world.OrderAsync(player, Game, FourFree, Ct);
        await store.SpinAsync(await world.SpinOrderAsync(player, Game, Stake, EveryLine, Ct), Ct);

        // The first of the two to take the lock sticks reel 2; the second finds it stuck.
        laid.Lay(FreeReels, WithWild(Plain, row: 1, reel: 1));
        laid.Lay(FreeReels, Plain);
        var orders = new[] { await world.SpinOrderAsync(player, Game, Stake, EveryLine, Ct), await world.SpinOrderAsync(player, Game, Stake, EveryLine, Ct) };
        var spun = await Task.WhenAll(orders.Select(order => store.SpinAsync(order, Ct)));

        var bySpin = spun.Select(result => result.Taken!).OrderBy(taken => taken.FreeSpinsLeft).ToArray();
        Assert.Equal([6, 7], bySpin.Select(taken => taken.FreeSpinsLeft));
        Assert.All(bySpin, taken => Assert.Equal(Covered(Plain, 0b0010), taken.Symbols));
        Assert.Equal("6|2|1", await FreeRowAsync(db, player));
        Assert.Equal(2L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_spin WHERE player_id = {player.Id} AND free_spin AND sticky_reels = 2"));
        Assert.Equal(books, await world.BooksAsync());
        Assert.Equal(0, laid.Left);
    }

    [Fact]
    public async Task A_win_gambled_on_x2_is_paid_out_on_its_own_at_the_third_win()
    {
        Assert.Equal(204 * Stake, Machine.Evaluate(Aces, Stake, EveryLine).Won);
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, store, _) = await WorldAsync(db);
        var gambles = new SlotGambleStore(db.App, db.Ledger, TimeProvider.System, new AlwaysWins(), SlotWorld.SignUpClosed, TimeSpan.Zero);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, Game, Aces, Ct);
        await store.SpinAsync(await world.SpinOrderAsync(player, Game, Stake, EveryLine, Ct), Ct);
        var wallet = await world.Players.BalanceAsync(player.Main, Ct);

        long[] credits = [403_920, 799_761, 1_583_526];
        SlotGamblePicked? last = null;
        foreach (var credit in credits)
        {
            last = (await gambles.PickAsync(new SlotGambleOrder(await gambles.NextGambleIdAsync(Ct), player.Id, player.LoginId, Game), Ct)).Picked!;
            Assert.Equal(credit, last.Credit);
            Assert.Equal(credit == credits[^1], last.Collected);
        }

        Assert.Equal(wallet - (204 * Stake) + 1_583_526, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await db.Ledger.FindBalanceAsync(AccountKind.SlotGambleEscrow, last!.GambleId, Ct) ?? 0);
        Assert.Equal("204000|1583526|3|3|4", await db.ScalarAsync<string>($"SELECT base || '|' || credit || '|' || step || '|' || status || '|' || collected_by FROM game.slot_gamble WHERE id = {last.GambleId}"));
        Assert.Equal(
            SlotGambleRefusal.NothingToGamble,
            (await gambles.PickAsync(new SlotGambleOrder(await gambles.NextGambleIdAsync(Ct), player.Id, player.LoginId, Game), Ct)).Refusal);
    }

    private static async Task<(SlotWorld World, SlotSpinStore Store, Laid Laid)> WorldAsync(TestDatabase db)
    {
        var world = await SlotWorld.CreateAsync(db, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Game, open: true, "the tests", "open for the tests", Ct));
        var laid = new Laid();
        return (world, new SlotSpinStore(db.App, db.Ledger, TimeProvider.System, laid, SlotWorld.SignUpClosed), laid);
    }

    /// <summary>remaining|sticky_reels|multiplier of the player's free spins at 1,000.</summary>
    private static Task<string> FreeRowAsync(TestDatabase db, TestPlayer player) => db.ScalarAsync<string>(
        $"SELECT remaining || '|' || sticky_reels || '|' || multiplier FROM game.slot_free_spin WHERE player_id = {player.Id} AND game_id = {Game} AND stake = {Stake}");

    /// <summary>sticky_reels|multiplier of a spin's row.</summary>
    private static Task<string> SpinChainAsync(TestDatabase db, long spinId) =>
        db.ScalarAsync<string>($"SELECT sticky_reels || '|' || multiplier FROM game.slot_spin WHERE id = {spinId}");

    private static short[] Rows(params short[] row) => [.. row, .. row, .. row];

    private static short[] WithWild(short[] grid, int row, int reel)
    {
        short[] laid = [.. grid];
        laid[row * 5 + reel] = Wild;
        return laid;
    }

    /// <summary>A laid grid as a spin shows it: every reel stuck, or showing a Wild, Wild whole.</summary>
    private static short[] Covered(short[] grid, int stuck)
    {
        short[] shown = [.. grid];
        for (var reel = 1; reel <= 3; reel++)
        {
            var wild = (stuck >> reel & 1) == 1 || Enumerable.Range(0, 3).Any(row => grid[row * 5 + reel] == Wild);
            for (var row = 0; wild && row < 3; row++)
            {
                shown[row * 5 + reel] = Wild;
            }
        }

        return shown;
    }

    /// <summary>
    /// The draws of laid grids, cell by cell as <see cref="LineGrid.Draw"/> takes them (row by row, as sbs runs): each the place of its
    /// symbol in its reel's table. A draw nobody laid fails the test. Thread-safe: two spins race in one test.
    /// </summary>
    private sealed class Laid : IRandomSource
    {
        private readonly Queue<int> _draws = new();
        private readonly Lock _gate = new();

        public int Left
        {
            get
            {
                lock (_gate)
                {
                    return _draws.Count;
                }
            }
        }

        public void Lay(IReadOnlyList<WeightedSymbols> reels, short[] grid)
        {
            lock (_gate)
            {
                for (var at = 0; at < grid.Length; at++)
                {
                    _draws.Enqueue(IndexOf(reels[at % 5], grid[at]));
                }
            }
        }

        public int NextBelow(int exclusiveMax)
        {
            lock (_gate)
            {
                Assert.True(_draws.TryDequeue(out var draw), "A draw nobody laid.");
                Assert.InRange(draw, 0, exclusiveMax - 1);
                return draw;
            }
        }

        private static int IndexOf(WeightedSymbols table, short symbol)
        {
            var index = 0;
            foreach (var (each, weight) in table.Weights)
            {
                if (each == symbol)
                {
                    return index;
                }

                index += weight;
            }

            throw new ArgumentException($"The reel holds no {symbol}.", nameof(symbol));
        }
    }

    /// <summary>X2's picks: every one wins.</summary>
    private sealed class AlwaysWins : IRandomSource
    {
        public int NextBelow(int exclusiveMax) => 0;
    }
}
