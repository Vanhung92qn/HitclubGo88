using Games.Aviator.Classic;

namespace Games.Aviator.Tests;

/// <summary>Classic's rules (the gen-B clients' plain plane): its curve is the client's own, and it has no jackpot.</summary>
public sealed class ClassicRulesTests
{
    /// <summary>
    /// The rate is floor(100 · calHeSo(ms)), the client's own function (Go88's T651/AviatorController.ts:645-647) run in Node over every
    /// millisecond of the flight. The points inside the flight are where that value sits just under a whole number, the nearest one in
    /// each tenth of the flight that has one: a speed off by one ten-millionth (0.0600001) crosses it. Then the flight's start, 10 s,
    /// and the last millisecond before the cap and the cap.
    /// </summary>
    [Theory]
    [InlineData(0, 100)]
    [InlineData(8_143, 162)]
    [InlineData(10_000, 182)]
    [InlineData(20_494, 341)]
    [InlineData(25_398, 458)]
    [InlineData(33_358, 739)]
    [InlineData(45_289, 1_513)]
    [InlineData(52_779, 2_372)]
    [InlineData(59_189, 3_485)]
    [InlineData(66_716, 5_475)]
    [InlineData(70_212, 6_753)]
    [InlineData(76_752, 9_999)]
    [InlineData(76_753, 10_000)]
    public void The_rate_is_the_gen_b_clients_calHeSo_rounded_down(long ms, int rate) => Assert.Equal(rate, ClassicRules.Curve.AtMs(ms));

    [Fact]
    public void It_reaches_the_cap_at_76_753_ms_and_finds_the_first_moment_of_every_rate()
    {
        Assert.Equal(76_753, ClassicRules.Curve.FullFlightMs);
        for (var rate = RateCurve.Least; rate <= RateCurve.Most; rate++)
        {
            var ms = ClassicRules.Curve.MsOf(rate);
            Assert.True(ClassicRules.Curve.AtMs(ms) >= rate, $"{rate}: reached late at {ms}");
            Assert.True(ms == 0 || ClassicRules.Curve.AtMs(ms - 1) < rate, $"{rate}: reached before {ms}");
        }
    }

    [Fact]
    public void Its_version_is_its_curve_and_no_jackpot()
    {
        Assert.Same(ClassicRules.Curve, ClassicRules.Version.Curve);
        Assert.Null(ClassicRules.Version.Jackpot);
    }
}
