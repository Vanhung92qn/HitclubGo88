using Microsoft.Extensions.Configuration;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Tests;

/// <summary>The gateway's settings: production values when absent, and a host refuses to start on a bad one.</summary>
public sealed class RealtimeOptionsTests
{
    [Fact]
    public void Without_a_setting_the_production_limit_of_120_openings_a_minute_applies()
    {
        var options = RealtimeOptions.FromConfiguration(Configuration(null));

        // Pinned by hand: the number the contract states (docs/HOP-DONG-DANG-NHAP.md §4.1).
        Assert.Equal(120, options.OpeningsPerMinute);
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("100000", 100_000)]
    [InlineData("1000000", 1_000_000)]
    public void A_setting_within_bounds_is_taken(string text, int expected) =>
        Assert.Equal(expected, RealtimeOptions.FromConfiguration(Configuration(text)).OpeningsPerMinute);

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("1000001")]
    [InlineData("12.5")]
    [InlineData(" 120")]
    [InlineData("1e3")]
    [InlineData("unlimited")]
    public void A_setting_out_of_bounds_or_not_a_whole_number_stops_the_host(string text)
    {
        var error = Assert.Throws<InvalidOperationException>(() => RealtimeOptions.FromConfiguration(Configuration(text)));

        Assert.Contains(RealtimeOptions.OpeningsPerMinuteKey, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_a_setting_an_address_has_a_bucket_of_1000_openings_refilled_by_120_a_minute()
    {
        // Review P4.6 round 5 (A5-1): a reconnection wave of 500 players behind one address at once; page loads at 120 a
        // minute, as before.
        var bucket = RealtimeEndpoints.OpeningsBucket(RealtimeOptions.FromConfiguration(Configuration(null)));

        Assert.Equal(1_000, bucket.TokenLimit);
        Assert.Equal(120, bucket.TokensPerPeriod);
        Assert.Equal(TimeSpan.FromMinutes(1), bucket.ReplenishmentPeriod);
        Assert.Equal(0, bucket.QueueLimit);
        Assert.True(bucket.AutoReplenishment);
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("1000000", 1_000_000)]
    public void A_burst_setting_within_bounds_is_taken(string text, int expected) =>
        Assert.Equal(expected, RealtimeOptions.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [RealtimeOptions.OpeningsBurstKey] = text }).Build()).OpeningsBurst);

    [Theory]
    [InlineData("0")]
    [InlineData("1000001")]
    [InlineData("many")]
    public void A_burst_setting_out_of_bounds_stops_the_host(string text)
    {
        var error = Assert.Throws<InvalidOperationException>(() => RealtimeOptions.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [RealtimeOptions.OpeningsBurstKey] = text }).Build()));

        Assert.Contains(RealtimeOptions.OpeningsBurstKey, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_a_setting_a_metrics_line_is_written_every_60_s() =>
        Assert.Equal(TimeSpan.FromSeconds(60), RealtimeOptions.FromConfiguration(MetricsSetting(null)).MetricsLogInterval);

    [Theory]
    [InlineData("1", 1)]
    [InlineData("5", 5)]
    [InlineData("3600", 3600)]
    public void A_metrics_interval_within_bounds_is_taken(string text, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), RealtimeOptions.FromConfiguration(MetricsSetting(text)).MetricsLogInterval);

    [Fact]
    public void A_metrics_interval_of_0_switches_the_line_off() =>
        Assert.Null(RealtimeOptions.FromConfiguration(MetricsSetting("0")).MetricsLogInterval);

    [Theory]
    [InlineData("")]
    [InlineData("-1")]
    [InlineData("3601")]
    [InlineData("1.5")]
    [InlineData("off")]
    public void A_metrics_interval_out_of_bounds_or_not_a_whole_number_stops_the_host(string text)
    {
        var error = Assert.Throws<InvalidOperationException>(() => RealtimeOptions.FromConfiguration(MetricsSetting(text)));

        Assert.Contains(RealtimeOptions.MetricsLogSecondsKey, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_a_setting_the_logins_are_swept_every_30_s() =>
        // Pinned by hand: the interval the design states (docs/THIET-KE-P4.md §4.5.4, V5: a lock reaches its sockets in 30 s).
        Assert.Equal(TimeSpan.FromSeconds(30), RealtimeOptions.FromConfiguration(SweepSetting(null)).SweepInterval);

    [Theory]
    [InlineData("1", 1)]
    [InlineData("300", 300)]
    public void A_sweep_interval_within_bounds_is_taken(string text, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), RealtimeOptions.FromConfiguration(SweepSetting(text)).SweepInterval);

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("301")]
    [InlineData("1.5")]
    [InlineData("fast")]
    public void A_sweep_interval_out_of_bounds_or_not_a_whole_number_stops_the_host(string text)
    {
        var error = Assert.Throws<InvalidOperationException>(() => RealtimeOptions.FromConfiguration(SweepSetting(text)));

        Assert.Contains(RealtimeOptions.SweepSecondsKey, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_a_setting_a_host_serves_at_most_25000_sockets() =>
        // Pinned by hand: the cap the load runs of P4.5 set (docs/THIET-KE-P4.md §4.8, §12.2).
        Assert.Equal(25_000, RealtimeOptions.FromConfiguration(MaxSocketsSetting(null)).MaxSockets);

    [Theory]
    [InlineData("1", 1)]
    [InlineData("1000000", 1_000_000)]
    public void A_socket_cap_within_bounds_is_taken(string text, int expected) =>
        Assert.Equal(expected, RealtimeOptions.FromConfiguration(MaxSocketsSetting(text)).MaxSockets);

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1000001")]
    [InlineData("2.5")]
    [InlineData("unlimited")]
    public void A_socket_cap_out_of_bounds_or_not_a_whole_number_stops_the_host(string text)
    {
        var error = Assert.Throws<InvalidOperationException>(() => RealtimeOptions.FromConfiguration(MaxSocketsSetting(text)));

        Assert.Contains(RealtimeOptions.MaxSocketsKey, error.Message, StringComparison.Ordinal);
    }

    private static IConfiguration MaxSocketsSetting(string? sockets) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [RealtimeOptions.MaxSocketsKey] = sockets })
            .Build();

    private static IConfiguration Configuration(string? openingsPerMinute) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [RealtimeOptions.OpeningsPerMinuteKey] = openingsPerMinute })
            .Build();

    private static IConfiguration MetricsSetting(string? seconds) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [RealtimeOptions.MetricsLogSecondsKey] = seconds })
            .Build();

    private static IConfiguration SweepSetting(string? seconds) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [RealtimeOptions.SweepSecondsKey] = seconds })
            .Build();
}
