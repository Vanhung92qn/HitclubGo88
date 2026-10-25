namespace Games.Sicbo.Tests;

/// <summary>The toad's bonus: drawn on a winning gate with equal chance, its multiplier by weight.</summary>
public sealed class BonusTests
{
    private static readonly Dice TwoTwoFive = new(2, 2, 5);

    private static readonly GateKind[] AllKinds = Enum.GetValues<GateKind>();

    [Fact]
    public void Odds_of_never_draw_nothing_and_take_nothing_from_the_source()
    {
        var source = new ScriptedSource();
        Assert.Null(BonusDraw.Draw(TwoTwoFive, BonusOdds.Never, source));
        Assert.Equal(0, source.Remaining);
    }

    [Fact]
    public void The_chance_is_a_draw_below_it_in_basis_points()
    {
        var odds = new BonusOdds(3_000, [1, 0, 0, 0], AllKinds);
        Assert.NotNull(BonusDraw.Draw(TwoTwoFive, odds, new ScriptedSource(2_999, 0, 0)));
        Assert.Null(BonusDraw.Draw(TwoTwoFive, odds, new ScriptedSource(3_000)));
    }

    [Fact]
    public void Every_winning_gate_can_be_drawn_and_no_other()
    {
        var winning = Gates.Winning(TwoTwoFive);
        var odds = new BonusOdds(10_000, [1, 0, 0, 0], AllKinds);
        for (var i = 0; i < winning.Count; i++)
        {
            var bonus = BonusDraw.Draw(TwoTwoFive, odds, new ScriptedSource(0, i, 0));
            Assert.Equal(new RoundBonus(winning[i], 2), bonus);
        }
    }

    [Fact]
    public void The_multiplier_follows_its_weight()
    {
        var odds = new BonusOdds(10_000, [5, 3, 1, 1], AllKinds);
        int Multiplier(int pick) => BonusDraw.Draw(TwoTwoFive, odds, new ScriptedSource(0, 0, pick))!.Value.Multiplier;

        Assert.Equal([2, 2, 2, 2, 2, 5, 5, 5, 10, 88], Enumerable.Range(0, 10).Select(Multiplier));
        Assert.Equal(10, odds.TotalWeight);
    }

    [Fact]
    public void A_cryptographic_draw_lands_only_on_winning_gates_of_an_eligible_kind_with_a_known_multiplier()
    {
        var odds = new BonusOdds(10_000, [1, 1, 1, 1], BonusOdds.Approved.EligibleKinds);
        var source = new CryptoRandomSource();
        var drawn = 0;
        for (var i = 0; i < 2_000; i++)
        {
            var dice = Dice.Roll(source);
            var bonus = BonusDraw.Draw(dice, odds, source);
            if (bonus is null)
            {
                // Only a roll that wins no double, combination or total: 1-1-1 and 6-6-6.
                Assert.True(dice is { IsTriple: true, Total: 3 or 18 }, $"{dice} won an eligible gate but drew no bonus.");
                continue;
            }

            drawn++;
            Assert.Contains(bonus.Value.GateId, Gates.Winning(dice));
            Assert.Contains(Gates.Of(bonus.Value.GateId).Kind, odds.EligibleKinds);
            Assert.Contains(bonus.Value.Multiplier, BonusMultipliers.All);
        }

        Assert.True(drawn > 1_900);
    }

    [Fact]
    public void The_approved_odds_are_three_percent_on_doubles_combinations_and_totals_weighted_40_30_25_5()
    {
        var odds = BonusOdds.Approved;
        Assert.Equal(300, odds.ChanceBasisPoints);
        Assert.Equal([40, 30, 25, 5], odds.Weights);
        Assert.Equal([GateKind.SpecificDouble, GateKind.TwoDiceCombination, GateKind.Total], odds.EligibleKinds);
    }

    [Fact]
    public void Under_the_approved_odds_the_gate_is_drawn_among_the_winning_doubles_combinations_and_totals_only()
    {
        // 2-2-5 wins Lẻ, Xỉu, Đôi 2, Cặp 2-5, 1 mặt 2, 1 mặt 5 and Tổng 9: only Đôi 2 (6), Cặp 2-5 (25), Tổng 9 (44) qualify.
        int Gate(int pick) => BonusDraw.Draw(TwoTwoFive, BonusOdds.Approved, new ScriptedSource(0, pick, 0))!.Value.GateId;

        Assert.Equal([6, 25, 44], Enumerable.Range(0, 3).Select(Gate));
        // The draw asks the source for one of exactly three: a fourth is out of the range it gave.
        Assert.Throws<Xunit.Sdk.InRangeException>(() => Gate(3));
    }

    [Fact]
    public void A_roll_that_wins_no_eligible_gate_has_no_bonus()
    {
        var source = new ScriptedSource(0);
        Assert.Null(BonusDraw.Draw(new Dice(1, 1, 1), BonusOdds.Approved, source));
        Assert.Equal(0, source.Remaining);
    }

    [Fact]
    public void Odds_out_of_shape_are_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BonusOdds(-1, [1, 1, 1, 1], AllKinds));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BonusOdds(10_001, [1, 1, 1, 1], AllKinds));
        Assert.Throws<ArgumentException>(() => new BonusOdds(100, [1, 1, 1], AllKinds));
        Assert.Throws<ArgumentException>(() => new BonusOdds(100, [1, -1, 1, 1], AllKinds));
        Assert.Throws<ArgumentException>(() => new BonusOdds(100, [0, 0, 0, 0], AllKinds));
        Assert.Throws<ArgumentException>(() => new BonusOdds(100, [int.MaxValue, 1, 0, 0], AllKinds));
        Assert.Throws<ArgumentException>(() => new BonusOdds(100, [1, 1, 1, 1], []));
        Assert.Throws<ArgumentException>(() => new BonusOdds(100, [1, 1, 1, 1], [(GateKind)99]));
        Assert.Equal(0, new BonusOdds(0, [0, 0, 0, 0], []).TotalWeight);
    }

    [Fact]
    public void A_bonus_names_a_real_gate_and_a_known_multiplier()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new RoundBonus(0, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RoundBonus(53, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RoundBonus(3, 3));
        Assert.Equal([2, 5, 10, 88], BonusMultipliers.All);
    }

    /// <summary>Returns the given values in order; each must be in range of the draw that takes it.</summary>
    internal sealed class ScriptedSource(params int[] values) : IRandomSource
    {
        private readonly Queue<int> values = new(values);

        public int Remaining => values.Count;

        public int NextBelow(int exclusiveMax)
        {
            var value = values.Dequeue();
            Assert.InRange(value, 0, exclusiveMax - 1);
            return value;
        }
    }
}
