using Microsoft.Extensions.Configuration;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Relay;

namespace Platform.Ledger.Tests.Live.Relay;

/// <summary>
/// A worker's Live mode (docs/THIET-KE-NGUON-LIVE-CHUNG.md §11, the lead's Q-R5): a configuration that names no mode is Off, whatever operator
/// keys it still carries — a server of this line reads no operator; a receiving server is Relay; a relay half set, or a mode this line has
/// not got, is refused at the start. And the clock check a receiver takes new Dealer rounds under (§8.4, the lead's (C)).
/// </summary>
public sealed class LiveRelayModeTests
{
    [Fact]
    public void A_configuration_that_names_no_mode_is_off_whatever_operator_keys_it_carries()
    {
        // The worker's Live keys of deploy/compose.yml with LIVE_ENABLED, LIVE_SUNWIN_ENABLED and LIVE_VIDEO_ENABLED true: read by nothing.
        var production = Bind(
            ("Enabled", "true"), ("Sunwin:Enabled", "true"), ("Video:Enabled", "true"), ("Volta:Classic:Enabled", "true"),
            ("Volta:Balance:Enabled", "true"), ("SeedDirectory", "/seed"), ("ProxyUrl", "socks5://live-gost:1080"));
        production.Validate();
        Assert.Equal(LiveMode.Off, production.EffectiveMode);
        Assert.Equal(LiveMode.Off, Bind(("Mode", "Off")).EffectiveMode);
    }

    [Fact]
    public void A_receiving_server_is_relay_whatever_operator_keys_it_carries()
    {
        var relay = Bind(Receiver());
        relay.Validate();
        Assert.Equal(LiveMode.Relay, relay.EffectiveMode);
        Assert.Equal("https://source.example", relay.Relay.Url);
    }

    [Theory]
    [InlineData("Relay:Url", "http://source.example")]
    [InlineData("Relay:Url", "https://source.example/?x=1")]
    [InlineData("Relay:Url", "https://user@source.example")]
    [InlineData("Relay:Key", "")]
    public void A_relay_whose_source_is_unsound_is_refused(string key, string value)
    {
        var settings = Receiver().Where(s => s.Key != key).Append((key, value)).ToArray();
        Assert.Throws<InvalidOperationException>(() => Bind(settings).Validate());
    }

    [Fact]
    public void A_relay_half_set_and_a_mode_this_line_has_not_got_are_refused()
    {
        // The relay's settings under Off, and under no mode at all: a configuration half switched.
        Assert.Throws<InvalidOperationException>(() => Bind(("Mode", "Off"), ("Relay:Url", "https://source.example"), ("Relay:Key", "k")).Validate());
        Assert.Throws<InvalidOperationException>(() => Bind(("Relay:Url", "https://source.example"), ("Relay:Key", "k")).Validate());
        // An operator's own feed is no mode of this line: the binding fails, the worker stops at its start.
        Assert.Throws<InvalidOperationException>(() => Bind(("Mode", "Upstream")));
    }

    [Fact]
    public void The_clock_check_takes_the_sources_wait_off_the_round_trip_and_halves_the_rest()
    {
        var sent = new DateTimeOffset(2026, 11, 29, 9, 0, 0, TimeSpan.Zero);

        // A long poll of 20 s and a 200 ms trip: the source answered 100 ms after the call reached it, after its wait.
        Assert.Equal(TimeSpan.Zero, LiveRelayClock.SkewOf(sent, sent.AddMilliseconds(20_200), sent.AddMilliseconds(20_100), 20_000));
        // The receiver's clock 3 s slow: the source's reads 3 s ahead.
        Assert.Equal(TimeSpan.FromSeconds(3), LiveRelayClock.SkewOf(sent, sent.AddMilliseconds(400), sent.AddMilliseconds(3_200), 0));
        Assert.Equal(TimeSpan.FromSeconds(-2), LiveRelayClock.SkewOf(sent, sent.AddMilliseconds(400), sent.AddMilliseconds(-1_800), 0));
        // No measure: a trip longer than the most, a wait longer than the trip, a wait below nothing.
        Assert.Null(LiveRelayClock.SkewOf(sent, sent.AddMilliseconds(2_500), sent, 0));
        Assert.Null(LiveRelayClock.SkewOf(sent, sent.AddMilliseconds(1_000), sent, 1_500));
        Assert.Null(LiveRelayClock.SkewOf(sent, sent.AddMilliseconds(100), sent, -1));
    }

    [Fact]
    public void No_new_round_before_a_measure_nor_while_the_clocks_are_more_than_a_second_apart()
    {
        var sent = new DateTimeOffset(2026, 11, 29, 9, 0, 0, TimeSpan.Zero);
        var clock = new LiveRelayClock();
        Assert.False(clock.NewRoundsAllowed);

        clock.Measure(sent, sent.AddMilliseconds(200), sent.AddMilliseconds(1_100), 0);
        Assert.True(clock.NewRoundsAllowed);
        clock.Measure(sent, sent.AddMilliseconds(200), sent.AddMilliseconds(1_101), 0);
        Assert.False(clock.NewRoundsAllowed);
        // A read too coarse to tell leaves the last measure standing.
        clock.Measure(sent, sent.AddSeconds(5), sent.AddSeconds(2), 0);
        Assert.Equal(TimeSpan.FromMilliseconds(1_001), clock.Skew);
        clock.Measure(sent, sent.AddMilliseconds(200), sent.AddMilliseconds(100), 0);
        Assert.True(clock.NewRoundsAllowed);
    }

    /// <summary>A receiving server's Live keys, as deploy/compose.relay.yml sets them over the worker's.</summary>
    private static (string Key, string Value)[] Receiver() =>
    [
        ("Mode", "Relay"), ("Enabled", "false"), ("Sunwin:Enabled", "false"), ("Video:Enabled", "false"),
        ("Volta:Classic:Enabled", "true"), ("Volta:Balance:Enabled", "true"), ("SeedDirectory", "/seed"), ("ProxyUrl", "socks5://live-gost:1080"),
        ("Relay:Url", "https://source.example"), ("Relay:Key", "lr_key"),
    ];

    private static LiveOptions Bind(params (string Key, string Value)[] settings) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(s => new KeyValuePair<string, string?>($"{LiveOptions.SectionName}:{s.Key}", s.Value)))
            .Build()
            .GetSection(LiveOptions.SectionName)
            .Get<LiveOptions>() ?? new LiveOptions();
}
