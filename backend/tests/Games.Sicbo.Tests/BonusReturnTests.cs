using System.Numerics;

namespace Games.Sicbo.Tests;

/// <summary>
/// What the approved bonus odds cost the house, exactly: the return-to-player of every gate over the 216 rolls, the bonus
/// included, as a fraction (docs/THIET-KE-SICBO.md §4.1, Q1). The owner approved these odds BECAUSE no gate returns more
/// than Tài/Xỉu's 210/216: a change of odds or of eligible kinds that breaks this goes red here, not in the ledger.
/// </summary>
public sealed class BonusReturnTests
{
    [Fact]
    public void No_gate_returns_more_than_tai_xiu_under_the_approved_odds()
    {
        var ceiling = new Fraction(210, 216);
        var returns = Gates.All.ToDictionary(gate => gate.Id, gate => ReturnToPlayer(gate, BonusOdds.Approved));

        Assert.All(returns, pair => Assert.True(pair.Value.CompareTo(ceiling) <= 0, $"gate {pair.Key} returns {pair.Value.ToDouble():P4}"));
        Assert.Equal(ceiling, returns[3]);
        Assert.Equal(ceiling, returns[1]);

        // The closest: totals 7 and 14 at 96.94 %.
        var highestBonused = returns.Where(pair => BonusOdds.Approved.IsEligible(Gates.Of(pair.Key).Kind)).MaxBy(pair => pair.Value.ToDouble());
        Assert.True(highestBonused.Key is 42 or 49, $"gate {highestBonused.Key}");
        Assert.InRange(highestBonused.Value.ToDouble(), 0.9693, 0.9695);
    }

    [Fact]
    public void Every_winning_gate_eligible_at_the_live_games_six_percent_times_ten_would_return_more_than_the_stake_on_tai()
    {
        // The rejected policy (docs/THIET-KE-SICBO.md §4.1): it pays the player on Tài/Xỉu/Chẵn/Lẻ — 103.77 %.
        var everyKind = new BonusOdds(600, [0, 0, 1, 0], Enum.GetValues<GateKind>());
        Assert.InRange(ReturnToPlayer(Gates.Of(3), everyKind).ToDouble(), 1.0376, 1.0378);
    }

    // Σ over the rolls of (return + chance × (gate eligible and winning) × 1 / |eligible winning| × E[m − 1] × return) / 216.
    private static Fraction ReturnToPlayer(Gate gate, BonusOdds odds)
    {
        var expectedExtra = new Fraction(0, 1);
        for (var i = 0; i < odds.Weights.Count; i++)
        {
            expectedExtra += new Fraction((BigInteger)odds.Weights[i] * (BonusMultipliers.All[i] - 1), odds.TotalWeight);
        }

        var chance = new Fraction(odds.ChanceBasisPoints, 10_000);
        var total = new Fraction(0, 1);
        foreach (var dice in PaytableTests.AllRolls())
        {
            var multiple = Paytable.ReturnMultiple(gate, dice);
            if (multiple == 0)
            {
                continue;
            }

            total += new Fraction(multiple, 1);
            if (odds.IsEligible(gate.Kind))
            {
                var eligible = Gates.Winning(dice).Count(id => odds.IsEligible(Gates.Of(id).Kind));
                total += chance * expectedExtra * new Fraction(multiple, eligible);
            }
        }

        return total * new Fraction(1, 216);
    }

    private readonly record struct Fraction : IComparable<Fraction>
    {
        public Fraction(BigInteger numerator, BigInteger denominator)
        {
            var gcd = BigInteger.GreatestCommonDivisor(numerator, denominator);
            Numerator = numerator / gcd;
            Denominator = denominator / gcd;
        }

        public BigInteger Numerator { get; }

        public BigInteger Denominator { get; }

        public static Fraction operator +(Fraction a, Fraction b) =>
            new((a.Numerator * b.Denominator) + (b.Numerator * a.Denominator), a.Denominator * b.Denominator);

        public static Fraction operator *(Fraction a, Fraction b) => new(a.Numerator * b.Numerator, a.Denominator * b.Denominator);

        public int CompareTo(Fraction other) => (Numerator * other.Denominator).CompareTo(other.Numerator * Denominator);

        public double ToDouble() => (double)Numerator / (double)Denominator;
    }
}
