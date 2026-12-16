using Games.BauCua.Bonus;

namespace Games.BauCua.Tests.Bonus;

/// <summary>
/// The draw of a round's cells (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §2): every sequence of numbers it can ask for, each once
/// (<see cref="EverySequence"/>) — under a uniform source each is equally likely, so the counts below ARE the draw's distribution: the
/// animals equally likely and different, each line by its weight, independently. And the return to player the draw gives, through the
/// production paytable, is the one the contract computes from that definition.
/// </summary>
public sealed class BonusDrawTests
{
    [Fact]
    public void One_cell_falls_on_every_animal_alike_and_on_each_line_by_its_weight()
    {
        var table = new BonusTable(1, [new(1, 2, 3), new(2, 5, 1), new(3, 50, 2)]);
        var counts = new Dictionary<BonusCell, int>();
        var source = new EverySequence();
        var sequences = 0;
        do
        {
            var cell = Assert.Single(BonusDraw.Draw(table, source));
            counts[cell] = counts.GetValueOrDefault(cell) + 1;
            sequences++;
        }
        while (source.Advance());

        Assert.Equal(6 * 6, sequences);
        foreach (var animal in Gates.All)
        {
            Assert.Equal(3, counts[new BonusCell(animal, 1, 2)]);
            Assert.Equal(1, counts[new BonusCell(animal, 2, 5)]);
            Assert.Equal(2, counts[new BonusCell(animal, 3, 50)]);
        }

        Assert.Equal(18, counts.Count);
    }

    [Fact]
    public void Two_cells_fall_on_every_ordered_pair_of_different_animals_alike_with_independent_lines()
    {
        var table = new BonusTable(2, [new(1, 2, 2), new(3, 30, 1)]);
        var counts = new Dictionary<(BonusCell, BonusCell), int>();
        var source = new EverySequence();
        do
        {
            var cells = BonusDraw.Draw(table, source);
            Assert.Equal(2, cells.Count);
            Assert.NotEqual(cells[0].Gate, cells[1].Gate);
            counts[(cells[0], cells[1])] = counts.GetValueOrDefault((cells[0], cells[1])) + 1;
        }
        while (source.Advance());

        // 6 × 3 × 5 × 3 sequences; 30 ordered pairs × 2 × 2 lines, each pair of lines weighted w1 × w2.
        Assert.Equal(6 * 3 * 5 * 3, counts.Values.Sum());
        Assert.Equal(30 * 4, counts.Count);
        foreach (var ((first, second), count) in counts)
        {
            Assert.Equal(WeightOf(table, first) * WeightOf(table, second), count);
        }
    }

    /// <summary>The draw, enumerated, against the RTP the contract computes for table A: the draw is what the proof assumes.</summary>
    [Fact]
    public void Through_the_draw_proposal_A_returns_97_per_100()
    {
        var table = BonusFixtures.ProposalA;
        var rolls = BonusFixtures.AllRolls().ToList();
        long numerator = 0;
        long sequences = 0;
        var source = new EverySequence();
        do
        {
            var cells = BonusDraw.Draw(table, source);
            sequences++;
            foreach (var dice in rolls)
            {
                numerator += Paytable.ReturnMultiple(Animal.Shrimp, dice, cells);
            }
        }
        while (source.Advance());

        Assert.Equal(6 * 1_000, sequences);
        Assert.Equal((97L, 100L), BonusReturnToPlayerTests.Reduced((numerator, sequences * 216)));
    }

    [Fact]
    public void The_draw_reads_animal_then_line_for_each_cell()
    {
        var table = new BonusTable(2, [new(1, 2, 10), new(2, 8, 5)]);
        // First cell: the 4th animal of six (Crab), roll 12 → second line. Second: the 1st of the five left (Deer), roll 9 → first line.
        var source = new ScriptedRandom(4, 12, 0, 9);

        var cells = BonusDraw.Draw(table, source);

        Assert.Equal([new BonusCell(Animal.Crab, 2, 8), new BonusCell(Animal.Deer, 1, 2)], cells);
        Assert.Equal(4, source.Calls);
    }

    [Fact]
    public void A_source_out_of_range_is_refused()
    {
        var table = new BonusTable(1, [new(1, 2, 10)]);

        Assert.Throws<ArgumentOutOfRangeException>(() => BonusDraw.Draw(table, new Lying()));
    }

    private static int WeightOf(BonusTable table, BonusCell cell) =>
        table.Rows.Single(row => row.Dice == cell.Dice && row.Payout == cell.Payout).Weight;

    private sealed class Lying : IRandomSource
    {
        public int NextBelow(int exclusiveMax) => exclusiveMax == Gates.Count ? 0 : exclusiveMax;
    }
}
