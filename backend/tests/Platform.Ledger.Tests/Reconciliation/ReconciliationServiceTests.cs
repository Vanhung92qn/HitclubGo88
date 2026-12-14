using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Outbox;
using static Platform.Ledger.Tests.Outbox.OutboxTestSupport;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>The reconciliation job when the database is out of reach. No database needed.</summary>
public sealed class ReconciliationServiceTests
{
    // Real time the job is given to show a run it should not make: a run that cannot reach the database fails within
    // Timeout=1 (one second), and is logged at once.
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(3);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Run_that_cannot_reach_the_database_is_logged_as_an_error_every_interval()
    {
        // Nothing listens on port 1: every run fails to connect.
        await using var dataSource = Unreachable();
        var reconciler = ReconcilerOf(dataSource);
        var options = new ReconciliationOptions { Interval = TimeSpan.FromMilliseconds(100), FirstRunDelay = TimeSpan.Zero };
        var log = new RecordingLogger<ReconciliationService>();

        using (var service = new ReconciliationService(reconciler, Options.Create(options), TimeProvider.System, log))
        {
            await service.StartAsync(Ct);
            await EventuallyAsync(() => log.Records.Count >= 2, "two failed runs", TimeSpan.FromSeconds(20));
            await service.StopAsync(Ct);
        }

        // Each failed run is an error carrying its cause, and the job kept going after the first one.
        Assert.All(log.Records, r => Assert.Equal(LogLevel.Error, r.Level));
        Assert.All(log.Records, r => Assert.NotNull(r.Exception));
    }

    /// <summary>
    /// The first run waits <see cref="ReconciliationOptions.FirstRunDelay"/> after the start, on the injected clock — a deploy's
    /// probe reads the games' status from the database right after the rollout. Every run fails at once (nothing listens on
    /// port 1), and the job logs it: that is how a run is seen.
    /// </summary>
    [Fact]
    public async Task The_first_run_waits_its_delay_after_the_start()
    {
        await using var dataSource = Unreachable();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 0, 0, 0, TimeSpan.Zero));
        var options = new ReconciliationOptions { Interval = TimeSpan.FromMinutes(5), FirstRunDelay = TimeSpan.FromMinutes(2) };
        var log = new RunLog(clock, TimeSpan.Zero);

        using (var service = new ReconciliationService(ReconcilerOf(dataSource), Options.Create(options), clock, log))
        {
            await service.StartAsync(Ct);
            await Task.Delay(Settle, Ct);
            Assert.Empty(log.Runs);

            clock.Advance(options.FirstRunDelay - TimeSpan.FromTicks(1));
            await Task.Delay(Settle, Ct);
            Assert.Empty(log.Runs);

            clock.Advance(TimeSpan.FromTicks(1));
            await EventuallyAsync(() => log.Runs.Count == 1, "the first run, its delay passed", TimeSpan.FromSeconds(20));
            await service.StopAsync(Ct);
        }
    }

    /// <summary>
    /// The pause counts from the END of a run: a run longer than the interval is followed by the whole interval, not by the next
    /// run at once. A PeriodicTimer counted from the start — runs of 250–450 s against 300 on production went back to back, and a
    /// run was always open on the database (2026-12-14). The first run "takes" two intervals: the clock moves on while it is logged.
    /// </summary>
    [Fact]
    public async Task A_run_longer_than_the_interval_is_followed_by_the_whole_interval()
    {
        await using var dataSource = Unreachable();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 0, 0, 0, TimeSpan.Zero));
        var options = new ReconciliationOptions { Interval = TimeSpan.FromMinutes(5), FirstRunDelay = TimeSpan.Zero };
        var log = new RunLog(clock, firstRunTakes: 2 * options.Interval);

        using (var service = new ReconciliationService(ReconcilerOf(dataSource), Options.Create(options), clock, log))
        {
            await service.StartAsync(Ct);
            await EventuallyAsync(() => log.Runs.Count == 1, "the first run", TimeSpan.FromSeconds(20));
            await Task.Delay(Settle, Ct);
            Assert.Single(log.Runs);

            clock.Advance(options.Interval - TimeSpan.FromTicks(1));
            await Task.Delay(Settle, Ct);
            Assert.Single(log.Runs);

            clock.Advance(TimeSpan.FromTicks(1));
            await EventuallyAsync(() => log.Runs.Count == 2, "the second run, the interval passed since the first ended", TimeSpan.FromSeconds(20));
            await service.StopAsync(Ct);
        }

        Assert.Equal(options.Interval, log.Runs[1] - log.Runs[0]);
    }

    private static NpgsqlDataSource Unreachable() => NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Timeout=1;Pooling=false");

    private static LedgerReconciler ReconcilerOf(NpgsqlDataSource dataSource) => new(
        dataSource,
        new OutboxMonitor(dataSource),
        Options.Create(new ReconciliationOptions()),
        new RecordingLogger<LedgerReconciler>());

    /// <summary>
    /// The job's log, one line a failed run: when, on the fake clock, each run ENDED. The first one "takes"
    /// <paramref name="firstRunTakes"/>: the clock moves that far while it is logged, before the job's pause begins.
    /// </summary>
    private sealed class RunLog(FakeTimeProvider clock, TimeSpan firstRunTakes) : ILogger<ReconciliationService>
    {
        private readonly ConcurrentQueue<DateTimeOffset> _runs = new();

        public IReadOnlyList<DateTimeOffset> Runs => [.. _runs];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (_runs.IsEmpty && firstRunTakes > TimeSpan.Zero)
            {
                clock.Advance(firstRunTakes);
            }

            _runs.Enqueue(clock.GetUtcNow());
        }
    }
}
