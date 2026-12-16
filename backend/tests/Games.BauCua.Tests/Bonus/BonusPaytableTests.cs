using Games.BauCua.Bonus;

namespace Games.BauCua.Tests.Bonus;

/// <summary>
/// What a gate returns under a round's bonus cells (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §8.1; owner A16): a cell on the gate whose
/// dice count is EXACTLY the count shown pays 1 + its profit, the stake included, instead of the classic multiple; any other case pays the
/// classic multiple. The oracle is written from that sentence, not from the code under test.
/// </summary>
public sealed class BonusPaytableTests
{
    [Fact]
    public void Every_gate_on_every_roll_under_every_single_cell_returns_what_the_rule_says()
    {
        var checkedCases = 0;
        foreach (var dice in BonusFixtures.AllRolls())
        {
            foreach (var cellGate in Gates.All)
            {
                for (var count = 1; count <= BonusCell.MostDice; count++)
                {
                    var cell = new BonusCell(cellGate, count, 37);
                    foreach (var gate in Gates.All)
                    {
                        Assert.Equal(Oracle(gate, dice, [cell]), Paytable.ReturnMultiple(gate, dice, [cell]));
                        checkedCases++;
                    }
                }
            }
        }

        Assert.Equal(216 * 6 * 3 * 6, checkedCases);
    }

    [Fact]
    public void Two_cells_each_pay_on_their_own_gate()
    {
        var dice = new Dice(Animal.Gourd, Animal.Gourd, Animal.Crab);
        BonusCell[] cells = [new(Animal.Gourd, 2, 8), new(Animal.Crab, 1, 2)];

        Assert.Equal(9, Paytable.ReturnMultiple(Animal.Gourd, dice, cells));
        Assert.Equal(3, Paytable.ReturnMultiple(Animal.Crab, dice, cells));
        Assert.Equal(0, Paytable.ReturnMultiple(Animal.Deer, dice, cells));
    }

    [Fact]
    public void No_cells_is_the_classic_odds()
    {
        foreach (var dice in BonusFixtures.AllRolls())
        {
            foreach (var gate in Gates.All)
            {
                Assert.Equal(Paytable.ReturnMultiple(gate, dice), Paytable.ReturnMultiple(gate, dice, []));
            }
        }
    }

    [Fact]
    public void A_cell_pays_only_on_its_exact_count()
    {
        // Three gourds: a gourd cell of 2 dice does not pay (3 shown, not 2) — the classic 4 does.
        var dice = new Dice(Animal.Gourd, Animal.Gourd, Animal.Gourd);

        Assert.Equal(4, Paytable.ReturnMultiple(Animal.Gourd, dice, [new BonusCell(Animal.Gourd, 2, 10)]));
        Assert.Equal(201, Paytable.ReturnMultiple(Animal.Gourd, dice, [new BonusCell(Animal.Gourd, 3, 200)]));
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(4, 5)]
    [InlineData(1, 0)]
    [InlineData(1, 1)]
    [InlineData(3, 1)]
    [InlineData(1, BonusCell.MostPayout + 1)]
    public void A_cell_out_of_range_cannot_be_made(int dice, int payout)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BonusCell(Animal.Deer, dice, payout));
    }

    [Fact]
    public void A_round_holds_at_most_one_cell_a_gate_and_no_unbuilt_cell()
    {
        var dice = new Dice(Animal.Deer, Animal.Gourd, Animal.Rooster);
        PlacedBet[] bets = [new(1, 100, (int)Animal.Deer, 1_000)];

        Assert.Throws<ArgumentException>(() => RoundRules.Settle(bets, dice, [new BonusCell(Animal.Deer, 1, 2), new BonusCell(Animal.Deer, 2, 4)]));
        Assert.Throws<ArgumentException>(() => RoundRules.Settle(bets, dice, [default(BonusCell)]));
    }

    [Fact]
    public void A_table_refuses_what_could_not_be_drawn()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BonusTable(0, [new(1, 2, 1)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BonusTable(7, [new(1, 2, 1)]));
        Assert.Throws<ArgumentException>(() => new BonusTable(1, []));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BonusTable(1, [new(1, 2, 0)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BonusTable(1, [new(4, 2, 1)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BonusTable(1, [new(1, 1, 1)]));
        Assert.Throws<ArgumentException>(() => new BonusTable(1, [new(1, 2, 1), new(1, 2, 5)]));
    }

    [Fact]
    public void A_tables_highest_return_is_its_best_line_or_the_classic_four()
    {
        Assert.Equal(201, BonusFixtures.ProposalA.HighestReturn);
        Assert.Equal(101, BonusFixtures.ProposalB.HighestReturn);
        Assert.Equal(4, new BonusTable(1, [new(1, 2, 1)]).HighestReturn);
        Assert.Equal(1_000, BonusFixtures.ProposalA.TotalWeight);
    }

    // The rule of A16, independent of the code under test.
    private static int Oracle(Animal gate, Dice dice, IReadOnlyList<BonusCell> cells)
    {
        var shown = new[] { dice.First, dice.Second, dice.Third }.Count(animal => animal == gate);
        var cell = cells.SingleOrDefault(c => c.Gate == gate);
        if (cell.Dice != 0 && cell.Dice == shown)
        {
            return 1 + cell.Payout;
        }

        return shown switch
        {
            0 => 0,
            1 => 2,
            2 => 3,
            _ => 4,
        };
    }
}
