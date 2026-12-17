namespace Games.Aviator.Tests;

/// <summary>The crash point: exact odds, in whole numbers, and every way of cashing out returning the same.</summary>
public sealed class CrashPointTests
{
    [Theory]
    [InlineData(0L, 100)]
    [InlineData(CrashPoint.Draws - 1, TestCurves.Hundred)]
    public void The_ends_of_the_draw_stay_on_the_curve(long draw, int rate) => Assert.Equal(rate, CrashPoint.FromDraw(draw, CrashPoint.DefaultEdgeBp, TestCurves.Hundred));

    [Theory]
    [InlineData(101)]
    [InlineData(150)]
    [InlineData(200)]
    [InlineData(1_000)]
    [InlineData(5_000)]
    [InlineData(9_999)]
    [InlineData(10_000)]
    public void The_chance_of_reaching_a_target_is_exactly_one_minus_the_edge_over_the_target(int target)
    {
        // Not a simulation: the first draw that reaches the target, found by bisection over all 2^52.
        var (below, above) = (-1L, CrashPoint.Draws - 1);
        while (above - below > 1)
        {
            var middle = below + ((above - below) / 2);
            if (CrashPoint.FromDraw(middle, CrashPoint.DefaultEdgeBp, TestCurves.Hundred) >= target)
            {
                above = middle;
            }
            else
            {
                below = middle;
            }
        }

        var chance = (double)(CrashPoint.Draws - above) / CrashPoint.Draws;
        var expected = (1 - (CrashPoint.DefaultEdgeBp / 10_000.0)) * RateCurve.Least / target;
        Assert.Equal(expected, chance, 1e-12);
    }

    [Fact]
    public void A_million_rounds_return_one_minus_the_edge_at_any_target()
    {
        const int Rounds = 1_000_000;
        int[] targets = [101, 150, 200, 500, 1_000, 5_000];
        var hits = new long[targets.Length];
        var source = new Seeded(506);
        long instant = 0;
        for (var round = 0; round < Rounds; round++)
        {
            var crash = CrashPoint.Draw(source, CrashPoint.DefaultEdgeBp, TestCurves.Hundred);
            Assert.InRange(crash, RateCurve.Least, TestCurves.Hundred);
            instant += crash == RateCurve.Least ? 1 : 0;
            for (var t = 0; t < targets.Length; t++)
            {
                hits[t] += Payout.AutoWins(targets[t], crash) ? 1 : 0;
            }
        }

        Assert.InRange(instant / (double)Rounds, 0.0385, 0.0405);
        for (var t = 0; t < targets.Length; t++)
        {
            var returned = hits[t] * (targets[t] / 100.0) / Rounds;
            Assert.InRange(returned, 0.96, 0.98);
        }
    }

    [Fact]
    public void A_draw_is_two_draws_of_26_bits()
    {
        Assert.Equal(CrashPoint.FromDraw(0, CrashPoint.DefaultEdgeBp, TestCurves.Hundred), CrashPoint.Draw(new Scripted(0, 0), CrashPoint.DefaultEdgeBp, TestCurves.Hundred));
        Assert.Equal(CrashPoint.FromDraw((1L << 26) + 5, CrashPoint.DefaultEdgeBp, TestCurves.Hundred), CrashPoint.Draw(new Scripted(1, 5), CrashPoint.DefaultEdgeBp, TestCurves.Hundred));
        Assert.Equal(TestCurves.Hundred, CrashPoint.Draw(new Scripted((1 << 26) - 1, (1 << 26) - 1), CrashPoint.DefaultEdgeBp, TestCurves.Hundred));
    }

    [Fact]
    public void An_edge_outside_its_range_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CrashPoint.FromDraw(0, -1, TestCurves.Hundred));
        Assert.Throws<ArgumentOutOfRangeException>(() => CrashPoint.FromDraw(0, 10_000, TestCurves.Hundred));
        Assert.Throws<ArgumentOutOfRangeException>(() => CrashPoint.FromDraw(CrashPoint.Draws, CrashPoint.DefaultEdgeBp, TestCurves.Hundred));
    }
}
