using Games.Slots.MeoTaiLoc;
using static Games.Slots.MeoTaiLoc.MeoTaiLocGrid;

namespace Games.Slots.Tests;

/// <summary>
/// How Mèo Tài Lộc reads a draw: the tumble, what the Scatters and Jackpots collect, and every shape of draw that is not one of
/// its spins. A broken row must say so rather than pay something made up (CLAUDE.md rule 20), which is what lets the store, the
/// wire and the history all read one spin back from <c>symbols</c> alone.
/// </summary>
public sealed class MeoTaiLocMachineTests
{
    private const short Gid = 605;
    private const long Stake = 100;
    private const long TotalBet = Stake * 30;

    private static readonly MeoTaiLocMachine Machine = new(Gid);
    private static readonly int[] TheLine = [0];

    /// <summary>A grid laid row by row from the BOTTOM, six cells a row, as the client reads it.</summary>
    private static short[] Grid(params short[] cells)
    {
        Assert.Equal(Cells, cells.Length);
        return cells;
    }

    private static short[] Flat(int multiplier, params short[][] grids) => [.. grids.SelectMany(grid => grid), (short)multiplier];

    private static short[] Empty()
    {
        var grid = new short[Cells];
        Array.Fill(grid, MeoTaiLocGrid.Empty);
        return grid;
    }

    private static short[] Fill(short symbol, params (int At, short Cell)[] others)
    {
        var grid = new short[Cells];
        Array.Fill(grid, symbol);
        foreach (var (at, cell) in others)
        {
            grid[at] = cell;
        }

        return grid;
    }

    /// <summary>
    /// The refill a tier needs, filled from <paramref name="quiet"/> in turn: the nine paying symbols, so thirty fresh cells
    /// never bring eight of anything and the tumble stops after the one tier the test is about. Built the way the client reads
    /// it — column c takes refill[6 × i + c] for each of the cells it lost — and the places no cell falls into stay empty.
    /// </summary>
    private static short[] RefillFor(short[] grid, params short[] winners)
    {
        var refill = Empty();
        var quiet = (short[])[Gem, Blossom, Fan, Lantern, Firecracker, Ace, King, Queen, Jack];
        var next = 0;
        for (var column = 0; column < Columns; column++)
        {
            var lost = 0;
            for (var row = 0; row < Rows; row++)
            {
                lost += winners.Contains(Cell(grid, column, row)) ? 1 : 0;
            }

            for (var at = 0; at < lost; at++)
            {
                refill[(at * Columns) + column] = quiet[next++ % quiet.Length];
            }
        }

        return refill;
    }

    [Fact]
    public void A_grid_with_nothing_eight_times_pays_nothing_and_tumbles_no_further()
    {
        // Six columns of five, no symbol more than seven times: King and Queen seven each, the rest fewer.
        short[] cells =
        [
            King, Queen, Ace, Jack, Gem, Blossom,
            King, Queen, Ace, Jack, Fan, Lantern,
            King, Queen, Ace, Jack, Firecracker, Gem,
            King, Queen, Ace, Jack, Blossom, Fan,
            King, Queen, Ace, Jack, Lantern, Firecracker,
        ];
        var read = Machine.Read(Flat(1, Grid(cells)), Stake);
        Assert.Empty(read.Tiers);
        Assert.Equal(0, read.Won);
        Assert.Single(read.Grids);
        Assert.False(read.Pops);
        Assert.False(read.AwardsFreeSpins);

        var outcome = Machine.Evaluate(Flat(1, Grid(cells)), Stake, TheLine);
        Assert.True(outcome.IsBlank);
    }

    [Fact]
    public void Eight_of_one_symbol_pays_its_rate_of_the_total_bet_and_clears_every_cell_of_it()
    {
        // Eight Jacks on the bottom two rows; the refill drops eight fresh cells in.
        var first = Grid(
            Jack, Jack, Jack, Jack, Jack, Jack,
            Jack, Jack, King, Queen, Ace, Gem,
            Blossom, Fan, Lantern, Firecracker, King, Queen,
            Ace, Gem, Blossom, Fan, Lantern, Firecracker,
            King, Queen, Ace, Gem, Blossom, Fan);
        var refill = Empty();

        // Columns 0 and 1 lose two cells each, columns 2 to 5 one each: refill[6 * i + column].
        refill[0] = King; refill[6] = Queen;
        refill[1] = Ace; refill[7] = Gem;
        refill[2] = Blossom; refill[3] = Fan; refill[4] = Lantern; refill[5] = Firecracker;

        var read = Machine.Read(Flat(1, first, refill), Stake);
        var tier = Assert.Single(read.Tiers);
        var win = Assert.Single(tier);
        Assert.Equal(Jack, win.Symbol);
        Assert.Equal(8, win.Count);

        // Help page 2: eight Jacks pay x0.5 of the total bet.
        Assert.Equal(TotalBet / 2, win.Amount);
        Assert.Equal(TotalBet / 2, read.Won);
        Assert.Equal(2, read.Grids.Count);
        Assert.DoesNotContain(Jack, read.Final);
        Assert.Equal(King, Cell(read.Final, 0, 3));
        Assert.Equal(Queen, Cell(read.Final, 0, 4));
    }

    [Fact]
    public void Two_symbols_at_eight_on_one_tier_both_pay_and_both_clear()
    {
        var first = Grid(
            Jack, Jack, Jack, Jack, Jack, Jack,
            Jack, Jack, Queen, Queen, Queen, Queen,
            Queen, Queen, Queen, Queen, Ace, Gem,
            Blossom, Fan, Lantern, Firecracker, King, Ace,
            Gem, Blossom, Fan, Lantern, Firecracker, King);
        var refill = RefillFor(first, Queen, Jack);
        var read = Machine.Read(Flat(1, first, refill), Stake);
        var tier = Assert.Single(read.Tiers);
        Assert.Equal(2, tier.Count);

        // Ordered by code: Queen (9) before Jack (10).
        Assert.Equal([Queen, Jack], [.. tier.Select(win => win.Symbol)]);
        Assert.Equal([8, 8], [.. tier.Select(win => win.Count)]);

        // x0.8 and x0.5 of the total bet.
        Assert.Equal((TotalBet * 8 / 10) + (TotalBet / 2), read.Won);
    }

    [Fact]
    public void A_free_spins_multiplier_multiplies_every_tier_and_the_scatters()
    {
        var first = Fill(Jack, (0, Scatter), (1, Scatter), (2, Scatter), (3, Scatter));

        // Columns 0 to 3 keep their Scatter and lose four; columns 4 and 5 lose all five.
        var refill = RefillFor(first, Jack);
        var plain = Machine.Read(Flat(1, first, refill), Stake);
        var tripled = Machine.Read(Flat(3, first, refill), Stake);
        Assert.Equal(3, tripled.Multiplier);
        Assert.Equal(26, plain.Tiers[0][0].Count);
        Assert.Equal(4, plain.ScatterCount);
        Assert.True(plain.AwardsFreeSpins);

        // Jack x4 of the total bet at twelve cells or more, and four Scatters x6: both tripled.
        Assert.Equal(TotalBet * 4, plain.Tiers[0][0].Amount);
        Assert.Equal(TotalBet * 6, plain.ScatterPay);
        Assert.Equal(TotalBet * 10, plain.Won);
        Assert.Equal(plain.Won * 3, tripled.Won);
        Assert.Equal(plain.Tiers[0][0].Amount * 3, tripled.Tiers[0][0].Amount);
        Assert.Equal(plain.ScatterPay * 3, tripled.ScatterPay);
        Assert.Equal(MeoTaiLocGrid.FreeSpinsAwarded, Machine.Evaluate(Flat(3, first, refill), Stake, TheLine).FreeSpins);
    }

    [Fact]
    public void Scatters_and_jackpots_are_never_cleared_and_are_counted_on_the_last_grid()
    {
        // Three Jackpots on the first grid, a fourth falling in with the refill: four collected, so it pops.
        var first = Fill(Jack, (0, Jackpot), (1, Jackpot), (2, Jackpot));
        var refill = RefillFor(first, Jack);

        // A fourth Jackpot falls into column 3, which lost all five of its cells.
        refill[3] = Jackpot;
        var read = Machine.Read(Flat(1, first, refill), Stake);
        Assert.Equal(4, read.JackpotCount);
        Assert.True(read.Pops);
        Assert.Equal(3, read.Grids[0].Count(cell => cell == Jackpot));
        Assert.Equal(4, read.Final.Count(cell => cell == Jackpot));

        var outcome = Machine.Evaluate(Flat(1, first, refill), Stake, TheLine);
        Assert.True(outcome.Jackpot);
        Assert.Contains(outcome.Lines, line => line.Jackpot && line.Line == Jackpot);

        // The pop pays the pool, never a rate: its entry carries nothing of its own.
        Assert.Equal(read.Won, outcome.Won);
        Assert.Equal(read.Won, outcome.Lines.Sum(line => line.Amount));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(-1)]
    public void A_multiplier_the_family_never_pays_at_is_refused(int multiplier)
    {
        var grid = Fill(King, (0, Jack), (1, Queen), (2, Ace), (3, Gem), (4, Blossom), (5, Fan), (6, Lantern), (7, Firecracker),
            (8, Jack), (9, Queen), (10, Ace), (11, Gem), (12, Blossom), (13, Fan), (14, Lantern), (15, Firecracker),
            (16, Jack), (17, Queen), (18, Ace), (19, Gem), (20, Blossom), (21, Fan), (22, Lantern));
        var drawn = Flat(multiplier, grid);
        Assert.False(Machine.Accepts(drawn));
        Assert.Throws<ArgumentException>(() => Machine.Read(drawn, Stake));
    }

    [Theory]
    [InlineData(30)]   // no multiplier at all
    [InlineData(32)]   // a cell too many
    [InlineData(60)]   // two grids and no multiplier
    [InlineData(1)]
    [InlineData(0)]
    public void A_length_no_tumble_has_is_refused(int length)
    {
        var drawn = new short[length];
        Array.Fill(drawn, King);
        Assert.False(Machine.Accepts(drawn));
        Assert.Throws<ArgumentException>(() => Machine.Read(drawn, Stake));
    }

    [Fact]
    public void A_cell_that_is_no_symbol_is_refused()
    {
        var grid = Fill(King, (0, 11), (1, Jack), (2, Queen), (3, Ace), (4, Gem), (5, Blossom), (6, Fan), (7, Lantern),
            (8, Firecracker), (9, Jack), (10, Queen), (11, Ace), (12, Gem), (13, Blossom), (14, Fan), (15, Lantern),
            (16, Firecracker), (17, Jack), (18, Queen), (19, Ace), (20, Gem), (21, Blossom), (22, Fan));
        Assert.False(Machine.Accepts(Flat(1, grid)));
        Assert.False(Machine.Accepts(Flat(1, Fill(King, (0, MeoTaiLocGrid.Empty)))));
    }

    [Fact]
    public void A_tier_that_pays_with_no_grid_to_refill_it_is_refused()
    {
        // Thirty Kings pay and clear the whole grid, and the draw carries nothing to fill it with.
        Assert.False(Machine.Accepts(Flat(1, Fill(King))));
        var why = Assert.Throws<ArgumentException>(() => Machine.Read(Flat(1, Fill(King)), Stake));
        Assert.Contains("no grid to refill", why.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_refill_that_does_not_match_what_the_tier_cleared_is_refused()
    {
        var first = Fill(King);
        var full = RefillFor(first, King);

        // Right: thirty cells cleared, thirty fall in, and none of them brings eight of anything.
        Assert.True(Machine.Accepts(Flat(1, first, full)));

        // Wrong: a cell short where the tier cleared all five of the column.
        var short1 = (short[])full.Clone();
        short1[24] = MeoTaiLocGrid.Empty;
        Assert.False(Machine.Accepts(Flat(1, first, short1)));

        // Wrong: a cell too many where the tier cleared nothing.
        var nothingCleared = Fill(King, (0, Jack), (1, Queen), (2, Ace), (3, Gem), (4, Blossom), (5, Fan), (6, Lantern),
            (7, Firecracker), (8, Jack), (9, Queen), (10, Ace), (11, Gem), (12, Blossom), (13, Fan), (14, Lantern),
            (15, Firecracker), (16, Jack), (17, Queen), (18, Ace), (19, Gem), (20, Blossom), (21, Fan), (22, Lantern));
        var spare = Empty();
        spare[0] = King;
        Assert.False(Machine.Accepts(Flat(1, nothingCleared, spare)));
    }

    [Fact]
    public void A_draw_the_family_made_always_reads_back_and_never_runs_past_its_ceiling()
    {
        var random = new SeededRandom(7);
        for (var spin = 0; spin < 3_000; spin++)
        {
            var free = spin % 3 == 0;
            var symbols = Machine.Draw(random, free);
            Assert.True(Machine.Accepts(symbols));
            var read = Machine.Read(symbols, Stake);
            Assert.InRange(read.Tiers.Count, 0, MeoTaiLocMachine.MaxTiers);
            Assert.Equal(read.Tiers.Count + 1, read.Grids.Count);
            Assert.Equal(MeoTaiLocTumble.Length(read.Tiers.Count), symbols.Count);
            Assert.Equal(free ? read.Multiplier : 1, read.Multiplier);
            if (!free)
            {
                Assert.Equal(1, read.Multiplier);
            }

            // Every tier pays: a tier of nothing would throw the client's money bubbles off by one (§6.4).
            Assert.All(read.Tiers, tier => Assert.True(tier.Sum(win => win.Amount) > 0));
            Assert.Equal(read.Won, Machine.Evaluate(symbols, Stake, TheLine).Won);
        }
    }

    [Fact]
    public void A_forced_pop_always_collects_four_jackpots()
    {
        var random = new SeededRandom(11);
        for (var at = 0; at < 20; at++)
        {
            var symbols = Machine.DrawJackpot(random, TheLine);
            Assert.True(Machine.Accepts(symbols));
            var read = Machine.Read(symbols, Stake);
            Assert.True(read.JackpotCount >= MeoTaiLocGrid.SpecialCount);
            Assert.True(Machine.Evaluate(symbols, Stake, TheLine).Jackpot);
        }
    }

    /// <summary>
    /// What the admin page may lay: the opening grid alone, thirty cells of the family. A whole draw is taken too; anything
    /// else - a cell no grid holds, a grid too short, a broken whole draw - is refused before it ever reaches the database.
    /// </summary>
    [Fact]
    public void An_operator_lays_the_opening_grid_alone_or_a_whole_draw()
    {
        var opening = Fill(King);
        Assert.True(Machine.AcceptsOrder(opening));
        Assert.False(Machine.Accepts(opening));

        var broken = Fill(King);
        broken[17] = MeoTaiLocGrid.Empty;
        Assert.False(Machine.AcceptsOrder(broken));
        Assert.False(Machine.AcceptsOrder(opening[..(Cells - 1)]));
        Assert.False(Machine.AcceptsOrder([.. opening, Jack]));

        var whole = Machine.Draw(new SeededRandom(23));
        Assert.True(Machine.AcceptsOrder(whole));
        Assert.False(Machine.AcceptsOrder([.. whole, (short)1]));
    }

    /// <summary>
    /// The grid an operator laid opens the spin and nothing else of it is the operator's: the tumble that follows is drawn, the
    /// spin reads back, and a paid spin is still paid at one.
    /// </summary>
    [Fact]
    public void The_grid_an_operator_laid_opens_the_spin_and_the_tumble_is_drawn()
    {
        var random = new SeededRandom(29);
        var opening = Fill(Jack, (0, Queen), (7, King), (13, Gem), (19, Ace), (25, Blossom), (29, Fan));
        for (var at = 0; at < 50; at++)
        {
            var symbols = Machine.Complete(random, opening, free: false);
            Assert.Equal(opening, symbols.Take(Cells));
            Assert.True(Machine.Accepts(symbols));
            var read = Machine.Read(symbols, Stake);
            Assert.Equal(1, read.Multiplier);

            // Twenty-four Jacks on the opening grid: the first tier is that one symbol, at the rate of twelve cells or more.
            Assert.Equal(Jack, read.Tiers[0].Single().Symbol);
            Assert.Equal(24, read.Tiers[0].Single().Count);
            Assert.Equal(PayRates.Pay(TotalBet, MeoTaiLocMachine.Rates[Jack][^1]), read.Tiers[0].Single().Amount);
        }
    }

    /// <summary>A forced free spin draws its multiplier as a drawn one does, so the row alone still says what it paid at.</summary>
    [Fact]
    public void A_forced_free_spin_draws_its_multiplier()
    {
        var random = new SeededRandom(31);
        var opening = Fill(King, (0, Queen), (1, Jack), (2, Gem), (3, Ace), (4, Blossom), (5, Fan), (6, Lantern), (7, Firecracker));
        var seen = new HashSet<int>();
        for (var at = 0; at < 200; at++)
        {
            var symbols = Machine.Complete(random, opening, free: true);
            Assert.True(Machine.Accepts(symbols));
            seen.Add(Machine.Read(symbols, Stake).Multiplier);
        }

        Assert.Equal([2, 3, 4], [.. seen.Order()]);
    }

    /// <summary>A draw that is whole already - what the tests and a spin laid again from the history hand over - is left alone.</summary>
    [Fact]
    public void A_whole_draw_an_operator_laid_is_left_as_it_is()
    {
        var whole = Machine.Draw(new SeededRandom(37), free: true);
        Assert.Equal(whole, Machine.Complete(new SeededRandom(41), whole, free: false));
    }

    /// <summary>The chooser is what the store calls: it finishes the order and marks the spin forced.</summary>
    [Fact]
    public void The_chooser_opens_a_forced_spin_on_the_grid_the_operator_laid()
    {
        var opening = Fill(Queen, (0, Jack), (6, King), (12, Gem), (18, Ace), (24, Blossom));
        var chosen = SpinChooser.Choose(Machine, new SeededRandom(43), Stake, TheLine, new SpinLevers(new SpinForce(opening), 0));
        Assert.Equal(OutcomeSource.Forced, chosen.Source);
        Assert.Equal(opening, chosen.Symbols.Take(Cells));
        Assert.True(Machine.Accepts(chosen.Symbols));
        Assert.Equal(25, Machine.Read(chosen.Symbols, Stake).Tiers[0].Single().Count);
    }

    [Fact]
    public void The_family_is_registered_and_has_no_line_no_gamble_and_no_bonus_round()
    {
        var machine = SlotMachines.Of(SlotMachines.MeoTaiLocGid);
        Assert.NotNull(machine);
        Assert.Equal(605, SlotMachines.MeoTaiLocGid);
        Assert.True(machine.HasFreeSpins);
        Assert.Null(machine.Gamble);
        Assert.Null(machine.Bonus);
        Assert.Null(machine.Chain);
        Assert.Equal([100L, 500L, 1_000L, 5_000L, 10_000L], [.. machine.Stakes]);
    }
}
