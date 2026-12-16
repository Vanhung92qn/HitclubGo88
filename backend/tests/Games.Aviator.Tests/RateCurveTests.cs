using Games.Aviator.Classic;
using Games.Aviator.SunPhung;

namespace Games.Aviator.Tests;

/// <summary>The server's curve climbs with the client's own (AviatorHelper.ts:15-18), in whole hundredths.</summary>
public sealed class RateCurveTests
{
    [Theory] // floor(100 × exp(0.058 × (1 − 0.0001 t) × t)), worked outside .NET from the client's formula.
    [InlineData(0, 100)]
    [InlineData(172, 101)]
    [InlineData(1_000, 105)]
    [InlineData(5_000, 133)]
    [InlineData(7_000, 150)]
    [InlineData(11_965, 199)]
    [InlineData(11_970, 200)]
    [InlineData(19_000, 300)]
    [InlineData(39_860, 1_000)]
    [InlineData(60_000, 3_178)]
    [InlineData(80_000, 9_977)]
    [InlineData(80_040, 9_999)]
    public void The_rate_is_the_clients_curve_rounded_down(long ms, int rate) => Assert.Equal(rate, SunPhungRules.Curve.AtMs(ms));

    [Fact]
    public void The_rate_never_falls_and_stops_at_the_cap()
    {
        var before = RateCurve.Least;
        for (long ms = 0; ms <= SunPhungRules.Curve.FullFlightMs + 1_000; ms++)
        {
            var rate = SunPhungRules.Curve.AtMs(ms);
            Assert.True(rate >= before, $"{ms}: {rate} after {before}");
            before = rate;
        }

        Assert.Equal(Caps.SunPhung, before);
        Assert.Equal(RateCurve.Least, SunPhungRules.Curve.AtMs(-5));
        Assert.InRange(SunPhungRules.Curve.FullFlightMs, 80_000, 80_100);
    }

    [Fact]
    public void Each_rate_has_its_first_millisecond()
    {
        for (var rate = RateCurve.Least; rate <= Caps.SunPhung; rate++)
        {
            var ms = SunPhungRules.Curve.MsOf(rate);
            Assert.True(SunPhungRules.Curve.AtMs(ms) >= rate, $"{rate}: reached late at {ms}");
            Assert.True(ms == 0 || SunPhungRules.Curve.AtMs(ms - 1) < rate, $"{rate}: reached before {ms}");
        }
    }

    [Fact]
    public void A_rate_outside_the_curve_has_no_time()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SunPhungRules.Curve.MsOf(99));
        Assert.Throws<ArgumentOutOfRangeException>(() => SunPhungRules.Curve.MsOf(10_001));
    }

    /// <summary>A curve is its two numbers and nothing of another version's: Classic's undamped e^(0.06 s), worked outside .NET, climbs on its own table.</summary>
    [Fact]
    public void A_curve_climbs_on_its_own_two_numbers()
    {
        var undamped = ClassicRules.Curve;

        Assert.Equal((0.06, 0.0), (undamped.Speed, undamped.Damping));
        Assert.Equal(182, undamped.AtMs(10_000));
        Assert.Equal(178, SunPhungRules.Curve.AtMs(10_000));
        Assert.Equal(126_682, undamped.FullFlightMs);
        Assert.Equal(76_753, undamped.MsOf(10_000));
        Assert.Equal((10_000, 200_000), (SunPhungRules.Curve.Cap, undamped.Cap));
        Assert.Equal((0.058, 0.0001), (SunPhungRules.Curve.Speed, SunPhungRules.Curve.Damping));
    }

    /// <summary>
    /// A curve that turns down before the cap (here at 50 s, at 4.26) is refused where it turns: MsOf searches a table that never falls. One
    /// that takes past ten minutes to reach the cap is refused too, not built.
    /// </summary>
    [Fact]
    public void A_curve_that_does_not_climb_to_the_cap_is_refused()
    {
        Assert.Contains("falls back", Assert.Throws<ArgumentException>(() => new RateCurve(0.058, 0.01, Caps.SunPhung)).Message, StringComparison.Ordinal);
        Assert.Contains("does not reach the cap", Assert.Throws<ArgumentException>(() => new RateCurve(1e-9, 0, Caps.SunPhung)).Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentOutOfRangeException>(() => new RateCurve(0, 0, Caps.SunPhung));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RateCurve(-0.058, 0, Caps.SunPhung));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RateCurve(double.NaN, 0, Caps.SunPhung));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RateCurve(double.PositiveInfinity, 0, Caps.SunPhung));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RateCurve(0.058, -0.0001, Caps.SunPhung));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RateCurve(0.058, double.NaN, Caps.SunPhung));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RateCurve(0.058, 0, RateCurve.Least));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RateCurve(0.058, 0, RateCurve.Ceiling + 1));
    }
}
