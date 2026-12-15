using Games.Slots.ThanTai.Classic;
using Games.Slots.ThanTai.WildPops;
using static Games.Slots.ThanTai.ThanTaiGrid;

namespace Games.Slots.Tests;

/// <summary>
/// Thần Tài WildPops, the Hitclub and Go88 version (docs/cong/SO-LUAT-NHOM-A.md §22): the Wild stands for the Jackpot too, five Wilds pay 8,000
/// line stakes or take the jackpot when it pays more, and everything else is Sunwin's Thần Tài.
/// </summary>
public sealed class ThanTaiWildPopsMachineTests
{
    private const short Gid = 2204;
    private const long Stake = 100;
    private const long FiveWilds = 8_000 * Stake;

    private static readonly ThanTaiWildPopsMachine Machine = new(Gid);
    private static readonly ThanTaiClassicMachine Sunwin = new();

    private static readonly int[] MiddleLine = [0];

    private static readonly int[] EveryLine = [.. Enumerable.Range(0, 25)];

    [Fact]
    public void Five_wilds_pay_eight_thousand_line_stakes_until_the_spin_settles_against_the_jackpot()
    {
        var outcome = Middle(Wild, Wild, Wild, Wild, Wild);
        Assert.False(outcome.Jackpot);
        Assert.Equal(FiveWilds, outcome.Won);
        Assert.Equal(new LineWin(0, FiveWilds, Jackpot: false), outcome.PoolOrPay);
        Assert.Equal([new LineWin(0, FiveWilds, Jackpot: false)], outcome.Lines);

        // Sunwin's five Wilds pay 5,000 and never take the jackpot (Q4, Q5).
        var sunwin = Sunwin.Evaluate(Grid(Wild, Wild, Wild, Wild, Wild), Stake, MiddleLine);
        Assert.Equal(5_000 * Stake, sunwin.Won);
        Assert.Null(sunwin.PoolOrPay);
    }

    [Theory]
    [InlineData(Jackpot, Wild, Wild, Wild, Wild)]
    [InlineData(Wild, Wild, Jackpot, Jackpot, Jackpot)]
    [InlineData(Wild, Wild, Wild, Wild, Jackpot)]
    [InlineData(Jackpot, Jackpot, Jackpot, Jackpot, Jackpot)]
    public void A_line_of_jackpots_and_wilds_pops_the_jackpot(short a, short b, short c, short d, short e)
    {
        var outcome = Middle(a, b, c, d, e);
        Assert.True(outcome.Jackpot);
        Assert.Equal([new LineWin(0, 0, Jackpot: true)], outcome.Lines);
        Assert.Equal(0, outcome.Won);
        Assert.Null(outcome.PoolOrPay);
    }

    [Fact]
    public void The_wild_stands_for_the_jackpot_where_sunwins_does_not()
    {
        // J W W W W: a pop here, nothing at Sunwin (the Jackpot runs one, the Wilds none).
        Assert.True(Middle(Jackpot, Wild, Wild, Wild, Wild).Jackpot);
        var sunwin = Sunwin.Evaluate(Grid(Jackpot, Wild, Wild, Wild, Wild), Stake, MiddleLine);
        Assert.False(sunwin.Jackpot);
        Assert.Equal(0, sunwin.Won);

        // J J W Q K: three Jackpots here (25), two at Sunwin (4).
        Assert.Equal(25 * Stake, Middle(Jackpot, Jackpot, Wild, Queen, King).Won);
        Assert.Equal(4 * Stake, Sunwin.Evaluate(Grid(Jackpot, Jackpot, Wild, Queen, King), Stake, MiddleLine).Won);

        // W J Q K Q: two Jackpots (4); W W J Q K: three (25), above the Wilds' two (8).
        Assert.Equal(4 * Stake, Middle(Wild, Jackpot, Queen, King, Queen).Won);
        Assert.Equal(25 * Stake, Middle(Wild, Wild, Jackpot, Queen, King).Won);
    }

    [Theory]
    [InlineData(Toad, 20, 75, 500)]
    [InlineData(Coins, 16, 60, 375)]
    [InlineData(Firecracker, 12, 45, 275)]
    [InlineData(Ace, 10, 30, 150)]
    [InlineData(King, 5, 25, 50)]
    [InlineData(Queen, 3, 10, 25)]
    [InlineData(Jack, 2, 5, 10)]
    public void Every_other_symbol_pays_as_sunwins(short symbol, int three, int four, int five)
    {
        var other = symbol == Jack ? Queen : Jack;
        Assert.Equal(three * Stake, Middle(symbol, Wild, symbol, other, other).Won);
        Assert.Equal(four * Stake, Middle(symbol, symbol, Wild, symbol, other).Won);
        Assert.Equal(five * Stake, Middle(symbol, symbol, symbol, symbol, symbol).Won);
        Assert.Equal(50 * Stake, Middle(Wild, Wild, Wild, Scatter, symbol).Won);
        Assert.Equal(1000 * Stake, Middle(Wild, Wild, Wild, Wild, LuckyCat).Won);
        for (var run = 0; run <= 5; run++)
        {
            Assert.Equal(ThanTaiClassicMachine.Pays.RateOf(symbol, run), ThanTaiWildPopsMachine.Pays.RateOf(symbol, run));
            Assert.Equal(ThanTaiClassicMachine.Pays.RateOf(Jackpot, run), ThanTaiWildPopsMachine.Pays.RateOf(Jackpot, run));
            Assert.Equal(run == 5 ? 8_000 * PayRates.Scale : ThanTaiClassicMachine.Pays.RateOf(Wild, run), ThanTaiWildPopsMachine.Pays.RateOf(Wild, run));
        }
    }

    [Fact]
    public void A_line_of_jackpots_pops_before_a_line_of_five_wilds_whatever_its_id()
    {
        // Line 0 (the middle row) five Wilds, line 1 (the top row) five Jackpots: the Jackpots pop, the Wilds pay their 8,000 and take nothing.
        var outcome = Machine.Evaluate(Rows(top: Jackpot, middle: Wild, bottom: Queen), Stake, [1, 0]);
        Assert.True(outcome.Jackpot);
        Assert.Equal([new LineWin(0, FiveWilds, Jackpot: false), new LineWin(1, 0, Jackpot: true)], outcome.Lines);
        Assert.Equal(FiveWilds, outcome.Won);
        Assert.Null(outcome.PoolOrPay);
        Assert.Same(outcome, outcome.AgainstPool(long.MaxValue));
    }

    [Fact]
    public void Where_nothing_pops_the_first_line_of_five_wilds_may_take_the_jackpot_and_the_others_pay_eight_thousand()
    {
        var outcome = Machine.Evaluate(Enumerable.Repeat(Wild, 15).ToArray(), Stake, [2, 7, 1]);
        Assert.False(outcome.Jackpot);
        Assert.Equal([1, 2, 7], outcome.Lines.Select(line => line.Line));
        Assert.Equal(3 * FiveWilds, outcome.Won);
        Assert.Equal(new LineWin(1, FiveWilds, Jackpot: false), outcome.PoolOrPay);

        // The jackpot worth more pops on that line alone; one pop a spin (Q3).
        var popped = outcome.AgainstPool(FiveWilds + 1);
        Assert.True(popped.Jackpot);
        Assert.Equal([new LineWin(1, 0, Jackpot: true), new LineWin(2, FiveWilds, Jackpot: false), new LineWin(7, FiveWilds, Jackpot: false)], popped.Lines);
        Assert.Equal(2 * FiveWilds, popped.Won);
        Assert.Null(popped.PoolOrPay);
    }

    [Fact]
    public void A_further_line_of_jackpots_and_wilds_pays_as_read_without_the_pop()
    {
        // Line 0 five Jackpots pops; line 1 W W W W J pays as four Wilds (1,000), line 2 J J J J J as four Jackpots (100).
        var grid = Rows(top: Wild, middle: Jackpot, bottom: Jackpot);
        grid[14] = Jackpot;
        var outcome = Machine.Evaluate(grid, Stake, EveryLine[..3]);
        Assert.True(outcome.Jackpot);
        Assert.Equal([new LineWin(0, 0, Jackpot: true), new LineWin(1, 1000 * Stake, Jackpot: false), new LineWin(2, 100 * Stake, Jackpot: false)], outcome.Lines);
        Assert.Equal(1100 * Stake, outcome.Won);
        Assert.Null(outcome.PoolOrPay);
    }

    [Fact]
    public void Against_the_jackpot_five_wilds_pop_only_when_it_pays_more_than_their_eight_thousand()
    {
        var outcome = Middle(Wild, Wild, Wild, Wild, Wild);
        Assert.Same(outcome, outcome.AgainstPool(FiveWilds - 1));
        Assert.Same(outcome, outcome.AgainstPool(FiveWilds));

        var popped = outcome.AgainstPool(FiveWilds + 1);
        Assert.True(popped.Jackpot);
        Assert.Equal([new LineWin(0, 0, Jackpot: true)], popped.Lines);
        Assert.Equal(0, popped.Won);
        Assert.Null(popped.PoolOrPay);
        Assert.Equal(outcome.FreeSpins, popped.FreeSpins);
        Assert.Equal(outcome.BonusSymbols, popped.BonusSymbols);
    }

    [Fact]
    public void A_spin_that_pops_already_or_does_not_pay_its_line_never_settles_it_against_the_jackpot()
    {
        var line = new LineWin(0, FiveWilds, Jackpot: false);
        Assert.Throws<InvalidOperationException>(() => new SpinOutcome([new LineWin(1, 0, Jackpot: true), line], FiveWilds, Jackpot: true) { PoolOrPay = line }.AgainstPool(FiveWilds + 1));
        Assert.Throws<InvalidOperationException>(() => new SpinOutcome([], 0, Jackpot: false) { PoolOrPay = line }.AgainstPool(FiveWilds + 1));

        // A version without such a line: the spin stands, whatever the jackpot.
        var sunwin = Sunwin.Evaluate(Grid(Wild, Wild, Wild, Wild, Wild), Stake, MiddleLine);
        Assert.Same(sunwin, sunwin.AgainstPool(long.MaxValue));
    }

    [Fact]
    public void A_line_not_played_is_not_read()
    {
        var outcome = Machine.Evaluate(Enumerable.Repeat(Wild, 15).ToArray(), Stake, [5]);
        Assert.Equal(new LineWin(5, FiveWilds, Jackpot: false), outcome.PoolOrPay);
        Assert.Single(outcome.Lines);
    }

    [Fact]
    public void The_table_says_where_the_wild_stands_for_the_jackpot()
    {
        var pays = new Dictionary<short, int[]> { [Wild] = [0, 0, 8], [Jackpot] = [0, 0, 4], [Jack] = [0, 0, 2] };

        // Listed without the switch, or the switch without the listing: refused. Sunwin's table lists it nowhere.
        Assert.Throws<ArgumentException>(() => new LinePays(Wild, Jackpot, pays, [Jackpot, Jack]));
        Assert.Throws<ArgumentException>(() => new LinePays(Wild, Jackpot, pays, [Jack], wildStandsForJackpot: true));
        Assert.Throws<ArgumentException>(() => new LinePays(null, Jackpot, pays, [], wildStandsForJackpot: true));
        Assert.Throws<ArgumentException>(() => new LinePays(Wild, null, pays, [Jack], wildStandsForJackpot: true));
        Assert.Throws<ArgumentException>(() => new LinePays(Wild, Jackpot, pays, [Wild, Jackpot], wildStandsForJackpot: true));
        Assert.True(new LinePays(Wild, Jackpot, pays, [Jackpot, Jack], wildStandsForJackpot: true).Read([Wild, Jackpot, Jackpot]).Pops);
    }

    [Fact]
    public void Its_reels_are_option_b_sunwins_but_for_the_wild_the_jackpot_and_the_jack()
    {
        Assert.Equal(1000, ThanTaiWildPopsMachine.Reel.Total);
        var sunwin = ThanTaiClassicMachine.Reel.Weights.ToDictionary(entry => entry.Symbol, entry => entry.Weight);
        var mine = ThanTaiWildPopsMachine.Reel.Weights.ToDictionary(entry => entry.Symbol, entry => entry.Weight);
        Assert.Equal(sunwin.Keys.Order(), mine.Keys.Order());
        Assert.Equal((83, 19, 261), (mine[Wild], mine[Jackpot], mine[Jack]));
        Assert.All(mine.Keys.Where(symbol => symbol is not (Wild or Jackpot or Jack)), symbol => Assert.Equal(sunwin[symbol], mine[symbol]));
    }

    [Fact]
    public void It_shares_sunwins_grid_and_runs_under_the_callers_id()
    {
        ISlotMachine machine = Machine;
        Assert.Equal(Gid, machine.GameId);
        Assert.Equal(Sunwin.Stakes, machine.Stakes);
        Assert.Same(LuckyCatTreasure, machine.Bonus);
        Assert.Same(ThanTaiWildPopsMachine.X2, machine.Gamble);
        Assert.True(machine.HasFreeSpins);
        Assert.True(machine.JackpotBots);
        Assert.Null(machine.Chain);
        Assert.Equal(Sunwin.TotalBet(1_000, EveryLine), machine.TotalBet(1_000, EveryLine));
        Assert.Null(machine.TotalBet(500, EveryLine));
        Assert.Equal(18, Machine.Evaluate(Sprinkled(Scatter, 5), Stake, EveryLine).FreeSpins);
        Assert.Equal(4, Machine.Evaluate(Sprinkled(LuckyCat, 4), Stake, EveryLine).BonusSymbols);
        Assert.Equal("Nổ Hũ", machine.Describe([], jackpot: true));
        Assert.Equal("Thắng", machine.Describe([], jackpot: false));
    }

    /// <summary>
    /// The lines as the Hitclub and Go88 clients number and draw them, copied here on their own from T075/LinesBgController.ts:10, where
    /// row 0 is the top one (T073/DrawLineController.ts:33,38). Read from the other end they are Sunwin's 25 paths, lids 3 and 4, 9 and 10
    /// swapped: a line read here is the path the client draws for its lid, and a player's first n lines are the client's first n.
    /// </summary>
    [Fact]
    public void Its_lines_are_numbered_as_its_client_draws_them()
    {
        int[][] drawn =
        [
            [1, 1, 1, 1, 1], [0, 0, 0, 0, 0], [2, 2, 2, 2, 2], [2, 1, 0, 1, 2], [0, 1, 2, 1, 0],
            [1, 0, 0, 0, 1], [1, 2, 2, 2, 1], [0, 0, 1, 2, 2], [2, 2, 1, 0, 0], [1, 2, 1, 0, 1],
            [1, 0, 1, 2, 1], [0, 1, 1, 1, 0], [2, 1, 1, 1, 2], [0, 1, 0, 1, 0], [2, 1, 2, 1, 2],
            [1, 1, 0, 1, 1], [1, 1, 2, 1, 1], [0, 0, 2, 0, 0], [2, 2, 0, 2, 2], [0, 2, 2, 2, 0],
            [2, 0, 0, 0, 2], [1, 0, 2, 0, 1], [1, 2, 0, 2, 1], [0, 2, 0, 2, 0], [2, 0, 2, 0, 2],
        ];

        Assert.Equal(25, Machine.Lines.Count);
        for (var lid = 0; lid < drawn.Length; lid++)
        {
            Assert.Equal(drawn[lid].Select(row => 2 - row), Machine.Lines[lid]);
            Assert.Equal(Sunwin.Lines[lid switch { 3 => 4, 4 => 3, 9 => 10, 10 => 9, _ => lid }], Machine.Lines[lid]);
        }

        // Five Wilds along the path the client draws for lid 3, a V from the top row: line 3 here; Sunwin's line 4.
        var grid = Filler();
        for (var reel = 0; reel < 5; reel++)
        {
            grid[((2 - drawn[3][reel]) * 5) + reel] = Wild;
        }

        Assert.Equal(new LineWin(3, FiveWilds, Jackpot: false), Machine.Evaluate(grid, Stake, [3]).PoolOrPay);
        Assert.Equal([new LineWin(4, 5_000 * Stake, Jackpot: false)], Sunwin.Evaluate(grid, Stake, [4]).Lines);

        // A forced pop on lid 10 lays its Jackpots where the client draws lid 10.
        var laid = Machine.DrawJackpot(new SeededRandom(10), [10]);
        Assert.All(Enumerable.Range(0, 5), reel => Assert.Equal(Jackpot, laid[((2 - drawn[10][reel]) * 5) + reel]));
    }

    /// <summary>
    /// X2 stops after three winning picks, as the Hitclub and Go88 clients do on their own (T750/X2Controller.ts:122-125); Sunwin's takes
    /// five. Both keep 198 of a hundred a win.
    /// </summary>
    [Fact]
    public void Its_x2_takes_three_winning_picks_at_the_most_as_its_client_does()
    {
        Assert.Equal(3, ((ISlotMachine)Machine).Gamble!.MostPicks);
        Assert.Equal(5, ((ISlotMachine)Sunwin).Gamble!.MostPicks);
        Assert.Equal(1_980, Gamble.Next(1_000));
    }

    [Fact]
    public void A_forced_pop_lays_five_jackpots_on_one_of_the_lines_named()
    {
        var random = new SeededRandom(2204);
        for (var i = 0; i < 200; i++)
        {
            var outcome = Machine.Evaluate(Machine.DrawJackpot(random, [7, 19]), Stake, [7, 19]);
            Assert.True(outcome.Jackpot);
            Assert.Contains(outcome.Lines, line => line.Jackpot && line.Line is 7 or 19);
            Assert.Null(outcome.PoolOrPay);
        }
    }

    [Fact]
    public void Every_stake_pays_whole_amounts_and_an_auto_lose_opens_nothing()
    {
        var random = new SeededRandom(22041);
        foreach (var stake in Machine.Stakes)
        {
            for (var i = 0; i < 20_000; i++)
            {
                // PayRates.Pay throws on an amount that is not whole.
                var outcome = Machine.Evaluate(Machine.Draw(random), stake, EveryLine);
                Assert.True(outcome.PoolOrPay is null || (!outcome.Jackpot && outcome.Lines.Contains(outcome.PoolOrPay.Value)));
            }
        }

        for (var i = 0; i < 300; i++)
        {
            var losing = SpinChooser.Choose(Machine, random, Stake, EveryLine, new SpinLevers(null, 10_000));
            Assert.True(Machine.Evaluate(losing.Symbols, Stake, EveryLine).IsBlank);
        }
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

    /// <summary>Each row one symbol: row 0 the bottom one (line 2), row 1 the middle one (line 0), row 2 the top one (line 1).</summary>
    private static short[] Rows(short top, short middle, short bottom) =>
        [.. Enumerable.Range(0, 15).Select(cell => (cell / 5) switch { 0 => bottom, 1 => middle, _ => top })];

    /// <summary>Reel 1 all Queens, reel 2 all Kings, the rest Jacks: every line reads Q K J J J, which pays nothing, and nothing is scattered.</summary>
    private static short[] Filler() => [.. Enumerable.Range(0, 15).Select(cell => (cell % 5) switch { 0 => Queen, 1 => King, _ => Jack })];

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
