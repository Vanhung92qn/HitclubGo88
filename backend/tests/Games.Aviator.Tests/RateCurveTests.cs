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
    public void The_rate_is_the_clients_curve_rounded_down(long ms, int rate) => Assert.Equal(rate, RateCurve.AtMs(ms));

    [Fact]
    public void The_rate_never_falls_and_stops_at_the_cap()
    {
        var before = RateCurve.Least;
        for (long ms = 0; ms <= RateCurve.FullFlightMs + 1_000; ms++)
        {
            var rate = RateCurve.AtMs(ms);
            Assert.True(rate >= before, $"{ms}: {rate} after {before}");
            before = rate;
        }

        Assert.Equal(RateCurve.Most, before);
        Assert.Equal(RateCurve.Least, RateCurve.AtMs(-5));
        Assert.InRange(RateCurve.FullFlightMs, 80_000, 80_100);
    }

    [Fact]
    public void Each_rate_has_its_first_millisecond()
    {
        for (var rate = RateCurve.Least; rate <= RateCurve.Most; rate++)
        {
            var ms = RateCurve.MsOf(rate);
            Assert.True(RateCurve.AtMs(ms) >= rate, $"{rate}: reached late at {ms}");
            Assert.True(ms == 0 || RateCurve.AtMs(ms - 1) < rate, $"{rate}: reached before {ms}");
        }
    }

    [Fact]
    public void A_rate_outside_the_curve_has_no_time()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RateCurve.MsOf(99));
        Assert.Throws<ArgumentOutOfRangeException>(() => RateCurve.MsOf(10_001));
    }
}
