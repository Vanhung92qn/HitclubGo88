using Platform.Infrastructure.Diagnostics;

namespace Platform.GameHost.Tests;

/// <summary>Latency figures of the load generator and the metrics line: within 2 % above the truth, never above the real maximum.</summary>
public sealed class LatencyHistogramTests
{
    [Fact]
    public void Percentiles_are_at_most_two_percent_above_the_true_value_and_the_maximum_is_exact()
    {
        var histogram = new LatencyHistogram();
        for (var ms = 1; ms <= 1000; ms++)
        {
            histogram.Record(TimeSpan.FromMilliseconds(ms));
        }

        Assert.Equal(1000, histogram.Count);
        AssertWithinTwoPercentAbove(500, histogram.Percentile(0.5));
        AssertWithinTwoPercentAbove(990, histogram.Percentile(0.99));
        AssertWithinTwoPercentAbove(999, histogram.Percentile(0.999));
        Assert.Equal(TimeSpan.FromMilliseconds(1000), histogram.Max);
        Assert.Equal(TimeSpan.FromMilliseconds(1000), histogram.Percentile(1));
    }

    [Fact]
    public void Samples_below_the_first_bucket_and_beyond_the_last_are_kept()
    {
        var histogram = new LatencyHistogram();
        histogram.Record(TimeSpan.FromTicks(10));
        histogram.Record(TimeSpan.FromSeconds(100));

        Assert.True(histogram.Percentile(0.5) <= TimeSpan.FromMicroseconds(10));
        // Beyond the last bucket's ~76 s, the maximum stands for the sample.
        Assert.Equal(TimeSpan.FromSeconds(100), histogram.Percentile(1));
    }

    [Fact]
    public void An_empty_histogram_reports_nothing()
    {
        var histogram = new LatencyHistogram();

        Assert.Null(histogram.Percentile(0.99));
        Assert.Null(histogram.Max);
    }

    private static void AssertWithinTwoPercentAbove(double trueMilliseconds, TimeSpan? reported)
    {
        Assert.NotNull(reported);
        Assert.InRange(reported.Value.TotalMilliseconds, trueMilliseconds, trueMilliseconds * 1.02);
    }
}
