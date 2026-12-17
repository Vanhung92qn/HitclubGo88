using System.Numerics;
using Platform.Core.Ledger;

namespace Games.BatMon.Tests;

/// <summary>
/// The return of the table the lead chose (A, 2026-12-17; docs/cong/go88/HOP-DONG-BAT-MON.md §2), pinned to the fraction over every fair
/// outcome and every X2 draw — not sampled, so a changed constant of the paytable or of the X2 draw moves it.
/// </summary>
public sealed class PaytableTests
{
    private static readonly List<BonusCells> EveryBonus = ListEveryBonus();

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public void Table_A_returns_exactly_1141_in_1168_over_every_outcome_and_every_X2_draw(int gate)
    {
        // 8^4 X2 draws, each equally likely; 4,088 fair outcomes, each equally likely; one coin on the gate.
        Assert.Equal(4_096, EveryBonus.Count);
        long returned = 0;
        foreach (var bonus in EveryBonus)
        {
            foreach (var outcome in Outcome.Normal)
            {
                returned += Paytable.Multiplier(gate, outcome, bonus);
            }
        }

        AssertFraction(returned, 4_096L * Outcome.NormalCount, 1_141, 1_168);
    }

    [Fact]
    public void Without_an_X2_on_the_gate_a_bet_returns_267_in_292()
    {
        // Every X2 cell on another gate: the base table, 2 / 3 / 4 for one, two, three wheels (the jackpot's four never comes).
        var elsewhere = BonusCells.Of([1, 1, 1, 1]);
        long returned = Outcome.Normal.Sum(outcome => (long)Paytable.Multiplier(0, outcome, elsewhere));

        AssertFraction(returned, Outcome.NormalCount, 267, 292);
    }

    [Fact]
    public void Each_X2_cell_known_before_betting_would_put_its_gate_above_its_stake()
    {
        // Why the X2 cells are drawn at the close and shown only after it (§7): one X2 on the gate, known, adds the 511 outcomes where its
        // wheel stops there to the base 3,738 — 4,249 / 4,088 = 607 / 584, about 1.039 times the stake.
        var oneOnTheGate = BonusCells.Of([0, 1, 1, 1]);
        long returned = Outcome.Normal.Sum(outcome => (long)Paytable.Multiplier(0, outcome, oneOnTheGate));

        Assert.True(returned > Outcome.NormalCount, $"{returned} / {Outcome.NormalCount}");
        AssertFraction(returned, Outcome.NormalCount, 607, 584);
    }

    [Theory]
    [InlineData(new[] { 1, 2, 3, 4 }, new[] { 7, 7, 7, 7 }, 0, 0)]
    [InlineData(new[] { 0, 2, 3, 4 }, new[] { 7, 7, 7, 7 }, 0, 2)]
    [InlineData(new[] { 0, 2, 3, 4 }, new[] { 0, 7, 7, 7 }, 0, 3)]
    [InlineData(new[] { 0, 0, 3, 4 }, new[] { 7, 7, 7, 7 }, 0, 3)]
    [InlineData(new[] { 0, 0, 0, 4 }, new[] { 7, 7, 7, 7 }, 0, 4)]
    [InlineData(new[] { 0, 0, 0, 4 }, new[] { 0, 0, 0, 7 }, 0, 7)]
    [InlineData(new[] { 0, 0, 0, 4 }, new[] { 0, 0, 0, 4 }, 4, 3)]
    [InlineData(new[] { 0, 0, 0, 4 }, new[] { 0, 0, 0, 4 }, 6, 0)]
    public void A_bet_gets_back_one_plus_what_its_wheels_count(int[] stops, int[] doubles, int gate, int expected)
    {
        Assert.Equal(expected, Paytable.Multiplier(gate, Outcome.Of(stops), BonusCells.Of(doubles)));
    }

    [Fact]
    public void The_highest_return_is_the_jackpot_pattern_on_four_X2_cells_and_a_fair_round_stays_at_seven()
    {
        Assert.Equal(9, Paytable.HighestReturn);
        Assert.Equal(9, Paytable.Multiplier(3, Outcome.Jackpot(3), BonusCells.Of([3, 3, 3, 3])));
        Assert.Equal(7, EveryBonus.Max(bonus => Outcome.Normal.Max(outcome => Paytable.Multiplier(3, outcome, bonus))));
    }

    [Fact]
    public void Every_return_a_gate_limit_allows_is_javascript_safe()
    {
        Assert.Equal(900_000_000, RoundRules.MostReturnedOnAGate);
        Assert.True(RoundRules.MostReturnedOnAGate <= MoneyLimits.MaxAbsoluteAmount);
    }

    private static void AssertFraction(long numerator, long denominator, long expectedNumerator, long expectedDenominator)
    {
        var divisor = (long)BigInteger.GreatestCommonDivisor(numerator, denominator);
        Assert.Equal((expectedNumerator, expectedDenominator), (numerator / divisor, denominator / divisor));
    }

    private static List<BonusCells> ListEveryBonus()
    {
        var all = new List<BonusCells>();
        for (var code = 0; code < 4_096; code++)
        {
            all.Add(BonusCells.Of([code / 512, code / 64 % 8, code / 8 % 8, code % 8]));
        }

        return all;
    }
}
