using System.Numerics;
using Platform.Core.Ledger;

namespace Games.Sicbo.Tests;

/// <summary>
/// What Tụ Phú Quý costs the house, exactly: the return-to-player of every one of the 52 gates over the 216 rolls, the
/// raise included, as a fraction (docs/cong/go88/THIET-KE-SICBO-SUPER.md §4). The table was CHOSEN so that every gate
/// that can rise returns the same 95 % and no gate passes Tài/Xỉu's 210/216 = 97.22 %; a change of a chance, of a step
/// or of which kinds may rise goes red here, not in the ledger.
/// </summary>
public sealed class GateBonusReturnTests
{
    private static readonly Fraction Ceiling = new(210, 216);

    [Fact]
    public void Every_gate_that_can_rise_returns_the_same_ninety_five_percent()
    {
        var rising = Gates.All.Where(gate => GateBonusOdds.Super.ChanceOf(gate.Id) > 0).ToList();

        // Six Đôi, Bão bất kỳ, six Bộ ba, fifteen Cặp số, fourteen Tổng: 42 of the 52.
        Assert.Equal(42, rising.Count);
        Assert.All(rising, gate => Assert.InRange(ReturnToPlayer(gate, GateBonusOdds.Super).ToDouble(), 0.94900, 0.95100));

        // And the spread within those 42 is four ten-thousandths of a point, not a loose band.
        var returns = rising.Select(gate => ReturnToPlayer(gate, GateBonusOdds.Super).ToDouble()).ToList();
        Assert.InRange(returns.Max() - returns.Min(), 0, 0.00010);
    }

    [Fact]
    public void No_gate_returns_more_than_tai_xiu_and_the_ten_that_never_rise_keep_their_own()
    {
        var returns = Gates.All.ToDictionary(gate => gate.Id, gate => ReturnToPlayer(gate, GateBonusOdds.Super));

        Assert.All(returns, pair => Assert.True(pair.Value.CompareTo(Ceiling) <= 0, $"gate {pair.Key} returns {pair.Value.ToDouble():P4}"));

        // Chẵn, Lẻ, Tài, Xỉu are already at the ceiling, which is why they never rise.
        foreach (var flat in (int[])[1, 2, 3, 4])
        {
            Assert.Equal(0, GateBonusOdds.Super.ChanceOf(flat));
            Assert.Equal(Ceiling, returns[flat]);
        }

        // Cược một mặt is left out for the wire's sake, not the arithmetic's: it keeps its own 199/216 = 92.13 %.
        foreach (var face in Enumerable.Range(33, 6))
        {
            Assert.Equal(0, GateBonusOdds.Super.ChanceOf(face));
            Assert.Equal(new Fraction(199, 216), returns[face]);
        }
    }

    [Fact]
    public void A_badge_never_lies_and_a_raise_is_always_above_the_gates_own_rate()
    {
        var checkedGates = 0;
        foreach (var gate in Gates.All)
        {
            var normal = Paytable.ListedReturn(gate);
            Assert.Equal(2 * normal, GateBonusSteps.RaisedRate(normal, GateBonusBadge.Doubled));
            Assert.Equal(3 * normal, GateBonusSteps.RaisedRate(normal, GateBonusBadge.Tripled));
            Assert.All(
                GateBonusSteps.All,
                badge => Assert.True(GateBonusSteps.RaisedRate(normal, badge) > normal, $"gate {gate.Id} on {badge}"));
            checkedGates++;
        }

        Assert.Equal(52, checkedGates);

        // The record refuses a badge that would lie, and a "raise" that is not one.
        Assert.Throws<ArgumentOutOfRangeException>(() => new RaisedGate(5, 11, 23, GateBonusBadge.Doubled));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RaisedGate(5, 11, 22, GateBonusBadge.Tripled));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RaisedGate(5, 11, 11, GateBonusBadge.None));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RaisedGate(53, 11, 22, GateBonusBadge.Doubled));
        Assert.Equal(17, new RaisedGate(5, 11, 17, GateBonusBadge.None).Payout);
    }

    [Fact]
    public void All_three_of_the_clients_art_tiers_are_reached()
    {
        // GameDefine3932.js:482-494 getRateValueBonus: lv1 up to 20, lv2 up to 100, lv3 above.
        var tiers = new HashSet<string>();
        foreach (var gate in Gates.All.Where(gate => GateBonusOdds.Super.ChanceOf(gate.Id) > 0))
        {
            foreach (var badge in GateBonusSteps.All)
            {
                var rate = GateBonusSteps.RaisedRate(Paytable.ListedReturn(gate), badge);
                tiers.Add(rate <= 20 ? "lv1" : rate <= 100 ? "lv2" : "lv3");
            }
        }

        Assert.Equal(["lv1", "lv2", "lv3"], tiers.Order());
    }

    [Fact]
    public void The_version_ceilings_keep_every_raise_inside_the_javascript_safe_range()
    {
        var checkedGates = 0;
        foreach (var gate in Gates.All)
        {
            var most = (Int128)GateLimits.Dragon.Of(gate.Id)
                * Paytable.MostReturned(gate)
                * (GateBonusOdds.Super.ChanceOf(gate.Id) > 0 ? GateBonusSteps.HighestMultiple : 1);
            Assert.True(most <= MoneyLimits.MaxAbsoluteAmount, $"gate {gate.Id} could return {most}");
            checkedGates++;
        }

        Assert.Equal(52, checkedGates);
    }

    [Fact]
    public void The_draw_asks_the_source_once_a_gate_and_once_more_only_when_the_gate_rises()
    {
        // Gate 1 never rises, so it is not asked at all. Gate 5 (Đôi 1, chance 2281) rises on 0 and takes a step draw;
        // the weight pick 75 lands past 40 and 35, so the third step: ×3, 11 → 33. Gate 6 misses on 9999.
        var values = new List<int> { 0, 75, 9_999 };
        values.AddRange(Enumerable.Repeat(9_999, 40));   // every other gate that can rise, missing
        var source = new BonusTests.ScriptedSource([.. values]);

        var raised = GateBonusDraw.Draw(GateBonusOdds.Super, source);

        Assert.Equal(0, source.Remaining);
        var only = Assert.Single(raised);
        Assert.Equal(5, only.GateId);
        Assert.Equal(11, only.NormalPayout);
        Assert.Equal(33, only.Payout);
        Assert.Equal(GateBonusBadge.Tripled, only.Badge);
    }

    [Fact]
    public void A_version_without_the_rich_gate_draws_nothing_and_asks_the_source_nothing()
    {
        var source = new BonusTests.ScriptedSource();

        Assert.Empty(GateBonusDraw.Draw(GateBonusOdds.Never, source));
        Assert.Equal(0, source.Remaining);
        Assert.False(GateBonusOdds.Never.CanRise);
        Assert.True(GateBonusOdds.Super.CanRise);
    }

    /// <summary>
    /// Σ over the 216 rolls of what the gate gives back: its own multiple when it is not raised, the raised rate when it
    /// is — (1 − q) × multiple + q × E[raised]. Exact in whole fractions, no floating point.
    /// </summary>
    private static Fraction ReturnToPlayer(Gate gate, GateBonusOdds odds)
    {
        var chance = new Fraction(odds.ChanceOf(gate.Id), 10_000);
        var expectedRaised = new Fraction(0, 1);
        if (odds.ChanceOf(gate.Id) > 0)
        {
            var normal = Paytable.ListedReturn(gate);
            for (var i = 0; i < odds.Weights.Count; i++)
            {
                expectedRaised += new Fraction(
                    (BigInteger)odds.Weights[i] * GateBonusSteps.RaisedRate(normal, GateBonusSteps.All[i]),
                    odds.TotalWeight);
            }
        }

        var one = new Fraction(1, 1);
        var total = new Fraction(0, 1);
        foreach (var dice in PaytableTests.AllRolls())
        {
            var multiple = Paytable.ReturnMultiple(gate, dice);
            if (multiple == 0)
            {
                continue;
            }

            total += (one + (chance * new Fraction(-1, 1))) * new Fraction(multiple, 1);
            total += chance * expectedRaised;
        }

        return total * new Fraction(1, 216);
    }

    private readonly record struct Fraction : IComparable<Fraction>
    {
        public Fraction(BigInteger numerator, BigInteger denominator)
        {
            var gcd = BigInteger.GreatestCommonDivisor(numerator, denominator);
            gcd = gcd.IsZero ? BigInteger.One : gcd;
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
