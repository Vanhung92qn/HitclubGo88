using Games.Slots.ThuyCung;
using static Games.Slots.ThuyCung.ThuyCungMachine;

namespace Games.Slots.Tests;

/// <summary>
/// Thủy Cung's rules as approved (docs/THIET-KE-SLOT-LON.md §16, TC1–TC6): the pay table of bangthuong_1..3.png read on a line
/// from its first reel, no Wild; bottles that pay and open one "Kho báu" by the longest run; clams that award 1, 5, 15 free spins
/// by the best line, never their sum; one pop a spin; the 20 lines of the line picker's pictures.
/// </summary>
public sealed class ThuyCungMachineTests
{
    private const long Stake = 100;

    private static readonly ThuyCungMachine Machine = new();
    private static readonly int[] EveryLine = [.. Enumerable.Range(0, 20)];

    /// <summary>
    /// A grid whose middle row is <paramref name="middle"/>; the other rows hold three symbols other than <paramref name="not"/>,
    /// set so that no line through them runs on: reels 1 and 4 hold one, reels 2 and 5 another, reel 3 a third.
    /// </summary>
    private static short[] Grid(short[] middle, short not)
    {
        var fillers = new[] { Mascot, Anglerfish, OrangeFish, Shell }.Where(symbol => symbol != not).Take(3).ToArray();
        short[] row = [fillers[0], fillers[1], fillers[2], fillers[0], fillers[1]];
        return [.. row, .. middle, .. row];
    }

    [Theory]
    [InlineData(Mascot, 3, 4)]
    [InlineData(Mascot, 4, 20)]
    [InlineData(Mascot, 5, 500)]
    [InlineData(Anglerfish, 3, 3)]
    [InlineData(Anglerfish, 4, 16)]
    [InlineData(Anglerfish, 5, 200)]
    [InlineData(OrangeFish, 3, 2)]
    [InlineData(OrangeFish, 4, 10)]
    [InlineData(OrangeFish, 5, 75)]
    [InlineData(Shell, 3, 0)]
    [InlineData(Shell, 4, 5)]
    [InlineData(Shell, 5, 30)]
    [InlineData(Jackpot, 3, 5)]
    [InlineData(Jackpot, 4, 30)]
    [InlineData(Bottle, 3, 1)]
    [InlineData(Bottle, 4, 5)]
    [InlineData(Bottle, 5, 8000)]
    public void Each_symbol_pays_its_table_on_a_line_from_the_first_reel(short symbol, int run, int multiple)
    {
        var other = symbol == Clam ? Mascot : Clam;
        short[] middle = [.. Enumerable.Repeat(symbol, run), .. Enumerable.Repeat(other, 5 - run)];

        var outcome = Machine.Evaluate(Grid(middle, symbol), Stake, EveryLine);

        Assert.Equal(multiple * Stake, outcome.Won);
        Assert.False(outcome.Jackpot);
        Assert.Equal(multiple == 0 ? [] : [new LineWin(0, multiple * Stake, false)], outcome.Lines);
    }

    [Fact]
    public void A_run_must_start_on_the_first_reel_and_there_is_no_wild()
    {
        // Four Mascots from reel 2: nothing. No symbol stands for another: a Bottle among Mascots breaks their run.
        var late = Machine.Evaluate(Grid([Clam, Mascot, Mascot, Mascot, Mascot], Mascot), Stake, EveryLine);
        var broken = Machine.Evaluate(Grid([Mascot, Mascot, Bottle, Mascot, Mascot], Mascot), Stake, EveryLine);

        Assert.Equal(0, late.Won);
        Assert.Equal(0, broken.Won);
        Assert.Throws<ArgumentException>(() => new LinePays(null, Jackpot, new Dictionary<short, int[]> { [Jackpot] = [0] }, [Shell]));
    }

    [Fact]
    public void Clams_award_free_spins_by_the_best_line_never_their_sum_and_pay_no_money()
    {
        Assert.Equal([0, 0, 0, 1, 5, 15], Enumerable.Range(0, 6).Select(FreeSpinsFor));
        var three = Machine.Evaluate(Grid([Clam, Clam, Clam, Mascot, Mascot], Clam), Stake, EveryLine);
        Assert.Equal((1, 0L), (three.FreeSpins, three.Won));
        Assert.Empty(three.Lines);

        // Five clams on the middle row and four on the top one: 15, the best line - not 15 + 5, nor 15 for each line they make.
        var middle = new short[] { Clam, Clam, Clam, Clam, Clam };
        var grid = Grid(middle, Clam);
        grid[10] = Clam;
        grid[11] = Clam;
        grid[12] = Clam;
        grid[13] = Clam;
        Assert.Equal(15, Machine.Evaluate(grid, Stake, EveryLine).FreeSpins);

        // Only the lines played count.
        Assert.Equal(0, Machine.Evaluate(Grid(middle, Clam), Stake, [1, 2]).FreeSpins);
    }

    [Fact]
    public void Bottles_pay_and_open_one_treasure_by_the_longest_run()
    {
        var three = Machine.Evaluate(Grid([Bottle, Bottle, Bottle, Mascot, Mascot], Bottle), Stake, EveryLine);
        Assert.Equal((3, true, 100L), (three.BonusSymbols, three.OpensBonus, three.Won));

        // Four on the middle row and three on the top one: one round, of four.
        var grid = Grid([Bottle, Bottle, Bottle, Bottle, Mascot], Bottle);
        grid[10] = Bottle;
        grid[11] = Bottle;
        grid[12] = Bottle;
        var both = Machine.Evaluate(grid, Stake, EveryLine);
        Assert.Equal(4, both.BonusSymbols);
        Assert.True(both.Won >= (5 + 1) * Stake);

        var two = Machine.Evaluate(Grid([Bottle, Bottle, Mascot, Mascot, Mascot], Bottle), Stake, EveryLine);
        Assert.False(two.OpensBonus);
        Assert.Same(Treasure, ((ISlotMachine)Machine).Bonus);
    }

    [Fact]
    public void Five_jackpots_pop_once_and_a_second_full_line_pays_as_four()
    {
        var one = Machine.Evaluate(Grid([Jackpot, Jackpot, Jackpot, Jackpot, Jackpot], Jackpot), Stake, EveryLine);
        Assert.True(one.Jackpot);
        Assert.Equal([new LineWin(0, 0, true)], one.Lines);
        Assert.Equal(0, one.Won);

        var grid = Grid([Jackpot, Jackpot, Jackpot, Jackpot, Jackpot], Jackpot);
        for (var cell = 10; cell < 15; cell++)
        {
            grid[cell] = Jackpot;
        }

        var two = Machine.Evaluate(grid, Stake, EveryLine);
        Assert.True(two.Jackpot);
        Assert.Contains(new LineWin(0, 0, true), two.Lines);
        Assert.Contains(new LineWin(1, 30 * Stake, false), two.Lines);
        Assert.Single(two.Lines, line => line.Jackpot);
    }

    [Fact]
    public void The_twenty_lines_are_the_line_pickers_pictures()
    {
        int[][] pictures =
        [
            [1, 1, 1, 1, 1], [2, 2, 2, 2, 2], [0, 0, 0, 0, 0], [1, 1, 2, 1, 1], [1, 1, 0, 1, 1],
            [2, 2, 1, 2, 2], [0, 0, 1, 0, 0], [2, 0, 2, 0, 2], [0, 2, 0, 2, 0], [1, 2, 0, 2, 1],
            [0, 1, 2, 1, 0], [2, 1, 0, 1, 2], [1, 0, 1, 2, 1], [1, 2, 1, 0, 1], [0, 1, 1, 1, 0],
            [2, 1, 1, 1, 2], [1, 0, 0, 0, 1], [1, 2, 2, 2, 1], [0, 0, 1, 2, 2], [2, 2, 1, 0, 0],
        ];
        Assert.Equal(pictures.Length, Machine.Lines.Count);
        for (var line = 0; line < pictures.Length; line++)
        {
            Assert.Equal(pictures[line], Machine.Lines[line]);
        }

        Assert.Equal(20, Machine.Lines.Select(line => string.Join(',', line)).Distinct().Count());
    }

    [Fact]
    public void A_bet_is_a_stake_on_each_line_named_the_draws_are_its_own_and_a_forced_pop_lands_on_a_line_played()
    {
        Assert.Equal(2_000, Machine.TotalBet(100, EveryLine));
        Assert.Equal(30_000, Machine.TotalBet(10_000, [0, 5, 19]));
        Assert.Null(Machine.TotalBet(500, EveryLine));
        Assert.Null(Machine.TotalBet(100, [20]));
        Assert.Null(Machine.TotalBet(100, [3, 3]));
        Assert.Null(Machine.TotalBet(100, []));

        var random = new SeededRandom(205);
        for (var i = 0; i < 200; i++)
        {
            Assert.True(Machine.Accepts(Machine.Draw(random)));
            var popped = Machine.DrawJackpot(random, [7, 12]);
            Assert.True(Machine.Evaluate(popped, Stake, [7, 12]).Jackpot);
        }

        Assert.False(Machine.Accepts([.. Enumerable.Repeat((short)7, 15)]));
        Assert.False(Machine.Accepts([.. Enumerable.Repeat(Shell, 14)]));
        Assert.Equal(205, SlotMachines.Of(205)!.GameId);

        // The ranking's "Loại" (TC9), through the family's interface: a pop first, then a treasure round, else a win. A version
        // that names no round keeps its own words.
        ISlotMachine thuyCung = Machine;
        Assert.Equal("Nổ Hũ", thuyCung.Describe([], jackpot: true, bonus: true));
        Assert.Equal("Kho Báu", thuyCung.Describe([], jackpot: false, bonus: true));
        Assert.Equal("Thắng", thuyCung.Describe([], jackpot: false, bonus: false));
        ISlotMachine thanTai = new ThanTai.Classic.ThanTaiClassicMachine();
        Assert.Equal("Thắng", thanTai.Describe([], jackpot: false, bonus: true));
        Assert.Null(((ISlotMachine)Machine).Gamble);
        Assert.True(((ISlotMachine)Machine).HasFreeSpins);
        Assert.True(((ISlotMachine)Machine).JackpotBots);
    }
}
