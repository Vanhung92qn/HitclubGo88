using Games.Slots.Avenger;
using static Games.Slots.Avenger.AvengerMachine;

namespace Games.Slots.Tests;

/// <summary>
/// Avenger's rules as approved (docs/THIET-KE-SLOT-LON.md §17, AV1–AV9): the pay table of avenger_bangthuong_2.png read on a line from its first reel,
/// Spider-Man from two; line 1 the top row; the two Wilds each covering its reel whole and read alike, standing for everything but the free spins
/// symbol; Jackpot · Wild · Jackpot · Wild · Jackpot popping once a spin; free spin and bonus symbols anywhere; all 20 lines or no bet.
/// </summary>
public sealed class AvengerMachineTests
{
    private const long Stake = 100;
    private const int Top = 2;

    private static readonly AvengerMachine Machine = new();
    private static readonly int[] EveryLine = [.. Enumerable.Range(0, LineCount)];
    private static readonly int[] WildReels = [1, 3];

    /// <summary>
    /// A grid whose top row is <paramref name="top"/>; the two rows below hold three paying symbols other than <paramref name="not"/>, set so that no
    /// line through them runs on: reels 1 and 4 hold one, reels 2 and 5 another, reel 3 a third.
    /// </summary>
    private static short[] Grid(short[] top, short not)
    {
        var fillers = new[] { Groot, AntMan, Hammer, Shield }.Where(symbol => symbol != not).Take(3).ToArray();
        short[] row = [fillers[0], fillers[1], fillers[2], fillers[0], fillers[1]];
        return [.. row, .. row, .. top];
    }

    /// <summary>The reel turned whole into its Wild, as the cover leaves it.</summary>
    private static short[] Covered(short[] grid, int reel)
    {
        var wild = reel == 1 ? WildMarvel : WildIronMan;
        for (var row = 0; row < LineGrid.Rows; row++)
        {
            grid[row * 5 + reel] = wild;
        }

        return grid;
    }

    [Theory]
    [InlineData(SpiderMan, 2, 2)]
    [InlineData(SpiderMan, 3, 40)]
    [InlineData(SpiderMan, 4, 200)]
    [InlineData(SpiderMan, 5, 1000)]
    [InlineData(BlackWidow, 2, 0)]
    [InlineData(BlackWidow, 3, 30)]
    [InlineData(BlackWidow, 4, 100)]
    [InlineData(BlackWidow, 5, 400)]
    [InlineData(Rocket, 5, 400)]
    [InlineData(Groot, 3, 20)]
    [InlineData(Groot, 4, 100)]
    [InlineData(Groot, 5, 250)]
    [InlineData(AntMan, 5, 250)]
    [InlineData(Hammer, 3, 10)]
    [InlineData(Hammer, 4, 35)]
    [InlineData(Hammer, 5, 200)]
    [InlineData(Shield, 3, 5)]
    [InlineData(Shield, 4, 30)]
    [InlineData(Shield, 5, 150)]
    [InlineData(Eye, 5, 150)]
    [InlineData(Crystal, 3, 5)]
    [InlineData(Crystal, 4, 20)]
    [InlineData(Crystal, 5, 50)]
    [InlineData(Hulk, 3, 5)]
    [InlineData(Hulk, 4, 20)]
    [InlineData(Hulk, 5, 50)]
    public void Each_symbol_pays_its_table_on_line_one_the_top_row_from_the_first_reel(short symbol, int run, int multiple)
    {
        var other = symbol == Hulk ? Crystal : Hulk;
        short[] top = [.. Enumerable.Repeat(symbol, run), .. Enumerable.Repeat(other, 5 - run)];

        var outcome = Machine.Evaluate(Grid(top, symbol), Stake, EveryLine);

        // Line 13 (lid 12) shares the top row's first two cells: Spider-Man's two pay there too.
        List<LineWin> expected = multiple == 0 ? [] : [new LineWin(0, multiple * Stake, false)];
        if (symbol == SpiderMan)
        {
            expected.Add(new LineWin(12, 2 * Stake, false));
        }

        Assert.Equal(expected, outcome.Lines);
        Assert.Equal(expected.Sum(line => line.Amount), outcome.Won);
        Assert.False(outcome.Jackpot);
    }

    [Fact]
    public void A_wild_reel_stands_on_every_line_through_it_and_the_two_wilds_read_alike()
    {
        // Captain Marvel covers reel 2: Shield runs five on line 1 and three on lines 8 and 16 (lid 7, 15), which meet the top row on reels 1 and 3.
        var marvel = Covered(Grid([Shield, Hulk, Shield, Shield, Shield], Shield), 1);
        var outcome = Machine.Evaluate(marvel, Stake, EveryLine);
        Assert.Equal([new LineWin(0, 150 * Stake, false), new LineWin(7, 5 * Stake, false), new LineWin(15, 5 * Stake, false)], outcome.Lines);

        // Iron Man covers reel 4 and reads as Captain Marvel: Hulk runs five on line 1.
        var ironMan = Covered(Grid([Hulk, Hulk, Hulk, Crystal, Hulk], Hulk), 3);
        Assert.Equal([new LineWin(0, 50 * Stake, false)], Machine.Evaluate(ironMan, Stake, EveryLine).Lines);
    }

    [Fact]
    public void Free_spin_and_bonus_symbols_count_anywhere_and_never_as_a_wild()
    {
        Assert.Equal([0, 0, 0, 5, 10, 20, 20], Enumerable.Range(0, 7).Select(FreeSpinsFor));

        // Three free spin symbols on reels 1, 3, 5, the wild reels covered: three, not five.
        var grid = Covered(Covered(Grid([Free, Hulk, Free, Hulk, Free], Free), 1), 3);
        var three = Machine.Evaluate(grid, Stake, EveryLine);
        Assert.Equal(5, three.FreeSpins);

        grid[0] = Free;
        Assert.Equal(10, Machine.Evaluate(grid, Stake, EveryLine).FreeSpins);
        grid[2] = Free;
        grid[5] = Free;
        Assert.Equal(20, Machine.Evaluate(grid, Stake, EveryLine).FreeSpins);

        // Four bonus symbols anywhere open the round (AV6); three do not.
        var bonus = Grid([Gauntlet, Hulk, Gauntlet, Hulk, Gauntlet], Gauntlet);
        Assert.False(Machine.Evaluate(bonus, Stake, EveryLine).OpensBonus);
        bonus[0] = Gauntlet;
        Assert.Equal(4, Machine.Evaluate(bonus, Stake, EveryLine).BonusSymbols);
        bonus[6] = Gauntlet;
        Assert.Equal(5, Machine.Evaluate(bonus, Stake, EveryLine).BonusSymbols);
        Assert.Same(Stones, ((ISlotMachine)Machine).Bonus);
    }

    [Fact]
    public void The_jackpots_pattern_pops_once_however_many_lines_make_it_and_pays_nothing_else()
    {
        // Jackpots on the top row of reels 1, 3, 5 and both wild reels covered: lines 1, 8 and 16 (lid 0, 7, 15) make the pattern.
        var grid = Covered(Covered(Grid([Jackpot, Hulk, Jackpot, Hulk, Jackpot], Jackpot), 1), 3);
        var outcome = Machine.Evaluate(grid, Stake, EveryLine);
        Assert.True(outcome.Jackpot);
        Assert.Equal([new LineWin(0, 0, true)], outcome.Lines);
        Assert.Equal(0, outcome.Won);

        // Without its second wild reel, or with a fifth cell of another symbol, nothing.
        var oneWild = Covered(Grid([Jackpot, Hulk, Jackpot, Crystal, Jackpot], Jackpot), 1);
        Assert.False(Machine.Evaluate(oneWild, Stake, EveryLine).Jackpot);
        var short4 = Covered(Covered(Grid([Jackpot, Hulk, Jackpot, Hulk, Crystal], Jackpot), 1), 3);
        var four = Machine.Evaluate(short4, Stake, EveryLine);
        Assert.False(four.Jackpot);
        Assert.DoesNotContain(four.Lines, line => line.Line == 0);
    }

    [Fact]
    public void A_draw_covers_its_wild_reels_and_a_grid_with_half_a_wild_reel_is_not_one_it_shows()
    {
        var random = new SeededRandom(218);
        var covered = 0;
        for (var i = 0; i < 3_000; i++)
        {
            var symbols = Machine.Draw(random);
            Assert.True(Machine.Accepts(symbols));
            foreach (var reel in WildReels)
            {
                var wilds = Enumerable.Range(0, 3).Count(row => IsWild(symbols[row * 5 + reel]));
                Assert.True(wilds is 0 or 3);
                covered += wilds == 3 ? 1 : 0;
            }

            Assert.All(Enumerable.Range(0, 15).Where(cell => cell % 5 is 0 or 2 or 4), cell => Assert.False(IsWild(symbols[cell])));
            Assert.All(Enumerable.Range(0, 15).Where(cell => cell % 5 is 1 or 3), cell => Assert.NotEqual(Jackpot, symbols[cell]));
        }

        Assert.InRange(covered, 300, 900);
        var half = Grid([Hulk, WildMarvel, Hulk, Crystal, Hulk], Hulk);
        Assert.False(Machine.Accepts(half));
        Assert.False(Machine.Accepts(Covered(Grid([Hulk, Hulk, Hulk, Crystal, Hulk], Hulk), 2)));
        Assert.False(Machine.Accepts(Grid([WildMarvel, Hulk, Hulk, Crystal, Hulk], Hulk)));
        Assert.True(Machine.Accepts(Covered(Grid([Hulk, Hulk, Hulk, Crystal, Hulk], Hulk), 1)));
    }

    [Fact]
    public void A_forced_pop_lands_on_a_line_played_and_is_a_grid_it_shows()
    {
        var random = new SeededRandom(2180);
        for (var i = 0; i < 300; i++)
        {
            var popped = Machine.DrawJackpot(random, EveryLine);
            Assert.True(Machine.Accepts(popped));
            Assert.True(Machine.Evaluate(popped, Stake, EveryLine).Jackpot);
        }
    }

    [Fact]
    public void A_bet_is_the_stake_on_all_twenty_lines_and_nothing_less()
    {
        Assert.Equal(2_000, Machine.TotalBet(100, EveryLine));
        Assert.Equal(200_000, Machine.TotalBet(10_000, [.. Enumerable.Reverse(EveryLine)]));
        Assert.Null(Machine.TotalBet(100, [.. Enumerable.Range(0, 19)]));
        Assert.Null(Machine.TotalBet(100, [.. Enumerable.Range(0, 19), 0]));
        Assert.Null(Machine.TotalBet(100, [.. Enumerable.Range(1, 20)]));
        Assert.Null(Machine.TotalBet(500, EveryLine));
        Assert.Equal(218, Machine.GameId);

        // Rules alone: no host serves the version (docs/KE-HOACH-DON-SUNWIN.md §10).
        Assert.Null(SlotMachines.Of(218));
        Assert.Null(((ISlotMachine)Machine).Gamble);
        Assert.True(((ISlotMachine)Machine).HasFreeSpins);
        Assert.True(((ISlotMachine)Machine).JackpotBots);
        Assert.Equal("Nổ Hũ", Machine.Describe([], jackpot: true));
    }

    [Fact]
    public void The_twenty_lines_are_the_pay_tables_pictures_line_one_the_top_row()
    {
        int[][] pictures =
        [
            [2, 2, 2, 2, 2], [1, 1, 1, 1, 1], [0, 0, 0, 0, 0], [2, 1, 0, 1, 2], [0, 1, 2, 1, 0],
            [1, 2, 1, 2, 1], [1, 0, 1, 0, 1], [2, 1, 2, 1, 2], [0, 1, 0, 1, 0], [1, 2, 2, 2, 1],
            [1, 0, 0, 0, 1], [0, 0, 1, 0, 0], [2, 2, 1, 2, 2], [0, 1, 1, 1, 0], [2, 1, 1, 1, 2],
            [2, 0, 2, 0, 2], [0, 2, 0, 2, 0], [1, 1, 2, 1, 1], [1, 1, 0, 1, 1], [0, 0, 2, 0, 0],
        ];
        Assert.Equal(pictures.Length, Machine.Lines.Count);
        for (var line = 0; line < pictures.Length; line++)
        {
            Assert.Equal(pictures[line], Machine.Lines[line]);
        }

        Assert.Equal(Top, Machine.Lines[0][0]);
        Assert.Equal(20, Machine.Lines.Select(line => string.Join(',', line)).Distinct().Count());
    }
}
