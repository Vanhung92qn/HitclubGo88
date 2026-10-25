using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Cluster;

namespace Platform.GameHost.Tests;

/// <summary>The metrics line on its own, started and driven by hand: no host work between its start and the test's.</summary>
public sealed class RealtimeMetricsLogTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Listening_and_the_clock_run_as_soon_as_the_service_has_started()
    {
        var clock = new FakeTimeProvider();
        await using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        using var metrics = new RealtimeMetrics(services.GetRequiredService<IMeterFactory>());
        using var gate = new DatabaseGate(metrics, clock);
        var options = RealtimeOptions.FromConfiguration(
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [RealtimeOptions.MetricsLogSecondsKey] = "1" }).Build());
        var logger = new LinesLogger();
        using var log = new RealtimeMetricsLog(options, metrics, gate, clock, logger);

        await log.StartAsync(Ct);
        // The very moment it has started: since .NET 10 ExecuteAsync runs later, on the thread pool — what is set up
        // there would miss this measurement, and this clock move.
        metrics.Admission(AdmissionOutcome.Accepted);
        clock.Advance(TimeSpan.FromSeconds(1));

        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            while (logger.Lines.IsEmpty)
            {
                await Task.Delay(10, timeout.Token);
            }
        }

        await log.StopAsync(Ct);
        var line = Assert.IsType<JsonObject>(JsonNode.Parse(logger.Lines.First()["Realtime metrics ".Length..]));
        Assert.Equal(1.0, line["seconds"]!.GetValue<double>());
        Assert.Equal(1, line["counts"]!["realtime.admissions|accepted"]!.GetValue<long>());
        // What tells a collection driven by allocation from one driven by survival (docs/THIET-KE-P4.md §12.1).
        var gc = Assert.IsType<JsonObject>(line["gc"]);
        Assert.True(gc["allocatedMb"]!.GetValue<double>() >= 0);
        Assert.True(gc["promotedLastMb"]!.GetValue<double>() >= 0);
        Assert.True(gc["heaps"]!.GetValue<long>() >= 1, "The runtime reports at least one heap.");
    }

    [Fact]
    public async Task The_line_carries_the_numbers_of_this_hosts_bus_never_another_hosts()
    {
        // Review P4.6 round 2 (F2): the bus's reconnections, told apart from its other resyncs, reach the load verdict
        // through this line. A process may run several hosts (tests do): each line has its own host's bus alone.
        var clock = new FakeTimeProvider();
        await using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        await using var otherHost = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var meters = services.GetRequiredService<IMeterFactory>();
        using var metrics = new RealtimeMetrics(meters);
        using var gate = new DatabaseGate(metrics, clock);
        var options = RealtimeOptions.FromConfiguration(
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [RealtimeOptions.MetricsLogSecondsKey] = "1" }).Build());
        var logger = new LinesLogger();
        using var log = new RealtimeMetricsLog(options, metrics, gate, clock, logger);
        await log.StartAsync(Ct);

        meters.Create(PostgresClusterBus.MeterName).CreateCounter<long>("cluster.bus.connections").Add(1);
        // Other names than this host's: the line keys numbers by name, and another bus's under the same name could hide
        // behind this one's — the check let either through, by chance (P5.4c: 2 runs in 3).
        otherHost.GetRequiredService<IMeterFactory>().Create(PostgresClusterBus.MeterName).CreateCounter<long>("cluster.bus.unreadable").Add(5);
        using (var noHost = new Meter(PostgresClusterBus.MeterName))
        {
            noHost.CreateCounter<long>("cluster.bus.resyncs").Add(7);
        }

        clock.Advance(TimeSpan.FromSeconds(1));
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            while (logger.Lines.IsEmpty)
            {
                await Task.Delay(10, timeout.Token);
            }
        }

        await log.StopAsync(Ct);
        var line = Assert.IsType<JsonObject>(JsonNode.Parse(logger.Lines.First()["Realtime metrics ".Length..]));
        Assert.Equal(1, line["counts"]!["cluster.bus.connections"]!.GetValue<long>());
        Assert.False(line["counts"]!.AsObject().ContainsKey("cluster.bus.unreadable"));
        Assert.False(line["counts"]!.AsObject().ContainsKey("cluster.bus.resyncs"));
    }

    /// <summary>Tài Xỉu's numbers (P5.4c) reach the same line — this host's alone, as its bus's.</summary>
    [Fact]
    public async Task The_line_carries_this_hosts_game_numbers_never_another_hosts()
    {
        var clock = new FakeTimeProvider();
        await using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        await using var otherHost = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var meters = services.GetRequiredService<IMeterFactory>();
        using var metrics = new RealtimeMetrics(meters);
        using var gate = new DatabaseGate(metrics, clock);
        var options = RealtimeOptions.FromConfiguration(
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [RealtimeOptions.MetricsLogSecondsKey] = "1" }).Build());
        var logger = new LinesLogger();
        using var log = new RealtimeMetricsLog(options, metrics, gate, clock, logger);
        await log.StartAsync(Ct);

        using var games = new TaiXiuMetrics(meters);
        using var otherGames = new TaiXiuMetrics(otherHost.GetRequiredService<IMeterFactory>());
        games.Bet(new BetPlacement(new Platform.Infrastructure.Games.TaiXiu.BetReceipt(1_000, 1_000, 1), null), TimeSpan.FromMilliseconds(3));
        // Another outcome, so its key cannot hide behind this host's: the line keys numbers by name, and two instruments
        // of one name would share a key.
        otherGames.Bet(BetPlacement.Busy, TimeSpan.FromMilliseconds(3));
        clock.Advance(TimeSpan.FromSeconds(1));
        await WaitForLinesAsync(logger, 1);

        await log.StopAsync(Ct);
        var line = Assert.IsType<JsonObject>(JsonNode.Parse(logger.Lines.First()["Realtime metrics ".Length..]));
        Assert.Equal(1, line["counts"]!["taixiu.bets|taken"]!.GetValue<long>());
        Assert.False(line["counts"]!.AsObject().ContainsKey("taixiu.bets|busy"));
        Assert.Equal(1, line["timings"]!["taixiu.bet.confirm"]!["count"]!.GetValue<long>());
    }

    [Fact]
    public async Task Every_line_carries_its_bus_counters_at_0_too_and_no_other_counter_that_did_not_move()
    {
        // Review P4.6 round 3: the verdicts' "every payload read" read 0 when the bus's numbers were in no line at all —
        // a counter at 0 was left out, and a quiet bus moves none.
        var clock = new FakeTimeProvider();
        await using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var meters = services.GetRequiredService<IMeterFactory>();
        using var metrics = new RealtimeMetrics(meters);
        using var gate = new DatabaseGate(metrics, clock);
        var options = RealtimeOptions.FromConfiguration(
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [RealtimeOptions.MetricsLogSecondsKey] = "1" }).Build());
        var logger = new LinesLogger();
        using var log = new RealtimeMetricsLog(options, metrics, gate, clock, logger);
        await log.StartAsync(Ct);

        var bus = meters.Create(PostgresClusterBus.MeterName);
        bus.CreateCounter<long>("cluster.bus.unreadable");
        var dropped = bus.CreateCounter<long>("cluster.bus.dropped");
        clock.Advance(TimeSpan.FromSeconds(1));
        await WaitForLinesAsync(logger, 1);
        dropped.Add(2, new KeyValuePair<string, object?>("reason", "send-failed"));
        clock.Advance(TimeSpan.FromSeconds(1));
        await WaitForLinesAsync(logger, 2);

        await log.StopAsync(Ct);
        var lines = logger.Lines.Select(l => Assert.IsType<JsonObject>(JsonNode.Parse(l["Realtime metrics ".Length..]))["counts"]!.AsObject()).ToList();
        Assert.Equal(0, lines[0]["cluster.bus.unreadable"]!.GetValue<long>());
        Assert.Equal(0, lines[1]["cluster.bus.unreadable"]!.GetValue<long>());
        // A counter by tag: its tags, never a bare key at 0 beside them.
        Assert.Equal(2, lines[1]["cluster.bus.dropped|send-failed"]!.GetValue<long>());
        Assert.False(lines[1].ContainsKey("cluster.bus.dropped"));
        // The gateway's own counters are as before: left out at 0.
        Assert.False(lines[0].ContainsKey("realtime.admissions|accepted"));
    }

    private static async Task WaitForLinesAsync(LinesLogger logger, int count)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (logger.Lines.Count < count)
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    private sealed class LinesLogger : ILogger<RealtimeMetricsLog>
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Enqueue(formatter(state, exception));
    }
}
