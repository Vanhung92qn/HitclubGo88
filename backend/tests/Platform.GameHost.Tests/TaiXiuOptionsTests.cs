using Microsoft.Extensions.Configuration;
using Platform.GameHost.Games.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// What a host takes for Tài Xỉu's round times (docs/THIET-KE-P5.md §4.3): a paying time must outlast the settlement.
/// The next round opens the paying time after the close and only once this one is settled; a paying time not longer than
/// the settle delay would end, on the client's countdown, before the round it counts down to can open.
/// </summary>
public sealed class TaiXiuOptionsTests
{
    [Fact]
    public void The_production_paying_time_outlasts_the_settlement()
    {
        var options = TaiXiuOptions.FromConfiguration(Configured(null));

        Assert.Equal(TimeSpan.FromSeconds(15), options.Round.Paying);
        Assert.True(options.Round.Paying > RoundDriver.SettleDelay);
    }

    /// <summary>The settlement comes 9 s after the close: 10 s is the shortest paying time a host starts with.</summary>
    [Theory]
    [InlineData(7)]
    [InlineData(9)]
    public void A_paying_time_the_settlement_would_outlast_stops_the_host_at_startup(int seconds)
    {
        Assert.True(TimeSpan.FromSeconds(seconds) <= RoundDriver.SettleDelay, "the case is a paying time the settlement outlasts");

        var refused = Assert.Throws<InvalidOperationException>(() => TaiXiuOptions.FromConfiguration(Configured(seconds)));

        Assert.Contains(TaiXiuOptions.PayingSecondsKey, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_shortest_paying_time_is_the_first_whole_second_past_the_settlement()
    {
        var options = TaiXiuOptions.FromConfiguration(Configured(10));

        Assert.Equal(TimeSpan.FromSeconds(10), options.Round.Paying);
        Assert.True(options.Round.Paying > RoundDriver.SettleDelay);
        Assert.True(options.Round.Paying - TimeSpan.FromSeconds(1) <= RoundDriver.SettleDelay);
    }

    private static IConfiguration Configured(int? payingSeconds) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(payingSeconds is { } seconds
                ? new Dictionary<string, string?> { [TaiXiuOptions.PayingSecondsKey] = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture) }
                : [])
            .Build();
}
