using Games.Slots.TayDuKy;
using static Games.Slots.TayDuKy.TayDuKyMachine;

namespace Games.Slots.Tests;

/// <summary>
/// Tây Du Ký's rules against its own help pages (the clients' _atlas/huongdan atlas, trang1 to trang5; the wire contract's
/// docs/cong/go88/HOP-DONG-SLOT-LON.md §4): the pay table of trang1 read on a line from its first reel, the circlet from two and the Free
/// symbol paying a line of its own; line 1 the MIDDLE row; the Monkey King covering reel 2 and the Tang Monk reel 4, read alike and standing
/// for everything, the Free symbol included; Jackpot · Wild · Jackpot · Wild · Jackpot popping once a spin; free spins 5, 6, 7 from 3, 4, 5
/// Free symbols anywhere and the round of gifts from 4 bonus symbols; all 20 lines or no bet. Where it differs from Avenger, which it is drawn
/// over, the tests say so.
/// </summary>
public sealed class TayDuKyMachineTests
{
    private const long Stake = 100;
    private const int Middle = 1;

    private static readonly TayDuKyMachine Machine = new(SlotMachines.TayDuKyGid);
    private static readonly int[] EveryLine = [.. Enumerable.Range(0, LineCount)];
    private static readonly int[] WildReels = [1, 3];

    /// <summary>
    /// A grid whose middle row is <paramref name="middle"/> - line 1's row; the rows above and below hold three paying symbols other than
    /// <paramref name="not"/>, laid by reel, so that no line through them runs on: reels 1 and 4 hold one, reels 2 and 5 another, reel 3 a third.
    /// </summary>
    private static short[] Grid(short[] middle, short not)
    {
        var fillers = new[] { Peach, Lotus, Ace, King }.Where(symbol => symbol != not).Take(3).ToArray();
        short[] row = [fillers[0], fillers[1], fillers[2], fillers[0], fillers[1]];
        return [.. row, .. middle, .. row];
    }

    /// <summary>The reel turned whole into its Wild, as the cover leaves it.</summary>
    private static short[] Covered(short[] grid, int reel)
    {
        var wild = reel == 1 ? WildMonkeyKing : WildTangMonk;
        for (var row = 0; row < LineGrid.Rows; row++)
        {
            grid[(row * 5) + reel] = wild;
        }

        return grid;
    }

    [Theory]
    [InlineData(Circlet, 2, 2)]
    [InlineData(Circlet, 3, 40)]
    [InlineData(Circlet, 4, 200)]
    [InlineData(Circlet, 5, 1000)]
    [InlineData(Pigsy, 2, 0)]
    [InlineData(Pigsy, 3, 30)]
    [InlineData(Pigsy, 4, 100)]
    [InlineData(Pigsy, 5, 400)]
    [InlineData(Sandy, 3, 30)]
    [InlineData(Sandy, 5, 400)]
    [InlineData(Peach, 3, 20)]
    [InlineData(Peach, 4, 100)]
    [InlineData(Peach, 5, 250)]
    [InlineData(Lotus, 5, 250)]
    [InlineData(Ace, 3, 10)]
    [InlineData(Ace, 4, 35)]
    [InlineData(Ace, 5, 200)]
    [InlineData(King, 3, 5)]
    [InlineData(King, 4, 30)]
    [InlineData(King, 5, 150)]
    [InlineData(Queen, 5, 150)]
    [InlineData(Jack, 3, 5)]
    [InlineData(Jack, 4, 20)]
    [InlineData(Jack, 5, 50)]
    [InlineData(Ten, 5, 50)]

    // Avenger's table has no Free row: Tây Du Ký's trang1 does, and pays it as a line of its own.
    [InlineData(Free, 3, 40)]
    [InlineData(Free, 4, 100)]
    [InlineData(Free, 5, 200)]
    public void Each_symbol_pays_its_table_on_line_one_the_middle_row_from_the_first_reel(short symbol, int run, int multiple)
    {
        var other = symbol == Ten ? Jack : Ten;
        short[] middle = [.. Enumerable.Repeat(symbol, run), .. Enumerable.Repeat(other, 5 - run)];

        var outcome = Machine.Evaluate(Grid(middle, symbol), Stake, EveryLine);

        // Lines 18 and 19 (lid 17, 18) share the middle row's first two cells: the circlet's two pay there too.
        List<LineWin> expected = multiple == 0 ? [] : [new LineWin(0, multiple * Stake, false)];
        if (symbol == Circlet)
        {
            expected.Add(new LineWin(17, 2 * Stake, false));
            expected.Add(new LineWin(18, 2 * Stake, false));
        }

        Assert.Equal(expected, outcome.Lines);
        Assert.Equal(expected.Sum(line => line.Amount), outcome.Won);
        Assert.False(outcome.Jackpot);
    }

    [Fact]
    public void A_wild_reel_stands_on_every_line_through_it_and_the_two_wilds_read_alike()
    {
        // The Monkey King covers reel 2: the King runs five on line 1 and three on lines 6 and 7 (lid 5, 6), which leave the middle row at reel 4.
        var monkey = Covered(Grid([King, Ten, King, King, King], King), 1);
        var outcome = Machine.Evaluate(monkey, Stake, EveryLine);
        Assert.Equal(
            [new LineWin(0, 150 * Stake, false), new LineWin(5, 5 * Stake, false), new LineWin(6, 5 * Stake, false)],
            outcome.Lines);

        // The Tang Monk covers reel 4 and reads as the Monkey King: the Queen runs five on line 1.
        var monk = Covered(Grid([Queen, Queen, Queen, Ten, Queen], Queen), 3);
        Assert.Equal([new LineWin(0, 150 * Stake, false)], Machine.Evaluate(monk, Stake, EveryLine).Lines);

        // Both covered: the Ace runs five on lines 1, 6 and 7, which hold the middle row on reels 1, 3 and 5.
        var both = Covered(Covered(Grid([Ace, Ten, Ace, Ten, Ace], Ace), 1), 3);
        Assert.Equal(
            [new LineWin(0, 200 * Stake, false), new LineWin(5, 200 * Stake, false), new LineWin(6, 200 * Stake, false)],
            Machine.Evaluate(both, Stake, EveryLine).Lines);
    }

    [Fact]
    public void A_wild_stands_for_the_free_symbol_on_a_line_but_only_free_symbols_award_free_spins()
    {
        // trang2 names no exception to what a Wild stands for, and trang4 says free spins are counted "không tính WILD và JACKPOT":
        // the Wild fills a line of Free symbols, and the three real ones award their 5 free spins, not five symbols' 7.
        var grid = Covered(Covered(Grid([Free, Ten, Free, Ten, Free], Free), 1), 3);
        var outcome = Machine.Evaluate(grid, Stake, EveryLine);
        Assert.Equal(
            [new LineWin(0, 200 * Stake, false), new LineWin(5, 200 * Stake, false), new LineWin(6, 200 * Stake, false)],
            outcome.Lines);
        Assert.Equal(5, outcome.FreeSpins);
    }

    [Fact]
    public void Free_spin_and_bonus_symbols_count_anywhere_and_the_round_of_gifts_opens_on_four()
    {
        // trang4: 3, 4, 5 Free symbols award 5, 6, 7 free spins. Avenger's are 5, 10, 20.
        Assert.Equal([0, 0, 0, 5, 6, 7, 7], Enumerable.Range(0, 7).Select(FreeSpinsFor));

        // Three Free symbols on reels 1, 3, 5, the Wild reels covered: three, not five.
        var grid = Covered(Covered(Grid([Free, Ten, Free, Ten, Free], Free), 1), 3);
        Assert.Equal(5, Machine.Evaluate(grid, Stake, EveryLine).FreeSpins);
        grid[0] = Free;
        Assert.Equal(6, Machine.Evaluate(grid, Stake, EveryLine).FreeSpins);
        grid[2] = Free;
        Assert.Equal(7, Machine.Evaluate(grid, Stake, EveryLine).FreeSpins);
        grid[10] = Free;
        Assert.Equal(7, Machine.Evaluate(grid, Stake, EveryLine).FreeSpins);

        // trang3: "nhiều hơn 3 con" - four bonus symbols anywhere open the round; three do not.
        var bonus = Grid([BonusSymbol, Ten, BonusSymbol, Ten, BonusSymbol], BonusSymbol);
        Assert.False(Machine.Evaluate(bonus, Stake, EveryLine).OpensBonus);
        bonus[0] = BonusSymbol;
        Assert.Equal(4, Machine.Evaluate(bonus, Stake, EveryLine).BonusSymbols);
        bonus[6] = BonusSymbol;
        Assert.Equal(5, Machine.Evaluate(bonus, Stake, EveryLine).BonusSymbols);
        Assert.Same(Gifts, ((ISlotMachine)Machine).Bonus);
    }

    [Fact]
    public void The_round_of_gifts_holds_three_and_never_doubles()
    {
        Assert.Null(Gifts.DoubleFrom);
        Assert.Equal(4, Gifts.LeastSymbols);
        Assert.Equal(0, Gifts.RateFor(3));
        Assert.Equal([1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1], Enumerable.Range(4, 12).Select(Gifts.RateFor));

        var random = new SeededRandom(606);
        for (var i = 0; i < 2_000; i++)
        {
            var round = Gifts.Draw(random, 4 + (i % 12));
            Assert.Equal(1, round.Multiplier);

            // The client opens three gifts and then closes the round (AVGMinigameController.ts:84-89): every round holds exactly three.
            Assert.Equal(3, round.Items.Count);
            Assert.All(round.Items, item => Assert.Contains(item, (short[])[2, 4, 8, 16, 32]));

            // trang3: "tổng giải thưởng có thể lên gấp 5 lần tổng tiền cược" - never more than the 20 lines' bet five times over.
            var pays = Gifts.Pays(round, Stake, LineCount);
            Assert.Equal(round.Items.Sum(item => item * Stake), pays);
            Assert.InRange(pays, 6 * Stake, 5 * LineCount * Stake);
        }
    }

    [Fact]
    public void The_jackpots_pattern_pops_once_however_many_lines_make_it_and_pays_nothing_else()
    {
        // Jackpots on the middle row of reels 1, 3, 5 and both Wild reels covered: lines 1, 6 and 7 (lid 0, 5, 6) make the pattern.
        var grid = Covered(Covered(Grid([Jackpot, Ten, Jackpot, Ten, Jackpot], Jackpot), 1), 3);
        var outcome = Machine.Evaluate(grid, Stake, EveryLine);
        Assert.True(outcome.Jackpot);
        Assert.Equal([new LineWin(0, 0, true)], outcome.Lines);
        Assert.Equal(0, outcome.Won);

        // Without its second Wild reel, or with a fifth cell of another symbol, nothing.
        var oneWild = Covered(Grid([Jackpot, Ten, Jackpot, Ten, Jackpot], Jackpot), 1);
        Assert.False(Machine.Evaluate(oneWild, Stake, EveryLine).Jackpot);
        var short4 = Covered(Covered(Grid([Jackpot, Ten, Jackpot, Ten, Ten], Jackpot), 1), 3);
        var four = Machine.Evaluate(short4, Stake, EveryLine);
        Assert.False(four.Jackpot);
        Assert.DoesNotContain(four.Lines, line => line.Line == 0);
    }

    [Fact]
    public void A_draw_covers_its_wild_reels_and_a_grid_with_half_a_wild_reel_is_not_one_it_shows()
    {
        var random = new SeededRandom(2180);
        var covered = 0;
        for (var i = 0; i < 3_000; i++)
        {
            var symbols = Machine.Draw(random);
            Assert.True(Machine.Accepts(symbols));
            foreach (var reel in WildReels)
            {
                var wilds = Enumerable.Range(0, 3).Count(row => IsWild(symbols[(row * 5) + reel]));
                Assert.True(wilds is 0 or 3);
                covered += wilds == 3 ? 1 : 0;
            }

            // trang2: the Jackpot shows on reels 1, 3, 5 alone, each Wild on its own reel.
            Assert.All(Enumerable.Range(0, 15).Where(cell => cell % 5 is 0 or 2 or 4), cell => Assert.False(IsWild(symbols[cell])));
            Assert.All(Enumerable.Range(0, 15).Where(cell => cell % 5 is 1 or 3), cell => Assert.NotEqual(Jackpot, symbols[cell]));
            Assert.All(Enumerable.Range(0, 15).Where(cell => cell % 5 == 1), cell => Assert.NotEqual(WildTangMonk, symbols[cell]));
            Assert.All(Enumerable.Range(0, 15).Where(cell => cell % 5 == 3), cell => Assert.NotEqual(WildMonkeyKing, symbols[cell]));
        }

        Assert.InRange(covered, 300, 900);
        Assert.False(Machine.Accepts(Grid([Ten, WildMonkeyKing, Ten, Ten, Ten], Ten)));
        Assert.False(Machine.Accepts(Covered(Grid([Ten, Ten, Ten, Ten, Ten], Ten), 2)));
        Assert.True(Machine.Accepts(Covered(Grid([Ten, Ten, Ten, Ten, Ten], Ten), 1)));
        Assert.True(Machine.Accepts(Covered(Grid([Ten, Ten, Ten, Ten, Ten], Ten), 3)));
    }

    [Fact]
    public void A_forced_pop_lands_on_a_line_played_and_is_a_grid_it_shows()
    {
        var random = new SeededRandom(6060);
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
        Assert.Equal([100L, 1_000L, 10_000L], Machine.Stakes);
        Assert.Equal(2_000, Machine.TotalBet(100, EveryLine));
        Assert.Equal(200_000, Machine.TotalBet(10_000, [.. Enumerable.Reverse(EveryLine)]));
        Assert.Null(Machine.TotalBet(100, [.. Enumerable.Range(0, 19)]));
        Assert.Null(Machine.TotalBet(100, [.. Enumerable.Range(0, 19), 0]));
        Assert.Null(Machine.TotalBet(100, [.. Enumerable.Range(1, 20)]));
        Assert.Null(Machine.TotalBet(500, EveryLine));
    }

    [Fact]
    public void The_version_runs_under_its_own_id_with_free_spins_and_no_x2()
    {
        Assert.Equal(606, Machine.GameId);
        Assert.Equal(606, SlotMachines.TayDuKyGid);
        Assert.NotNull(SlotMachines.Of(SlotMachines.TayDuKyGid));

        // Its scene holds no X2 component (SlotTayDuKy.fire) and no chain of its own: free spins are drawn and read as paid ones.
        Assert.Null(((ISlotMachine)Machine).Gamble);
        Assert.Null(((ISlotMachine)Machine).Chain);
        Assert.True(((ISlotMachine)Machine).HasFreeSpins);
        Assert.True(((ISlotMachine)Machine).JackpotBots);
        Assert.Equal("Nổ Hũ", Machine.Describe([], jackpot: true));
        Assert.Equal("Thắng", Machine.Describe([], jackpot: false));

        short[] grid = [.. Enumerable.Range(0, 15).Select(cell => (short)(cell % 13))];
        Assert.Equal(grid, Machine.HistorySymbols(grid));
    }

    [Fact]
    public void The_twenty_lines_are_the_help_pages_pictures_line_one_the_middle_row()
    {
        // trang5's 20 pictures, checked cell by cell against AVGLinesBgController.ts:10, as the grid lays them (row 0 the bottom one).
        int[][] pictures =
        [
            [1, 1, 1, 1, 1], [2, 2, 2, 2, 2], [0, 0, 0, 0, 0], [2, 1, 0, 1, 2], [0, 1, 2, 1, 0],
            [1, 2, 1, 2, 1], [1, 0, 1, 0, 1], [2, 1, 2, 1, 2], [0, 1, 0, 1, 0], [1, 2, 2, 2, 1],
            [1, 0, 0, 0, 1], [0, 0, 1, 0, 0], [2, 2, 1, 2, 2], [0, 1, 1, 1, 0], [2, 1, 1, 1, 2],
            [2, 0, 2, 0, 2], [0, 2, 0, 2, 0], [1, 1, 2, 1, 1], [1, 1, 0, 1, 1], [0, 0, 2, 0, 0],
        ];
        Assert.Equal(pictures.Length, Machine.Lines.Count);
        for (var line = 0; line < pictures.Length; line++)
        {
            Assert.Equal(pictures[line], Machine.Lines[line]);
        }

        // Avenger's line 1 is the top row; this one's is the middle.
        Assert.Equal(Middle, Machine.Lines[0][0]);
        Assert.Equal(20, Machine.Lines.Select(line => string.Join(',', line)).Distinct().Count());
    }
}
