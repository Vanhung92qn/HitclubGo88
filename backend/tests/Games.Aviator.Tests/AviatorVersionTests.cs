using Games.Aviator.SunPhung;

namespace Games.Aviator.Tests;

/// <summary>A version's rules as the family's store takes them (<see cref="AviatorVersion"/>), and Sun Phung's.</summary>
public sealed class AviatorVersionTests
{
    /// <summary>
    /// Sun Phung's jackpot crash is its feathers' own (<see cref="SunPhungJackpotFlight.Crash"/>) on every popping sky of the golden
    /// record (the same seeded source, the same draws), raised above what was drawn wherever the feathers need it.
    /// </summary>
    [Fact]
    public void Sun_phungs_jackpot_crash_is_its_feathers_own_on_the_golden_records_popping_skies()
    {
        var crash = SunPhungRules.Version.Jackpot!.Crash;
        var random = new Random(5062);
        var raised = 0;
        for (var sky = 0; sky < 2_000; sky++)
        {
            var seed = random.NextInt64(long.MinValue, long.MaxValue);
            var script = SunPhungFlightScript.Of(seed, jackpot: true);
            foreach (var drawn in new[] { RateCurve.Least, 150, 500, 2_000, Caps.SunPhung })
            {
                var expected = SunPhungJackpotFlight.Crash(drawn, script);
                Assert.Equal(expected, crash(drawn, seed));
                raised += expected > drawn ? 1 : 0;
            }
        }

        Assert.True(raised > 0, "No sky raised its crash: the comparison saw nothing to tell the two apart.");
        Assert.Same(SunPhungRules.Curve, SunPhungRules.Version.Curve);
    }

    [Fact]
    public void A_jackpot_has_a_crash_and_a_rest_and_a_version_a_curve()
    {
        JackpotCrash drawn = (crashRate, _) => crashRate;
        Assert.Throws<ArgumentNullException>(() => new AviatorJackpotRule(null!, TimeSpan.FromSeconds(1), openBetsWinAtCrash: true));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AviatorJackpotRule(drawn, TimeSpan.Zero, openBetsWinAtCrash: true));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AviatorJackpotRule(drawn, TimeSpan.FromSeconds(-1), openBetsWinAtCrash: true));
        Assert.Throws<ArgumentNullException>(() => new AviatorVersion(null!, RoundSchedule.Default, Caps.SunPhung, jackpot: null));
        Assert.Null(new AviatorVersion(SunPhungRules.Curve, RoundSchedule.Default, SunPhungRules.Curve.Cap, jackpot: null).Jackpot);
        Assert.Throws<ArgumentNullException>(() => new AviatorVersion(SunPhungRules.Curve, null!, SunPhungRules.Curve.Cap, jackpot: null));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AviatorVersion(SunPhungRules.Curve, RoundSchedule.Default, RateCurve.Least, jackpot: null));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AviatorVersion(SunPhungRules.Curve, RoundSchedule.Default, SunPhungRules.Curve.Cap + 1, jackpot: null));
    }

    /// <summary>
    /// 🔴 Sun Phung keeps every number it had before the versions had their own (the lead's question 1: "Sunwin giữ ×100 từng byte"): its cap
    /// ×100, an ordinary round flying to it, the client's schedule (8 s, 3 s, 1 s, 3 s), its jackpot's 7 s and its open bets won at the crash (J6).
    /// </summary>
    [Fact]
    public void Sun_phung_keeps_its_cap_its_schedule_and_its_jackpot()
    {
        var version = SunPhungRules.Version;
        Assert.Equal((10_000, 10_000), (version.Curve.Cap, version.OrdinaryCeiling));
        Assert.Same(RoundSchedule.Default, version.Schedule);
        Assert.Equal(
            (TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)),
            (version.Schedule.Betting, version.Schedule.TakeOff, version.Schedule.CrashToEnd, version.Schedule.Rest));
        Assert.Equal(TimeSpan.FromSeconds(7), version.Jackpot!.Rest);
        Assert.True(version.Jackpot.OpenBetsWinAtCrash);
        Assert.Equal(10_000, version.OrdinaryCrash(10_000));
        Assert.Same(version, AviatorVersions.Of(AviatorVersions.SunPhungGameId));
    }

    /// <summary>The tests' constant caps are the versions' own.</summary>
    [Fact]
    public void The_tests_caps_are_the_versions()
    {
        Assert.Equal(Caps.SunPhung, SunPhungRules.Curve.Cap);
        Assert.Equal(Caps.Classic, Classic.ClassicRules.Curve.Cap);
    }
}
