namespace Games.Xeng.Tests;

/// <summary>
/// The approved returns (Q1, docs/THIET-KE-XENG.md §4.1b), computed EXACTLY: every stop, and every sequence of LUCKY picks with its
/// probability under the draw's own rules (weights, 2 or 3 picks, never a picture twice), summed as fractions. The pinned values
/// come from an independent enumeration in Python made for the design; any change of a weight, a return, the pick count or the
/// "never twice" rule moves them far beyond the tolerance.
/// </summary>
public sealed class ExactReturnTests
{
    private const double Tolerance = 1e-11;

    private static readonly Lazy<Dictionary<Gate, Fraction>> Returns = new(Enumerate);

    [Theory]
    [InlineData(Gate.Mango, 0.961772013407)]
    [InlineData(Gate.Watermelon, 0.962179576330)]
    [InlineData(Gate.Apple, 0.960937244681)]
    [InlineData(Gate.Orange, 0.962179576330)]
    [InlineData(Gate.Bell, 0.962580583925)]
    [InlineData(Gate.Bar, 0.964852777280)]
    [InlineData(Gate.Star, 0.958270951436)]
    [InlineData(Gate.TripleSeven, 0.962778634905)]
    public void Each_fruit_gate_returns_what_was_approved(Gate gate, double expected) =>
        Assert.InRange(Returns.Value[gate].ToDouble(), expected - Tolerance, expected + Tolerance);

    [Fact]
    public void Tai_and_Xiu_return_twelve_thirteenths_and_ten_jackpots()
    {
        // 12/13 + 10 × 4,000 / 1,000,003 = 12,520,036 / 13,000,039.
        var expected = new Fraction(12_520_036, 13_000_039);
        Assert.Equal(expected, Returns.Value[Gate.Big]);
        Assert.Equal(expected, Returns.Value[Gate.Small]);
    }

    [Fact]
    public void Jackpot_and_lucky_come_as_often_as_approved()
    {
        Assert.Equal(1_000_003, RingWeights.Total);
        Assert.Equal(4_000, RingWeights.Of(SymbolKind.Jackpot)); // 0.4 % of the rounds
        Assert.Equal(30_000, RingWeights.Of(SymbolKind.Lucky)); // 3 %
        var smallPictures = new[]
        {
            SymbolKind.MangoX3, SymbolKind.WatermelonX3, SymbolKind.AppleX3, SymbolKind.OrangeX3, SymbolKind.BellX3,
            SymbolKind.StarX3, SymbolKind.TripleSevenX3,
        }.Sum(RingWeights.Of);
        Assert.InRange(smallPictures / (double)RingWeights.Total, 0.642, 0.643); // the light rests on an "x3" in ~64 % of the rounds
    }

    private static Dictionary<Gate, Fraction> Enumerate()
    {
        var returns = Gates.All.ToDictionary(gate => gate, _ => Fraction.Zero);
        var total = RingWeights.Total;
        foreach (var stop in Enumerable.Range(1, Ring.Cells))
        {
            var atStop = new Fraction(RingWeights.AtCell(stop), total);
            if (stop != Ring.LuckyCell)
            {
                Add(atStop, [stop]);
                continue;
            }

            foreach (var count in new[] { RoundResult.LeastPicks, RoundResult.MostPicks })
            {
                var ofCount = atStop * new Fraction(count == RoundResult.MostPicks ? RingWeights.ThreePicksIn : RingWeights.ThreePicksOutOf - RingWeights.ThreePicksIn, RingWeights.ThreePicksOutOf);
                Picks(ofCount, [], Ring.OrdinaryCells.ToList(), count);
            }
        }

        // Tai/Xiu: the score is even over 1..13 and independent of the ring.
        foreach (var side in new[] { Gate.Big, Gate.Small })
        {
            returns[side] += new Fraction(6 * Paytable.SideReturn, Paytable.HighestScore);
        }

        return returns;

        void Picks(Fraction probability, List<int> picked, List<int> left, int count)
        {
            if (picked.Count == count)
            {
                Add(probability, [Ring.LuckyCell, .. picked]);
                return;
            }

            var weights = left.Sum(RingWeights.AtCell);
            foreach (var cell in left)
            {
                var kind = Ring.KindAt(cell);
                Picks(
                    probability * new Fraction(RingWeights.AtCell(cell), weights),
                    [.. picked, cell],
                    [.. left.Where(other => Ring.KindAt(other) != kind)],
                    count);
            }
        }

        void Add(Fraction probability, IReadOnlyList<int> cells)
        {
            // The ring's part alone: Tai/Xiu's own side is added once, above, so a score is irrelevant here (any will do).
            var result = RoundResult.Of(1, cells);
            foreach (var gate in Gates.All)
            {
                var multiple = Paytable.ReturnOf(gate, result) - (gate == Gate.Small ? Paytable.SideReturn : 0);
                if (multiple > 0)
                {
                    returns[gate] += probability * multiple;
                }
            }
        }
    }
}
