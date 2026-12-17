using Games.Aviator.Classic;

namespace Games.Aviator.Tests;

/// <summary>A version's rules as the family's store takes them (<see cref="AviatorVersion"/>).</summary>
public sealed class AviatorVersionTests
{
    [Fact]
    public void A_jackpot_has_a_crash_and_a_rest_and_a_version_a_curve()
    {
        JackpotCrash drawn = (crashRate, _) => crashRate;
        Assert.Throws<ArgumentNullException>(() => new AviatorJackpotRule(null!, TimeSpan.FromSeconds(1), openBetsWinAtCrash: true));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AviatorJackpotRule(drawn, TimeSpan.Zero, openBetsWinAtCrash: true));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AviatorJackpotRule(drawn, TimeSpan.FromSeconds(-1), openBetsWinAtCrash: true));
        Assert.Throws<ArgumentNullException>(() => new AviatorVersion(null!, ClassicRules.Schedule, TestCurves.Hundred, jackpot: null));
        Assert.Null(new AviatorVersion(TestCurves.Damped, ClassicRules.Schedule, TestCurves.Damped.Cap, jackpot: null).Jackpot);
        Assert.Throws<ArgumentNullException>(() => new AviatorVersion(TestCurves.Damped, null!, TestCurves.Damped.Cap, jackpot: null));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AviatorVersion(TestCurves.Damped, ClassicRules.Schedule, RateCurve.Least, jackpot: null));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AviatorVersion(TestCurves.Damped, ClassicRules.Schedule, TestCurves.Damped.Cap + 1, jackpot: null));
    }

    /// <summary>The tests' constant caps are their curves' own.</summary>
    [Fact]
    public void The_tests_caps_are_their_curves()
    {
        Assert.Equal(TestCurves.Hundred, TestCurves.Damped.Cap);
        Assert.Equal(TestCurves.Classic, ClassicRules.Curve.Cap);
    }
}
