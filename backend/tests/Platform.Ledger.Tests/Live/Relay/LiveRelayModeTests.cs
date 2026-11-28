using Microsoft.Extensions.Configuration;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Relay;

namespace Platform.Ledger.Tests.Live.Relay;

/// <summary>
/// A worker's Live mode (docs/THIET-KE-NGUON-LIVE-CHUNG.md §11, the lead's Q-R5): production's configuration — no mode named — is Upstream as
/// it is today; a receiving server is Relay with every operator switch off; a configuration mixing the two is refused at the start. And the
/// clock check a receiver takes new Dealer rounds under (§8.4, the lead's (C)).
/// </summary>
public sealed class LiveRelayModeTests : IDisposable
{
    private readonly string _seed = Directory.CreateTempSubdirectory("live-relay-seed-").FullName;

    public void Dispose() => Directory.Delete(_seed, recursive: true);

    [Fact]
    public void Productions_configuration_names_no_mode_and_is_upstream_and_a_server_with_the_lane_off_is_off()
    {
        // The worker's Live keys of deploy/compose.yml with LIVE_ENABLED, LIVE_SUNWIN_ENABLED and LIVE_VIDEO_ENABLED true, its seed present.
        File.WriteAllText(Path.Combine(_seed, LiveSeedFile.FileName), "{}");
        var production = Bind(
            ("Enabled", "true"), ("Sunwin:Enabled", "true"), ("Video:Enabled", "true"), ("Volta:Classic:Enabled", "true"),
            ("Volta:Balance:Enabled", "true"), ("SeedDirectory", _seed), ("ProxyUrl", "socks5://live-gost:1080"));
        production.Validate();
        Assert.Equal(LiveMode.Upstream, production.EffectiveMode);

        var off = Bind(("Enabled", "false"), ("Sunwin:Enabled", "false"), ("Video:Enabled", "false"), ("SeedDirectory", _seed));
        off.Validate();
        Assert.Equal(LiveMode.Off, off.EffectiveMode);
    }

    [Fact]
    public void A_receiving_server_is_relay_with_every_operator_switch_off_and_no_seed()
    {
        var relay = Bind(Receiver());
        relay.Validate();
        Assert.Equal(LiveMode.Relay, relay.EffectiveMode);
        Assert.Equal("https://source.example", relay.Relay.Url);
    }

    [Theory]
    [InlineData("Enabled", "true")]
    [InlineData("Sunwin:Enabled", "true")]
    [InlineData("Video:Enabled", "true")]
    [InlineData("Relay:Url", "http://source.example")]
    [InlineData("Relay:Url", "https://source.example/?x=1")]
    [InlineData("Relay:Url", "https://user@source.example")]
    [InlineData("Relay:Key", "")]
    public void A_relay_with_an_operator_switch_on_or_its_source_unsound_is_refused(string key, string value)
    {
        var settings = Receiver().Where(s => s.Key != key).Append((key, value)).ToArray();
        Assert.Throws<InvalidOperationException>(() => Bind(settings).Validate());
    }

    [Fact]
    public void A_relay_beside_a_seed_and_a_mode_against_its_flags_are_refused()
    {
        // The relogin's seed beside a receiving server: an operator's account where none belongs.
        File.WriteAllText(Path.Combine(_seed, LiveSeedFile.FileName), "{}");
        Assert.Throws<InvalidOperationException>(() => Bind(Receiver()).Validate());

        Assert.Throws<InvalidOperationException>(() => Bind(("Mode", "Upstream"), ("Enabled", "false")).Validate());
        Assert.Throws<InvalidOperationException>(() => Bind(("Mode", "Off"), ("Enabled", "true"), ("SeedDirectory", _seed)).Validate());
        // The relay's settings under Upstream, and under no mode at all: a configuration half switched.
        Assert.Throws<InvalidOperationException>(
            () => Bind(("Enabled", "true"), ("SeedDirectory", _seed), ("Relay:Url", "https://source.example"), ("Relay:Key", "k")).Validate());
        Assert.Throws<InvalidOperationException>(() => Bind(("Relay:Url", "https://source.example"), ("Relay:Key", "k")).Validate());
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

    /// <summary>A receiving server's Live keys, as deploy/compose.relay.yml sets them over the worker's (the seed directory mounted empty).</summary>
    private (string Key, string Value)[] Receiver() =>
    [
        ("Mode", "Relay"), ("Enabled", "false"), ("Sunwin:Enabled", "false"), ("Video:Enabled", "false"),
        ("Volta:Classic:Enabled", "true"), ("Volta:Balance:Enabled", "true"), ("SeedDirectory", _seed), ("ProxyUrl", "socks5://live-gost:1080"),
        ("Relay:Url", "https://source.example"), ("Relay:Key", "lr_key"),
    ];

    private static LiveOptions Bind(params (string Key, string Value)[] settings) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(s => new KeyValuePair<string, string?>($"{LiveOptions.SectionName}:{s.Key}", s.Value)))
            .Build()
            .GetSection(LiveOptions.SectionName)
            .Get<LiveOptions>() ?? new LiveOptions();
}
