using Games.BauCua.Bonus;

namespace Games.BauCua.Tests.Bonus;

/// <summary>
/// The return to player of a bonus table, EXACTLY (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §2): every way the cells can fall — their
/// animals, every ordered choice of different animals equally likely; their lines, each by weight — times every one of the 216 rolls,
/// paid by the production paytable (<see cref="Paytable.ReturnMultiple(Animal, Dice, IReadOnlyList{BonusCell})"/>). Integers only: the
/// sum of weight × multiple over a common denominator, compared to the fraction by cross-multiplying. The version's table and the
/// contract's other one both come to 97/100 on every gate; the checks that would pass on no data are shown to see some (a changed weight, the classic odds).
/// </summary>
public sealed class BonusReturnToPlayerTests
{
    [Fact]
    public void Proposal_A_returns_97_per_100_on_every_gate()
    {
        foreach (var gate in Gates.All)
        {
            Assert.Equal((97L, 100L), Reduced(Returned(BonusFixtures.ProposalA, gate)));
        }
    }

    [Fact]
    public void The_versions_table_returns_97_per_100_on_every_gate()
    {
        foreach (var gate in Gates.All)
        {
            Assert.Equal((97L, 100L), Reduced(Returned(BauCuaBonusGame.Table, gate)));
        }
    }

    /// <summary>The contract's own control (§2): ×5 at 210 and ×2 at 140 comes to 20947/21600 — the sum sees the weights.</summary>
    [Fact]
    public void Another_weighting_gives_the_contracts_other_figure()
    {
        var shifted = new BonusTable(1,
        [
            new(1, 2, 140),
            new(2, 4, 200), new(2, 5, 210), new(2, 8, 100), new(2, 10, 40),
            new(3, 30, 100), new(3, 50, 100), new(3, 100, 60), new(3, 200, 50),
        ]);

        Assert.Equal((20947L, 21600L), Reduced(Returned(shifted, Animal.Deer)));
    }

    /// <summary>
    /// Every line paying what the classic odds pay already: no bonus at all, 199/216 (§2). A cell of one die cannot (its profit 2 at
    /// least: a return of 3 where one die returns 2), so the lines name two and three dice only.
    /// </summary>
    [Fact]
    public void Lines_that_pay_the_classic_multiple_give_the_classic_return()
    {
        var classic = new BonusTable(1, [new(2, 2, 540), new(3, 3, 310)]);

        Assert.Equal((199L, 216L), Reduced(Returned(classic, Animal.Fish)));
    }

    /// <summary>Σ weight × multiple, and the denominator it is over: (ordered animal choices) × (whole weight)^cells × 216 rolls.</summary>
    internal static (long Numerator, long Denominator) Returned(BonusTable table, Animal gate)
    {
        long numerator = 0;
        long choices = 0;
        foreach (var animals in Orderings(table.CellsPerRound))
        {
            choices++;
            foreach (var rows in Lines(table, table.CellsPerRound))
            {
                long weight = 1;
                var cells = new BonusCell[animals.Count];
                for (var i = 0; i < animals.Count; i++)
                {
                    weight *= rows[i].Weight;
                    cells[i] = new BonusCell(animals[i], rows[i].Dice, rows[i].Payout);
                }

                foreach (var dice in BonusFixtures.AllRolls())
                {
                    numerator += weight * Paytable.ReturnMultiple(gate, dice, cells);
                }
            }
        }

        var denominator = choices * 216;
        for (var i = 0; i < table.CellsPerRound; i++)
        {
            denominator *= table.TotalWeight;
        }

        return (numerator, denominator);
    }

    internal static (long, long) Reduced((long Numerator, long Denominator) fraction)
    {
        var divisor = (long)System.Numerics.BigInteger.GreatestCommonDivisor(fraction.Numerator, fraction.Denominator);
        return (fraction.Numerator / divisor, fraction.Denominator / divisor);
    }

    private static IEnumerable<IReadOnlyList<Animal>> Orderings(int length)
    {
        if (length == 0)
        {
            yield return [];
            yield break;
        }

        foreach (var shorter in Orderings(length - 1))
        {
            foreach (var animal in Gates.All.Where(animal => !shorter.Contains(animal)))
            {
                yield return [.. shorter, animal];
            }
        }
    }

    private static IEnumerable<IReadOnlyList<BonusRow>> Lines(BonusTable table, int length)
    {
        if (length == 0)
        {
            yield return [];
            yield break;
        }

        foreach (var shorter in Lines(table, length - 1))
        {
            foreach (var row in table.Rows)
            {
                yield return [.. shorter, row];
            }
        }
    }
}
