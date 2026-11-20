using Games.Slots.Cc30;
using Games.Slots.LocMaNhuY;
using static Games.Slots.LocMaNhuY.LocMaNhuYSymbol;

namespace Games.Slots.Tests;

/// <summary>
/// Lộc Mã Như Ý's rules (docs/THIET-KE-LOC-MA-NHU-Y.md §1 Q1–Q9, §2; the client's lines, paytable and bonus cells, docs/HOP-DONG-LOC-MA-NHU-Y.md
/// §4): the Horses' walk, the Drum and the Firework, the lines and their multipliers, the free game and its bar, the board a level carries,
/// and every order of the admin page.
/// </summary>
public sealed class LocMaNhuYRulesTests
{
    private static readonly CoinBet Bet = LocMaNhuYGame.Ladder.Of("70")!.Value;

    [Fact]
    public void The_bets_are_twenty_coins_of_fifty_to_fifty_thousand_keyed_one_to_nine_and_a()
    {
        Assert.Equal(
            [1_000L, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000],
            LocMaNhuYGame.Ladder.All.Select(bet => bet.TotalBet));
        Assert.Equal(["10", "20", "30", "40", "50", "60", "70", "80", "90", "a0"], LocMaNhuYGame.Ladder.All.Select(bet => bet.Id));
        Assert.Equal(500_000, LocMaNhuYGame.Pools.Seed(JackpotTier.Grand, LocMaNhuYGame.Ladder.Of("10")!.Value));
        Assert.Equal(500_000_000, LocMaNhuYGame.Pools.Seed(JackpotTier.Grand, LocMaNhuYGame.Ladder.Of("a0")!.Value));
        Assert.Equal(1_000, LocMaNhuYGame.Pools.Contribution(JackpotTier.Grand, Bet));
    }

    [Fact]
    public void The_twenty_lines_and_the_paytable_are_the_clients()
    {
        Assert.Equal(20, LocMaNhuYSymbols.Lines.Count);
        Assert.Equal([1, 4, 7, 10, 13], LocMaNhuYSymbols.Lines.CellsOf(1));
        Assert.Equal([0, 3, 6, 9, 12], LocMaNhuYSymbols.Lines.CellsOf(2));
        Assert.Equal([0, 4, 8, 10, 12], LocMaNhuYSymbols.Lines.CellsOf(4));
        Assert.Equal([0, 3, 7, 11, 14], LocMaNhuYSymbols.Lines.CellsOf(20));
        Assert.Equal([0, 0, 150], Pays(Wild));
        Assert.Equal([25, 50, 100], Pays(GoldBag));
        Assert.Equal([20, 40, 80], Pays(CoinTree));
        Assert.Equal([15, 30, 60], Pays(JadeRing));
        Assert.Equal([10, 20, 40], Pays(Scroll));
        Assert.Equal([8, 15, 30], Pays(SilverIngot));
        Assert.Equal([5, 10, 20], Pays(Toad));
        Assert.All(new[] { Ace, King, Queen }, symbol => Assert.Equal([2, 5, 10], Pays(symbol)));
        Assert.Equal(["2", "3", "4", "5", "6", "7", "8", "9", "J", "K1", "K2"], Enum.GetValues<LocMaNhuYSymbol>().Where(symbol => symbol != Wild).Select(LocMaNhuYSymbols.Code));
    }

    [Fact]
    public void A_line_through_two_jade_horses_pays_the_product_of_their_multipliers()
    {
        // Reels 3 and 5 Jade Horses (×4, ×2), the others gold bags: every line is five gold bags at 100, times 4 × 2 (Q1).
        var grid = Columns([GoldBag, GoldBag, GoldBag], [GoldBag, GoldBag, GoldBag], [JadeHorse, JadeHorse, JadeHorse], [GoldBag, GoldBag, GoldBag], [JadeHorse, JadeHorse, JadeHorse]);
        Assert.Equal([0, 0, 4, 0, 2], LocMaNhuYSymbols.MultipliersOf(grid));
        var lines = LocMaNhuYSymbols.LinesOf(grid);
        Assert.Equal(20, lines.Count);
        Assert.All(lines, line => Assert.Equal((GoldBag, 5, 800L), ((LocMaNhuYSymbol)line.Symbol, line.Count, line.Value)));

        // A Bronze Horse's 1 changes nothing; a combination short of a Jade's reel takes none of its multiplier.
        var short3 = Columns([Toad, Toad, Toad], [BronzeHorse, BronzeHorse, BronzeHorse], [Toad, Toad, Toad], [Ace, Ace, Ace], [JadeHorse, JadeHorse, JadeHorse]);
        Assert.All(LocMaNhuYSymbols.LinesOf(short3), line => Assert.Equal((Toad, 3, 5L), ((LocMaNhuYSymbol)line.Symbol, line.Count, line.Value)));
    }

    [Fact]
    public void Horses_walk_a_reel_two_after_the_drum_none_after_the_firework_and_the_jade_gains_its_multiplier()
    {
        var board = Board(Columns(Plain, Plain, [JadeHorse, JadeHorse, JadeHorse], Plain, [BronzeHorse, BronzeHorse, BronzeHorse]), LocMaNhuYBonus.Empty);
        Assert.Equal([0, 0, 4, 0, 1], LocMaNhuYSymbols.MultipliersOf(board.Matrix));

        var walked = Settle(board with { Left = LocMaNhuYBonus.Empty }, Columns(Plain, [JadeHorse, JadeHorse, JadeHorse], Plain, [BronzeHorse, BronzeHorse, BronzeHorse], Plain));
        Assert.Equal([0, 5, 0, 1, 0], LocMaNhuYSymbols.MultipliersOf(walked.Matrix));

        var drummed = Settle(board with { Left = LocMaNhuYBonus.Drum }, Columns([JadeHorse, JadeHorse, JadeHorse], Plain, [BronzeHorse, BronzeHorse, BronzeHorse], Plain, Plain));
        Assert.Equal([6, 0, 1, 0, 0], LocMaNhuYSymbols.MultipliersOf(drummed.Matrix));

        var held = Settle(board with { Left = LocMaNhuYBonus.Firework }, board.Matrix);
        Assert.Equal([0, 0, 4, 0, 1], LocMaNhuYSymbols.MultipliersOf(held.Matrix));

        // A grid that is not the walk is refused: the rules settle no other.
        Assert.Throws<ArgumentException>(() => Settle(board with { Left = LocMaNhuYBonus.Drum }, board.Matrix));
    }

    [Fact]
    public void A_horse_that_leaves_drops_high_paying_symbols_off_the_horses_reels()
    {
        // Reel 1 a Bronze Horse walks off: the drop lays 2s on three cells of no Horse.
        var board = Board(Columns([BronzeHorse, BronzeHorse, BronzeHorse], Plain, Plain, Plain, Plain), LocMaNhuYBonus.Empty);
        var grid = Columns(Plain, [GoldBag, Ace, King], Plain, [Queen, GoldBag, Ace], [King, Queen, GoldBag]);
        var play = LocMaNhuYGame.Settle(board, grid, new LocMaNhuYDrop(GoldBag, [3, 10, 14]), LocMaNhuYBonus.Empty, LocMaNhuYBonus.Empty, null);
        Assert.Equal([BronzeHorse], play.Gone);
        Assert.Throws<ArgumentException>(() => LocMaNhuYGame.Settle(board, grid, null, LocMaNhuYBonus.Empty, LocMaNhuYBonus.Empty, null));

        // Drawn: the drop takes 1 to 5 cells a leaving Horse, none on a reel a Horse stands on.
        var game = new LocMaNhuYGame();
        var random = new Xoshiro(1);
        var walking = Board(Columns([JadeHorse, JadeHorse, JadeHorse], [BronzeHorse, BronzeHorse, BronzeHorse], Plain, Plain, Plain), LocMaNhuYBonus.Drum);
        for (var at = 0; at < 500; at++)
        {
            var shown = LocMaNhuYGame.ReadShown(game.Spin(Bet, Carries(walking), Cc30SlotLevers.None, random).Shown);
            var drop = shown.Play.Drop!;
            Assert.Equal([JadeHorse, BronzeHorse], shown.Play.Gone);
            Assert.InRange(drop.Cells.Count, 2, 10);
            Assert.Contains(drop.Symbol, LocMaNhuYSymbols.HighPays);
            Assert.All(drop.Cells, cell => Assert.Equal(drop.Symbol, (shown.Play.Before ?? shown.Play.Matrix)[cell]));
        }
    }

    [Fact]
    public void A_drop_lays_every_cell_it_drew_while_cells_are_open()
    {
        // Bronze Horses on every reel, no Drum, no Firework: the one on reel 1 leaves, four stand — three cells are open (reel 5), and a drop of
        // three or more takes them all (TD[8]: two leaving Horses drop six of nine open cells).
        var game = new LocMaNhuYGame();
        var random = new Xoshiro(8);
        var full = Board(Columns([BronzeHorse, BronzeHorse, BronzeHorse], [BronzeHorse, BronzeHorse, BronzeHorse], [BronzeHorse, BronzeHorse, BronzeHorse],
            [BronzeHorse, BronzeHorse, BronzeHorse], [BronzeHorse, BronzeHorse, BronzeHorse]), LocMaNhuYBonus.Empty);
        var counts = Enumerable.Range(0, 300)
            .Select(_ => LocMaNhuYGame.ReadShown(game.Spin(Bet, Carries(full), Cc30SlotLevers.None, random).Shown).Play.Drop!.Cells.Count)
            .ToList();
        Assert.Equal([1, 2, 3], counts.Distinct().Order());
        Assert.InRange(counts.Count(count => count == 3), 150, 270);     // 70% of the draws are of 3 cells or more
    }

    [Fact]
    public void No_horse_comes_onto_reel_five_while_one_stands_there()
    {
        // The Firework held a Horse on reel 5 (Q6): the right cell shows no Horse, drawn or settled.
        var board = Board(Columns(Plain, Plain, Plain, Plain, [BronzeHorse, BronzeHorse, BronzeHorse]), LocMaNhuYBonus.Firework);
        Assert.Throws<ArgumentException>(() => LocMaNhuYGame.Settle(board, board.Matrix, null, LocMaNhuYBonus.Empty, LocMaNhuYBonus.JadeHorse, null));
        var game = new LocMaNhuYGame();
        var random = new Xoshiro(2);
        for (var at = 0; at < 2_000; at++)
        {
            var play = LocMaNhuYGame.ReadShown(game.Spin(Bet, Carries(board), Cc30SlotLevers.None, random).Shown).Play;
            Assert.Null(LocMaNhuYSymbols.HorseOf(play.Right));
            Assert.Null(play.Before);
        }
    }

    [Fact]
    public void The_firework_pays_every_horse_on_the_grid_its_multiplier_of_total_bets_new_ones_too()
    {
        // TD[2]: a Jade ×4 on reel 3, the Firework, a Bronze Horse coming onto reel 5 ⇒ 2 Horses, 4 + 1 total bets.
        var board = Board(Columns(Plain, Plain, Plain, Plain, [JadeHorse, JadeHorse, JadeHorse]), LocMaNhuYBonus.Drum);
        var play = LocMaNhuYGame.Settle(board, Columns(Plain, Plain, [JadeHorse, JadeHorse, JadeHorse], Plain, Plain), null, LocMaNhuYBonus.Firework, LocMaNhuYBonus.BronzeHorse, null);
        Assert.Equal([4, 1], play.Prize);
        var step = LocMaNhuYGame.PaidSpin(Bet, board, play, OutcomeSource.Drawn, false);
        Assert.Equal((5 * Bet.TotalBet) + Bet.Pay(play.LineCoins), step.Won);

        // No Horse on the grid: the Firework pays nothing.
        Assert.Empty(LocMaNhuYGame.Settle(LocMaNhuYBoard.Starting, Columns(Plain, Plain, Plain, Plain, Plain), null, LocMaNhuYBonus.Firework, LocMaNhuYBonus.Empty, null).Prize);
    }

    [Fact]
    public void A_level_carries_its_board_from_one_paid_spin_to_the_next_and_the_free_game_leaves_it_alone()
    {
        var game = new LocMaNhuYGame();
        var random = new Xoshiro(3);
        var carries = Cc30SlotCarries.None;
        var seen = 0;
        for (var at = 0; at < 3_000; at++)
        {
            var before = LocMaNhuYGame.CarryOf(carries, Bet.BetLevel);
            var step = game.Spin(Bet, carries, Cc30SlotLevers.None, random);
            var shown = LocMaNhuYGame.ReadShown(step.Shown);
            Assert.Equal(shown.Play.Board, LocMaNhuYGame.CarryOf(Carries(step.Carry!), Bet.BetLevel), new BoardComparer());

            // Every Horse that stood before the spin walked by the left cell of the spin before, or left.
            var (stays, _) = Walk(before);
            Assert.Equal(stays, LocMaNhuYSymbols.HorsesOf(shown.Play.Before ?? shown.Play.Matrix));
            seen += before.HasHorses ? 1 : 0;
            if (step.Next is not null)
            {
                Assert.Equal(shown.Play.Board, shown.After.Paid, new BoardComparer());
                while (step.Next is { } next)
                {
                    step = game.Advance(step.State, next, 0, random)!;
                    Assert.Null(step.Carry);
                    Assert.Equal(shown.Play.Board, LocMaNhuYGame.Read(step.State).Paid, new BoardComparer());
                }
            }

            carries = Carries(LocMaNhuYGame.Write(shown.Play.Board));
        }

        Assert.True(seen > 300, $"Only {seen} spins on a board of Horses.");
    }

    [Fact]
    public void The_free_game_starts_with_no_horse_and_its_first_spin_brings_one_and_eight_points_pop_the_grand_alone()
    {
        var game = new LocMaNhuYGame();
        var random = new Xoshiro(4);
        var popped = 0;
        for (var at = 0; at < 2_000; at++)
        {
            var step = game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(LocMaNhuYOrders.FreeGame, null), 0), random);
            var session = LocMaNhuYGame.Read(step.State);
            Assert.Equal((LocMaNhuYGame.FreeSpins, LocMaNhuYGame.FreeSpins, 0), (session.Free!.Left, session.Free.Total, session.Free.Points));
            Assert.False(session.Free.Board.HasHorses);
            var first = true;
            while (step.Next is { } next)
            {
                var before = LocMaNhuYGame.Read(step.State).Free!;
                step = game.Advance(step.State, next, 0, random)!;
                var shown = LocMaNhuYGame.ReadShown(step.Shown);
                var free = shown.After.Free!;
                Assert.Equal(shown.Play.Gone.Sum(LocMaNhuYSymbols.SpinsOf) + shown.Play.Scatters, shown.FreeSpinsWon);
                Assert.Equal(before.Total + shown.FreeSpinsWon, free.Total);
                Assert.Equal(Math.Min(LocMaNhuYGame.JackpotPoints, before.Points + shown.Play.Gone.Count), free.Points);
                if (first)
                {
                    Assert.NotNull(LocMaNhuYSymbols.HorseOf(shown.Play.Right));
                    first = false;
                }

                if (shown.Jackpot)
                {
                    // The eighth point pays the pool alone and ends the game (TD[15]).
                    Assert.Equal((0L, new JackpotPop(JackpotTier.Grand, 0), (PlayCommand?)null, 0), (step.Won, step.Pop, step.Next, free.Left));
                    popped++;
                }
                else
                {
                    Assert.Null(step.Pop);
                    Assert.Equal(before.Left - 1 + shown.FreeSpinsWon, free.Left);
                }
            }
        }

        Assert.True(popped > 0, "No free game of 2,000 reached its eighth point.");
    }

    [Fact]
    public void The_orders_are_the_free_game_with_or_without_the_grand_and_nothing()
    {
        var game = new LocMaNhuYGame();
        Assert.True(game.Fits(new Cc30SlotOrder(LocMaNhuYOrders.FreeGame, null), Bet));
        Assert.True(game.Fits(new Cc30SlotOrder(LocMaNhuYOrders.FreeGame, JackpotTier.Grand), Bet));
        Assert.True(game.Fits(new Cc30SlotOrder(LocMaNhuYOrders.Nothing, null), Bet));
        Assert.False(game.Fits(new Cc30SlotOrder(LocMaNhuYOrders.FreeGame, JackpotTier.Major), Bet));
        Assert.False(game.Fits(new Cc30SlotOrder(LocMaNhuYOrders.Nothing, JackpotTier.Grand), Bet));
        Assert.False(game.Fits(new Cc30SlotOrder(3, null), Bet));
        Assert.False(game.Fits(new Cc30SlotOrder(LocMaNhuYOrders.FreeGame, null), new CoinBet(7, 1, 5_000, 20)));

        // "Mã Đáo Thành Công": every free spin brings a Bronze Horse and a Drum, and the eighth leaving Horse pops the GRAND.
        var random = new Xoshiro(5);
        for (var at = 0; at < 50; at++)
        {
            var step = game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(LocMaNhuYOrders.FreeGame, JackpotTier.Grand), 0), random);
            Assert.Equal((2, OutcomeSource.Forced), (LocMaNhuYGame.ReadShown(step.Shown).Play.Scatters, step.Source));
            var pops = 0;
            var spins = 0;
            while (step.Next is { } next)
            {
                step = game.Advance(step.State, next, 0, random)!;
                var play = LocMaNhuYGame.ReadShown(step.Shown).Play;
                Assert.Equal(LocMaNhuYBonus.Drum, play.Left);
                Assert.Equal(LocMaNhuYBonus.BronzeHorse, play.Right);
                Assert.DoesNotContain(JadeHorse, play.Matrix);
                pops += step.Pop is null ? 0 : 1;
                spins++;
            }

            Assert.Equal((1, 11), (pops, spins));
        }

        // "Không trúng gì" and the auto-lose: two empty bonus cells; the Horses still walk.
        var walking = Board(Columns(Plain, [BronzeHorse, BronzeHorse, BronzeHorse], Plain, Plain, Plain), LocMaNhuYBonus.Empty);
        foreach (var levers in new[] { new Cc30SlotLevers(new Cc30SlotOrder(LocMaNhuYOrders.Nothing, null), 0), new Cc30SlotLevers(null, PayRates.Scale) })
        {
            for (var at = 0; at < 200; at++)
            {
                var step = game.Spin(Bet, Carries(walking), levers, random);
                var play = LocMaNhuYGame.ReadShown(step.Shown).Play;
                Assert.Equal((LocMaNhuYBonus.Empty, LocMaNhuYBonus.Empty), (play.Left, play.Right));
                Assert.Equal([BronzeHorse, null, null, null, null], LocMaNhuYSymbols.HorsesOf(play.Matrix));
                Assert.Equal(levers.Order is null ? OutcomeSource.AutoLose : OutcomeSource.Forced, step.Source);
                Assert.Null(step.Next);
            }
        }
    }

    [Fact]
    public void The_least_paying_grid_is_kept_when_none_pays_nothing()
    {
        // Reels 1 to 3 Horses: every line pays at least three of a kind; "Không trúng gì" keeps the grid that pays least of its draws.
        var game = new LocMaNhuYGame();
        var random = new Xoshiro(6);
        var full = Board(Columns([BronzeHorse, BronzeHorse, BronzeHorse], [BronzeHorse, BronzeHorse, BronzeHorse], [BronzeHorse, BronzeHorse, BronzeHorse], Plain, Plain), LocMaNhuYBonus.Firework);
        var nothing = new Cc30SlotLevers(new Cc30SlotOrder(LocMaNhuYOrders.Nothing, null), 0);
        var least = Enumerable.Range(0, 100).Select(_ => LocMaNhuYGame.ReadShown(game.Spin(Bet, Carries(full), nothing, random).Shown).Play.LineCoins).Average();
        var drawn = Enumerable.Range(0, 100).Select(_ => LocMaNhuYGame.ReadShown(game.Spin(Bet, Carries(full), Cc30SlotLevers.None, random).Shown).Play.LineCoins).Average();
        Assert.True(least > 0 && least < drawn / 2, $"Ordered {least}, drawn {drawn}.");
    }

    [Fact]
    public void Advance_takes_the_free_spin_of_a_free_game_and_nothing_else()
    {
        var game = new LocMaNhuYGame();
        var random = new Xoshiro(7);
        var step = game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(LocMaNhuYOrders.FreeGame, null), 0), random);
        Assert.Null(game.Advance(step.State, PlayCommand.Respin, 0, random));
        Assert.Null(game.Advance(step.State, PlayCommand.FreeSpin, 1, random));
        Assert.Null(game.Advance(step.State, PlayCommand.MiniGame, 0, random));
        Assert.NotNull(game.Advance(step.State, PlayCommand.FreeSpin, 0, random));
        var blank = game.Spin(Bet, Cc30SlotCarries.None, new Cc30SlotLevers(new Cc30SlotOrder(LocMaNhuYOrders.Nothing, null), 0), random);
        Assert.Null(game.Advance(blank.State, PlayCommand.FreeSpin, 0, random));
        Assert.Equal(Cc30SlotCarries.None.BetLevels, game.TrialCarries.BetLevels);
    }

    private static readonly LocMaNhuYSymbol[] Plain = [Ace, King, Queen];

    private static int[] Pays(LocMaNhuYSymbol symbol) => [LocMaNhuYSymbols.PayOf(symbol, 3), LocMaNhuYSymbols.PayOf(symbol, 4), LocMaNhuYSymbols.PayOf(symbol, 5)];

    private static LocMaNhuYSymbol[] Columns(params LocMaNhuYSymbol[][] reels) => [.. reels.SelectMany(reel => reel)];

    private static LocMaNhuYBoard Board(LocMaNhuYSymbol[] grid, LocMaNhuYBonus left) => new(grid, left, LocMaNhuYBonus.Empty);

    private static LocMaNhuYPlay Settle(LocMaNhuYBoard board, IReadOnlyList<LocMaNhuYSymbol> grid) =>
        LocMaNhuYGame.Settle(board, grid, null, LocMaNhuYBonus.Empty, LocMaNhuYBonus.Empty, null);

    private static Cc30SlotCarries Carries(LocMaNhuYBoard board) => Carries(LocMaNhuYGame.Write(board));

    private static Cc30SlotCarries Carries(string carry) => new(new Dictionary<int, string> { [Bet.BetLevel] = carry });

    // The Horses a board's next spin stands, by the board's left cell (the rules' walk, read again here).
    private static (LocMaNhuYSymbol?[] Stays, int Gone) Walk(LocMaNhuYBoard board)
    {
        var step = board.Left switch { LocMaNhuYBonus.Firework => 0, LocMaNhuYBonus.Drum => 2, _ => 1 };
        var stays = new LocMaNhuYSymbol?[LocMaNhuYSymbols.Columns];
        var gone = 0;
        foreach (var (horse, column) in LocMaNhuYSymbols.HorsesOf(board.Matrix).Select((horse, column) => (horse, column)))
        {
            if (horse is { } kind)
            {
                if (column < step)
                {
                    gone++;
                }
                else
                {
                    stays[column - step] = kind;
                }
            }
        }

        return (stays, gone);
    }

    private sealed class BoardComparer : IEqualityComparer<LocMaNhuYBoard>
    {
        public bool Equals(LocMaNhuYBoard? x, LocMaNhuYBoard? y) =>
            x is not null && y is not null && x.Matrix.SequenceEqual(y.Matrix) && x.Left == y.Left && x.Right == y.Right;

        public int GetHashCode(LocMaNhuYBoard obj) => obj.Matrix.Count;
    }
}
