using Games.Aviator.Classic;
using Games.Aviator.SunPhung;

namespace Games.Aviator.Tests;

/// <summary>Whole coins: rounded down, and who wins on the crash point itself.</summary>
public sealed class PayoutTests
{
    [Theory]
    [InlineData(1_000, 100, 1_000)]
    [InlineData(1_000, 101, 1_010)]
    [InlineData(1_001, 101, 1_011)] // 1,011.01 rounded down.
    [InlineData(1_999, 199, 3_978)] // 3,978.01
    [InlineData(1_099, 199, 2_187)] // 2,187.01
    [InlineData(1_049, 150, 1_573)] // 1,573.5 is rounded down, not to the nearest.
    [InlineData(1_999, 150, 2_998)] // 2,998.5
    [InlineData(1_999, 197, 3_938)] // 3,938.03
    [InlineData(1_111, 199, 2_210)] // 2,210.89 is rounded down, not up.
    [InlineData(100_000_000, 10_000, 10_000_000_000)]
    public void A_stake_returns_its_rate_rounded_down(long stake, int rate, long won) => Assert.Equal(won, Payout.Won(stake, rate, SunPhungRules.Version));

    [Fact]
    public void The_part_rounded_away_is_never_more_than_a_coin_and_never_negative()
    {
        for (long stake = 1_000; stake < 1_400; stake++)
        {
            for (var rate = RateCurve.Least; rate <= Caps.SunPhung; rate += 37)
            {
                var kept = (stake * rate) - (Payout.Won(stake, rate, SunPhungRules.Version) * 100);
                Assert.InRange(kept, 0, 99);
            }
        }
    }

    [Fact]
    public void A_return_past_what_the_wire_can_carry_is_refused() =>
        Assert.Throws<OverflowException>(() => Payout.Won(Payout.MostOnTheWire, 10_000, SunPhungRules.Version));

    [Fact]
    public void A_rate_past_its_versions_curve_is_refused_though_another_version_pays_it()
    {
        // Sun Phung's curve stops at ×100; Classic's goes on to ×2,000, the family's ceiling. The database holds the same (V670).
        Assert.Equal(100_000, Payout.Won(1_000, SunPhungRules.Curve.Cap, SunPhungRules.Version));
        Assert.Throws<ArgumentOutOfRangeException>(() => Payout.Won(1_000, SunPhungRules.Curve.Cap + 1, SunPhungRules.Version));
        Assert.Equal(100_010, Payout.Won(1_000, SunPhungRules.Curve.Cap + 1, ClassicRules.Version));
        Assert.Equal(2_000_000, Payout.Won(1_000, ClassicRules.Curve.Cap, ClassicRules.Version));
        Assert.Throws<ArgumentOutOfRangeException>(() => Payout.Won(1_000, ClassicRules.Curve.Cap + 1, ClassicRules.Version));
    }

    [Fact]
    public void An_automatic_rate_on_the_crash_point_wins_and_one_above_loses()
    {
        Assert.True(Payout.AutoWins(250, 250));
        Assert.True(Payout.AutoWins(249, 250));
        Assert.False(Payout.AutoWins(251, 250));
    }

    [Fact]
    public void A_hand_cash_out_wins_only_before_the_crash_and_so_below_its_rate()
    {
        var crashMs = SunPhungRules.Curve.MsOf(250);
        Assert.True(Payout.HandWins(crashMs - 1, crashMs));
        Assert.False(Payout.HandWins(crashMs, crashMs));
        Assert.True(SunPhungRules.Curve.AtMs(crashMs - 1) < 250);
    }
}
