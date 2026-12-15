using Games.Slots.ThanTai.Classic;
using static Games.Slots.ThanTai.Classic.ThanTaiClassicMachine;
using static Games.Slots.ThanTai.ThanTaiGrid;

namespace Games.Slots.Tests;

/// <summary>Thần Tài's rules as its client prints them (docs/HOP-DONG-SLOT-LON.md §10) and as approved (docs/THIET-KE-SLOT-LON.md Q3–Q9).</summary>
public sealed class ThanTaiMachineTests
{
    private const long Stake = 100;

    private static readonly ThanTaiClassicMachine Machine = new();

    private static readonly int[] MiddleLine = [0];

    private static readonly int[] EveryLine = [.. Enumerable.Range(0, 25)];

    /// <summary>The 25 lines of thantai_bangthuong_3.png as the contract writes them (§10.3), row 0 at the bottom.</summary>
    private static readonly int[][] PrintedLines =
    [
        [1, 1, 1, 1, 1], [2, 2, 2, 2, 2], [0, 0, 0, 0, 0], [2, 1, 0, 1, 2], [0, 1, 2, 1, 0],
        [1, 2, 2, 2, 1], [1, 0, 0, 0, 1], [2, 2, 1, 0, 0], [0, 0, 1, 2, 2], [1, 2, 1, 0, 1],
        [1, 0, 1, 2, 1], [2, 1, 1, 1, 2], [0, 1, 1, 1, 0], [2, 1, 2, 1, 2], [0, 1, 0, 1, 0],
        [1, 1, 2, 1, 1], [1, 1, 0, 1, 1], [2, 2, 0, 2, 2], [0, 0, 2, 0, 0], [2, 0, 0, 0, 2],
        [0, 2, 2, 2, 0], [1, 2, 0, 2, 1], [1, 0, 2, 0, 1], [2, 0, 2, 0, 2], [0, 2, 0, 2, 0],
    ];

    [Theory]
    [InlineData(Toad, 20, 75, 500)]
    [InlineData(Coins, 16, 60, 375)]
    [InlineData(Firecracker, 12, 45, 275)]
    [InlineData(Ace, 10, 30, 150)]
    [InlineData(King, 5, 25, 50)]
    [InlineData(Queen, 3, 10, 25)]
    [InlineData(Jack, 2, 5, 10)]
    public void Each_symbol_pays_as_printed(short symbol, int three, int four, int five)
    {
        var other = symbol == Jack ? Queen : Jack;
        Assert.Equal(0, Middle(symbol, symbol, other, other, other).Won);
        Assert.Equal(three * Stake, Middle(symbol, symbol, symbol, other, other).Won);
        Assert.Equal(four * Stake, Middle(symbol, symbol, symbol, symbol, other).Won);
        Assert.Equal(five * Stake, Middle(symbol, symbol, symbol, symbol, symbol).Won);
    }

    [Fact]
    public void The_jackpot_symbol_pays_from_two()
    {
        Assert.Equal(4 * Stake, Middle(Jackpot, Jackpot, Jack, Queen, King).Won);
        Assert.Equal(25 * Stake, Middle(Jackpot, Jackpot, Jackpot, Queen, King).Won);
        Assert.Equal(100 * Stake, Middle(Jackpot, Jackpot, Jackpot, Jackpot, King).Won);
    }

    [Fact]
    public void Wilds_pay_their_own_run_read_as_two_three_four_five()
    {
        Assert.Equal(0, Middle(Wild, Queen, King, Jack, Queen).Won);
        Assert.Equal(8 * Stake, Middle(Wild, Wild, Queen, King, Queen).Won);
        Assert.Equal(50 * Stake, Middle(Wild, Wild, Wild, Queen, King).Won);
        Assert.Equal(1000 * Stake, Middle(Wild, Wild, Wild, Wild, King).Won);
        Assert.Equal(5000 * Stake, Middle(Wild, Wild, Wild, Wild, Wild).Won);
    }

    [Fact]
    public void The_wild_stands_for_the_symbols_and_not_for_the_jackpot()
    {
        Assert.Equal(500 * Stake, Middle(Toad, Wild, Toad, Wild, Toad).Won);
        Assert.Equal(150 * Stake, Middle(Wild, Ace, Ace, Ace, Ace).Won);

        // The Jackpot needs its own: a Wild in its run ends it, and a Wild first leaves only the Wild's run of one.
        var broken = Middle(Jackpot, Wild, Jackpot, Jackpot, Jackpot);
        Assert.Equal(0, broken.Won);
        Assert.False(broken.Jackpot);
        var led = Middle(Wild, Jackpot, Jackpot, Jackpot, Jackpot);
        Assert.Equal(0, led.Won);
        Assert.False(led.Jackpot);
    }

    [Fact]
    public void The_wild_stands_neither_for_the_scatter_nor_for_the_bonus_symbol()
    {
        var scatters = Middle(Scatter, Wild, Scatter, Queen, King);
        Assert.Equal(0, scatters.Won);
        Assert.Equal(0, Middle(LuckyCat, Wild, LuckyCat, Queen, King).Won);
    }

    [Fact]
    public void A_run_starts_on_the_first_reel_and_stops_at_the_first_other_symbol()
    {
        Assert.Equal(0, Middle(Jack, Ace, Ace, Ace, Ace).Won);
        Assert.Equal(0, Middle(Ace, Ace, Jack, Ace, Ace).Won);
        Assert.Equal(10 * Stake, Middle(Ace, Ace, Ace, Jack, Ace).Won);
    }

    [Fact]
    public void A_line_pays_its_best_reading_and_only_that()
    {
        // Three Wilds (50) and five Kings (50) are one pay; five Aces (150) beat three Wilds; four Wilds (1000) beat five Aces.
        Assert.Equal(50 * Stake, Middle(Wild, Wild, Wild, King, King).Won);
        Assert.Equal(150 * Stake, Middle(Wild, Wild, Wild, Ace, Ace).Won);
        Assert.Equal(1000 * Stake, Middle(Wild, Wild, Wild, Wild, Ace).Won);
        Assert.Single(Machine.Evaluate(Grid(Wild, Wild, Wild, Wild, Ace), Stake, MiddleLine).Lines);
    }

    [Fact]
    public void Five_jackpots_pop_once_a_spin_and_another_such_line_pays_as_four()
    {
        var all = Enumerable.Repeat(Jackpot, 15).ToArray();
        var outcome = Machine.Evaluate(all, Stake, [1, 0, 2]);
        Assert.True(outcome.Jackpot);
        Assert.Equal([0, 1, 2], outcome.Lines.Select(line => line.Line));
        Assert.Equal(new LineWin(0, 0, Jackpot: true), outcome.Lines[0]);
        Assert.Equal(new LineWin(1, 100 * Stake, Jackpot: false), outcome.Lines[1]);
        Assert.Equal(200 * Stake, outcome.Won);
        Assert.Single(outcome.Lines, line => line.Jackpot);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(2, 0)]
    [InlineData(3, 3)]
    [InlineData(4, 6)]
    [InlineData(5, 18)]
    [InlineData(7, 18)]
    public void Scatters_anywhere_award_free_spins(int scatters, int freeSpins)
    {
        Assert.Equal(freeSpins, Machine.Evaluate(Sprinkled(Scatter, scatters), Stake, EveryLine).FreeSpins);
        Assert.Equal(freeSpins, FreeSpinsFor(scatters));
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(3, 3)]
    [InlineData(4, 4)]
    [InlineData(6, 6)]
    public void Three_bonus_symbols_anywhere_open_the_treasure(int cats, int bonusSymbols)
    {
        var outcome = Machine.Evaluate(Sprinkled(LuckyCat, cats), Stake, MiddleLine);
        Assert.Equal(bonusSymbols, outcome.BonusSymbols);
        Assert.Equal(bonusSymbols > 0, outcome.OpensBonus);
    }

    [Fact]
    public void Free_spins_and_the_bonus_round_are_not_blank()
    {
        Assert.True(Machine.Evaluate(Sprinkled(Scatter, 2), Stake, MiddleLine).IsBlank);
        Assert.False(Machine.Evaluate(Sprinkled(Scatter, 3), Stake, MiddleLine).IsBlank);
        Assert.False(Machine.Evaluate(Sprinkled(LuckyCat, 3), Stake, MiddleLine).IsBlank);
    }

    [Fact]
    public void The_lines_are_the_printed_twenty_five()
    {
        Assert.Equal(25, Machine.Lines.Count);
        for (var lid = 0; lid < PrintedLines.Length; lid++)
        {
            Assert.Equal(PrintedLines[lid], Machine.Lines[lid]);
        }

        Assert.Equal(25, Machine.Lines.Select(line => string.Join(',', line)).Distinct().Count());
        Assert.All(Machine.Lines, line => Assert.All(line, row => Assert.InRange(row, 0, 2)));
    }

    [Fact]
    public void Each_line_reads_the_cells_its_rows_name()
    {
        // A run of five Aces laid along each line in turn: that line pays five Aces, and the grid's other cells are Jacks and Queens.
        for (var lid = 0; lid < 25; lid++)
        {
            var grid = Filler();
            for (var reel = 0; reel < 5; reel++)
            {
                grid[PrintedLines[lid][reel] * 5 + reel] = Ace;
            }

            Assert.Equal(150 * Stake, Machine.Evaluate(grid, Stake, [lid]).Won);
        }
    }

    [Fact]
    public void A_spin_costs_its_stake_on_each_line_named()
    {
        Assert.Equal(2_500, Machine.TotalBet(100, EveryLine));
        Assert.Equal(100, Machine.TotalBet(100, MiddleLine));
        Assert.Equal(130_000, Machine.TotalBet(10_000, [.. Enumerable.Range(0, 13)]));
        Assert.Null(Machine.TotalBet(500, MiddleLine));
        Assert.Null(Machine.TotalBet(100, [25]));
        Assert.Null(Machine.TotalBet(100, [3, 3]));
        Assert.Null(Machine.TotalBet(100, []));
    }

    [Fact]
    public void It_takes_its_own_grids_only()
    {
        Assert.True(Machine.Accepts([.. Enumerable.Range(0, 15).Select(cell => (short)(cell % 11))]));
        Assert.False(Machine.Accepts([.. Enumerable.Repeat(Ace, 14)]));
        var odd = Enumerable.Repeat(Ace, 15).ToArray();
        odd[7] = 11;
        Assert.False(Machine.Accepts(odd));
    }

    [Fact]
    public void A_forced_pop_lays_five_jackpots_on_one_of_the_lines_named()
    {
        var random = new SeededRandom(204);
        for (var i = 0; i < 200; i++)
        {
            var outcome = Machine.Evaluate(Machine.DrawJackpot(random, [7, 19]), Stake, [7, 19]);
            Assert.True(outcome.Jackpot);
            Assert.Contains(outcome.Lines, line => line.Jackpot && line.Line is 7 or 19);
        }
    }

    [Fact]
    public void Every_stake_pays_whole_amounts()
    {
        var random = new SeededRandom(2041);
        foreach (var stake in Machine.Stakes)
        {
            Assert.NotNull(Machine.TotalBet(stake, EveryLine));
            for (var i = 0; i < 20_000; i++)
            {
                // PayRates.Pay throws on an amount that is not whole.
                Machine.Evaluate(Machine.Draw(random), stake, EveryLine);
            }
        }
    }

    [Fact]
    public void The_auto_lose_draws_a_spin_that_opens_nothing()
    {
        var random = new SeededRandom(2042);
        for (var i = 0; i < 300; i++)
        {
            var losing = SpinChooser.Choose(Machine, random, Stake, EveryLine, new SpinLevers(null, 10_000));
            Assert.Equal(OutcomeSource.AutoLose, losing.Source);
            Assert.True(Machine.Evaluate(losing.Symbols, Stake, EveryLine).IsBlank);
        }
    }

    [Fact]
    public void The_history_lays_the_grid_as_spun_and_the_ranking_says_what_happened()
    {
        short[] grid = [.. Enumerable.Range(0, 15).Select(cell => (short)(cell % 11))];
        Assert.Equal(grid, Machine.HistorySymbols(grid));
        Assert.Equal("Nổ Hũ", Machine.Describe(grid, jackpot: true));
        Assert.Equal("Thắng", Machine.Describe(grid, jackpot: false));
        Assert.Same(LuckyCatTreasure, ((ISlotMachine)Machine).Bonus);
        Assert.Same(X2, ((ISlotMachine)Machine).Gamble);
    }

    private static SpinOutcome Middle(params short[] cells) => Machine.Evaluate(Grid(cells), Stake, MiddleLine);

    /// <summary>The cells on the middle row (line 1, lid 0), Jacks and Queens around them.</summary>
    private static short[] Grid(params short[] cells)
    {
        var grid = Filler();
        for (var reel = 0; reel < 5; reel++)
        {
            grid[5 + reel] = cells[reel];
        }

        return grid;
    }

    /// <summary>Reel 1 all Queens, reel 2 all Kings, the rest Jacks: every line reads Q K J J J, which pays nothing, and nothing is scattered.</summary>
    private static short[] Filler()
    {
        var grid = new short[15];
        for (var row = 0; row < 3; row++)
        {
            for (var reel = 0; reel < 5; reel++)
            {
                grid[row * 5 + reel] = reel switch
                {
                    0 => Queen,
                    1 => King,
                    _ => Jack,
                };
            }
        }

        return grid;
    }

    /// <summary>This many of a symbol over the grid, one reel after another, off the middle line's first cells.</summary>
    private static short[] Sprinkled(short symbol, int count)
    {
        var grid = Filler();
        int[] cells = [14, 3, 12, 1, 10, 8, 6, 13, 0, 11];
        for (var i = 0; i < count; i++)
        {
            grid[cells[i]] = symbol;
        }

        return grid;
    }
}
