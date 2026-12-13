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
            foreach (var drawn in new[] { RateCurve.Least, 150, 500, 2_000, RateCurve.Most })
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
        Assert.Throws<ArgumentNullException>(() => new AviatorJackpotRule(null!, TimeSpan.FromSeconds(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AviatorJackpotRule(drawn, TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AviatorJackpotRule(drawn, TimeSpan.FromSeconds(-1)));
        Assert.Throws<ArgumentNullException>(() => new AviatorVersion(null!, jackpot: null));
        Assert.Null(new AviatorVersion(SunPhungRules.Curve, jackpot: null).Jackpot);
    }
}
