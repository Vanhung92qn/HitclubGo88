using Games.Aviator;
using Games.Aviator.SunPhung;

namespace Games.Aviator.Tests;

/// <summary>The rules of the admin's levers on the crash (docs/THIET-KE-AVIATOR.md §15).</summary>
public sealed class CrashLeversTests
{
    [Theory]
    [InlineData(100, true)]
    [InlineData(10_000, true)]
    [InlineData(99, false)]
    [InlineData(10_001, false)]
    public void A_crash_rate_is_on_the_curve(int rate, bool expected) =>
        Assert.Equal(expected, CrashLevers.IsCrashRate(rate, SunPhungRules.Version));

    [Theory]
    [InlineData(5_000, 6_000, true)]
    [InlineData(5_000, 5_999, false)]
    [InlineData(5_000, 4_000, false)]
    [InlineData(0, 90_000, true)]
    public void A_crash_moves_only_a_second_ahead_of_the_bird(long flownMs, long crashMs, bool expected) =>
        Assert.Equal(expected, CrashLevers.CanMoveTo(flownMs, crashMs));

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(100, 99, true)]
    [InlineData(50, 49, true)]
    [InlineData(50, 50, false)]
    public void The_dial_strikes_its_share_of_a_fair_roll(int percent, int roll, bool expected) =>
        Assert.Equal(expected, CrashLevers.Strikes(percent, roll));

    [Fact]
    public void The_dial_strikes_exactly_its_percent_of_the_hundred_rolls()
    {
        foreach (var percent in new[] { 0, 1, 37, 100 })
        {
            Assert.Equal(percent, Enumerable.Range(0, 100).Count(roll => CrashLevers.Strikes(percent, roll)));
        }
    }

    [Theory]
    // Just below the lowest automatic rate: nobody's is reached.
    [InlineData(500, new[] { 200, 300 }, 199)]
    // Never above what was drawn: a low draw stays as it is.
    [InlineData(130, new[] { 200 }, 130)]
    [InlineData(100, new[] { 200 }, 100)]
    // Never below ×1.01: a rate of ×1.01 or ×1.02 is the one the lever cannot put under it.
    [InlineData(500, new[] { 102 }, 101)]
    [InlineData(500, new[] { 101 }, 101)]
    public void Auto_lose_lays_the_crash_just_below_the_wallets_lowest_rate(int drawn, int[] autoRates, int expected) =>
        Assert.Equal(expected, CrashLevers.AutoLose(drawn, autoRates, anyHand: false));

    // A bet by hand: ×1.01 whatever the others' rates, or one distant rate would let the hand leave high; about 170 ms.
    [Theory]
    [InlineData(500, new int[0], 101)]
    [InlineData(800, new[] { 9_999 }, 101)]
    [InlineData(100, new int[0], 100)]
    public void Auto_lose_over_a_hand_lays_one_point_o_one(int drawn, int[] autoRates, int expected) =>
        Assert.Equal(expected, CrashLevers.AutoLose(drawn, autoRates, anyHand: true));

    [Fact]
    public void Auto_lose_leaves_no_automatic_rate_above_the_floor_reached()
    {
        foreach (var lowest in new[] { 103, 150, 200, 9_999 })
        {
            var crash = CrashLevers.AutoLose(10_000, [lowest, lowest + 1], anyHand: false);
            Assert.False(Payout.AutoWins(lowest, crash));
        }
    }
}
