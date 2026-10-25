using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Cluster;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Cluster;

/// <summary>
/// The bus on real PostgreSQL (docs/THIET-KE-P4.md §4.4; V7): an event one process publishes reaches the subscribers of
/// another, in order; a listener whose connection is killed comes back by itself and says so (resynced) so receivers
/// reconcile; a failing subscriber stops nobody; and publishing never throws, the database gone or not.
/// </summary>
public sealed class ClusterBusTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_event_published_by_one_process_reaches_the_subscriber_of_another_in_order()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var sender = await StartAsync(db.App);
        await using var receiver = await StartAsync(db.App);
        var subscriber = new RecordingSubscriber();
        using var subscription = receiver.Bus.Subscribe(subscriber);
        await subscriber.ResyncedAsync(1);

        sender.Bus.Publish(new LoginsEnded([1, 2], LoginEnd.Replaced));
        sender.Bus.Publish(new PlayerLocked(7));
        sender.Bus.Publish(new LoginsEnded([3], LoginEnd.SignedOut));

        var events = await subscriber.EventsAsync(3);
        Assert.Equal([1L, 2L], Assert.IsType<LoginsEnded>(events[0]).LoginIds);
        Assert.Equal(7, Assert.IsType<PlayerLocked>(events[1]).PlayerId);
        Assert.Equal(LoginEnd.SignedOut, Assert.IsType<LoginsEnded>(events[2]).Reason);
    }

    [Fact]
    public async Task A_listener_whose_connection_is_killed_reconnects_says_resynced_and_receives_again()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var sender = await StartAsync(db.App);
        await using var receiver = await StartAsync(db.App);
        using var readings = new MeterReadings(receiver.Bus.Meter);
        var subscriber = new RecordingSubscriber();
        using var subscription = receiver.Bus.Subscribe(subscriber);
        await subscriber.ResyncedAsync(1);

        // Every session of the runtime role in this database: the LISTEN connection among them (V7: pg_terminate_backend).
        await using (var kill = db.Admin.CreateCommand(
            "SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE datname = current_database() AND usename = 'platform_app'"))
        {
            Assert.True((long)(await kill.ExecuteScalarAsync(Ct))! >= 1);
        }

        await subscriber.ResyncedAsync(2);
        Assert.Equal(2, receiver.Bus.Connections);
        // What the load verdict counts as the bus coming back (review P4.6 round 2: it counted every resync).
        Assert.Equal(2, readings["cluster.bus.connections"]);
        sender.Bus.Publish(new PlayerLocked(9));
        Assert.Equal(9, Assert.IsType<PlayerLocked>(Assert.Single(await subscriber.EventsAsync(1))).PlayerId);
    }

    [Fact]
    public async Task The_listener_alone_is_found_by_its_name_and_killed_and_it_comes_back()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var sender = await StartAsync(db.App);
        await using var receiver = await StartAsync(db.App);
        var subscriber = new RecordingSubscriber();
        using var subscription = receiver.Bus.Subscribe(subscriber);
        await subscriber.ResyncedAsync(1);

        // What the e2e harness's bus-outage hook runs (V7): the listener, by its name — one session, nothing else.
        await using (var kill = db.Admin.CreateCommand(
            $"SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE datname = current_database() AND application_name = '{PostgresClusterBus.ListenerName}'"))
        {
            Assert.Equal(1L, (long)(await kill.ExecuteScalarAsync(Ct))!);
        }

        await subscriber.ResyncedAsync(2);
        sender.Bus.Publish(new PlayerLocked(11));
        Assert.Equal(11, Assert.IsType<PlayerLocked>(Assert.Single(await subscriber.EventsAsync(1))).PlayerId);
    }

    [Fact]
    public async Task A_listener_that_ends_leaves_no_session_behind_still_listening()
    {
        // Review P4.6 round 2: the listener held a pooled connection, back in the pool when it ended — lost to a probe that
        // timed out on a connection that was not broken, or stopped — still listening and still named until the pool pruned
        // it: the bus-outage hook killed it with the new listener, and it was sent every payload, read by nobody.
        await using var db = await fixture.CreateDatabaseAsync();
        var bus = await StartAsync(db.App);
        var subscriber = new RecordingSubscriber();
        using (bus.Bus.Subscribe(subscriber))
        {
            await subscriber.ResyncedAsync(1);
            Assert.Equal(1L, await ListenersAsync(db));
        }

        await bus.DisposeAsync();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(Patience);
        while (await ListenersAsync(db) != 0)
        {
            await Task.Delay(50, timeout.Token);
        }
    }

    [Fact]
    public async Task A_subscriber_that_throws_does_not_keep_the_event_from_the_others()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var bus = await StartAsync(db.App);
        var subscriber = new RecordingSubscriber();
        using var failing = bus.Bus.Subscribe(new FailingSubscriber());
        using var subscription = bus.Bus.Subscribe(subscriber);
        await subscriber.ResyncedAsync(1);

        bus.Bus.Publish(new PlayerLocked(5));

        Assert.Equal(5, Assert.IsType<PlayerLocked>(Assert.Single(await subscriber.EventsAsync(1))).PlayerId);
    }

    [Theory]
    [InlineData("cancelled")]
    [InlineData("timed-out")]
    public async Task A_subscriber_whose_own_cancellation_escapes_fails_alone_and_the_dispatch_goes_on(string kind)
    {
        // Review P4.6 round 1: a handler's own cancellation — a timeout of its own, not the bus stopping — escaped the
        // handlers' catch and ended the dispatch for good, in silence: no event, no resync after it, for any subscriber.
        await using var db = await fixture.CreateDatabaseAsync();
        await using var bus = await StartAsync(db.App);
        var subscriber = new RecordingSubscriber();
        using var failing = bus.Bus.Subscribe(new CancelledSubscriber(timedOut: kind == "timed-out"));
        using var subscription = bus.Bus.Subscribe(subscriber);
        await subscriber.ResyncedAsync(1);

        bus.Bus.Publish(new PlayerLocked(5));
        bus.Bus.Publish(new PlayerLocked(6));

        var events = await subscriber.EventsAsync(2);
        Assert.Equal([5, 6], events.Select(e => Assert.IsType<PlayerLocked>(e).PlayerId));
        Assert.False(bus.Bus.ExecuteTask!.IsCompleted, "the bus still runs");
    }

    [Fact]
    public async Task A_payload_no_handler_can_read_is_skipped_and_a_resync_follows()
    {
        // Its events, the readable ones packed with it included, are lost to every receiver here: as for a payload dropped,
        // the receivers reconcile (a stale lobby balance would otherwise wait for the player's own 310).
        await using var db = await fixture.CreateDatabaseAsync();
        await using var bus = await StartAsync(db.App);
        using var readings = new MeterReadings(bus.Bus.Meter);
        var subscriber = new RecordingSubscriber();
        using var subscription = bus.Bus.Subscribe(subscriber);
        await subscriber.ResyncedAsync(1);

        await using (var notify = db.Admin.CreateCommand($"SELECT pg_notify('{PostgresClusterBus.Channel}', '{{\"v\":2,\"e\":[]}}')"))
        {
            await notify.ExecuteNonQueryAsync(Ct);
        }

        await subscriber.ResyncedAsync(2);
        // Counted as what it is, not as a reconnection (review P4.6 round 2): every payload unreadable — a codec changed
        // under a gamehost still serving — showed nowhere, its resyncs kicking and pushing in time for every check.
        Assert.Equal(1, bus.Bus.Unreadable);
        Assert.Equal(1, readings["cluster.bus.unreadable"]);
        Assert.Equal(1, readings["cluster.bus.connections"]);
        bus.Bus.Publish(new PlayerLocked(8));
        Assert.Equal(8, Assert.IsType<PlayerLocked>(Assert.Single(await subscriber.EventsAsync(1))).PlayerId);
    }

    [Fact]
    public async Task Payloads_the_handlers_fall_behind_on_are_dropped_counted_and_followed_by_a_resync()
    {
        // Review P4.6 round 2 (F2): a resync for payloads dropped on arrival was told from a reconnection by nothing.
        await using var db = await fixture.CreateDatabaseAsync();
        await using var bus = await StartAsync(db.App);
        using var readings = new MeterReadings(bus.Bus.Meter, () => bus.Bus.Overflowed);
        var held = new HeldSubscriber();
        var subscriber = new RecordingSubscriber();
        using var first = bus.Bus.Subscribe(held);
        using var second = bus.Bus.Subscribe(subscriber);
        await subscriber.ResyncedAsync(1);

        // The handlers held at the first event; more payloads than the incoming queue holds arrive meanwhile.
        await using (var notify = db.Admin.CreateCommand(
            $$"""SELECT count(pg_notify('{{PostgresClusterBus.Channel}}', '{"v":1,"e":[{"t":"player.locked","p":' || g || '}]}')) FROM generate_series(1, {{PostgresClusterBus.IncomingCapacity + 100}}) g"""))
        {
            await notify.ExecuteNonQueryAsync(Ct);
        }

        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct))
        {
            timeout.CancelAfter(Patience);
            while (bus.Bus.Overflowed == 0)
            {
                await Task.Delay(20, timeout.Token);
            }
        }

        held.Release();
        await subscriber.ResyncedAsync(2);
        Assert.Equal(bus.Bus.Overflowed, readings["cluster.bus.overflowed"]);
        // The meter first, the public counter second (review P4.6 round 4, B4-3).
        Assert.Equal(0, readings.ProbedAtFirst("cluster.bus.overflowed"));
        Assert.Equal(1, readings["cluster.bus.connections"]);
    }

    [Fact]
    public void Events_a_full_queue_refuses_are_counted_as_their_receivers_count_them()
    {
        // Review P4.6 round 2 (F3): the queue counted events as published, a failed send its payloads — two units in one
        // number. Both now count what the receivers would have: a long login.ended once per piece.
        using var nowhere = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Username=nobody;Password=x;Timeout=2");
        using var bus = new PostgresClusterBus(nowhere, TimeProvider.System, NullLogger<PostgresClusterBus>.Instance, TestMeterFactory.Shared);
        using var readings = new MeterReadings(bus.Meter);
        // Not started: nothing drains the queue.
        for (var i = 0; i < PostgresClusterBus.QueueCapacity; i++)
        {
            bus.Publish(new PlayerLocked(i));
        }

        var refused = new LoginsEnded([.. Enumerable.Range(0, 3000).Select(i => long.MaxValue - i)], LoginEnd.Locked);
        bus.Publish(refused);

        var pieces = ClusterEventCodec.Check(refused);
        Assert.True(pieces > 1, "a login.ended of 3,000 ids travels in pieces");
        Assert.Equal(pieces, bus.Dropped);
        Assert.Equal(pieces, readings["cluster.bus.dropped|queue-full"]);
    }

    [Fact]
    public async Task Every_event_of_a_payload_the_database_refuses_is_counted()
    {
        // Review P4.6 round 2 (F3): a payload dropped counted 1 for the up to 256 events it carried.
        await using var nowhere = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Username=nobody;Password=x;Timeout=2");
        var bus = new PostgresClusterBus(nowhere, TimeProvider.System, NullLogger<PostgresClusterBus>.Instance, TestMeterFactory.Shared);
        using var readings = new MeterReadings(bus.Meter, () => bus.Dropped);
        // Queued before the bus starts: its send loop takes the three as one payload.
        bus.Publish(new PlayerLocked(1));
        bus.Publish(new PlayerLocked(2));
        bus.Publish(new PlayerLocked(3));
        await bus.StartAsync(Ct);
        await using var running = new RunningBus(bus);

        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct))
        {
            timeout.CancelAfter(Patience);
            while (bus.Dropped == 0)
            {
                await Task.Delay(50, timeout.Token);
            }
        }

        Assert.Equal(3, bus.Dropped);
        Assert.Equal(3, readings["cluster.bus.dropped|send-failed"]);
        Assert.Equal(0, bus.Sent);
        // Review P4.6 round 4 (B4-3): the meter first, the public counter second — waiting for Dropped to move then reading
        // the meter found it at 0 now and then.
        Assert.Equal(0, readings.ProbedAtFirst("cluster.bus.dropped|send-failed"));
    }

    [Fact]
    public async Task A_loop_that_fails_while_the_bus_runs_fails_the_bus_at_once()
    {
        // Every loop runs until the bus stops; one that fails before must not wait for shutdown to be seen. A logger that
        // throws stands for the fault no path expects.
        await using var db = await fixture.CreateDatabaseAsync();
        var logger = new LinesLogger(throwOn: "cannot read");
        var bus = new PostgresClusterBus(db.App, TimeProvider.System, logger, TestMeterFactory.Shared);
        await bus.StartAsync(Ct);
        try
        {
            var subscriber = new RecordingSubscriber();
            using var subscription = bus.Subscribe(subscriber);
            await subscriber.ResyncedAsync(1);

            await using (var notify = db.Admin.CreateCommand($"SELECT pg_notify('{PostgresClusterBus.Channel}', 'unreadable')"))
            {
                await notify.ExecuteNonQueryAsync(Ct);
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(Patience);
            await Assert.ThrowsAnyAsync<Exception>(() => bus.ExecuteTask!.WaitAsync(timeout.Token));
            Assert.True(bus.ExecuteTask!.IsFaulted, $"the bus is {bus.ExecuteTask.Status}, not failed");
        }
        finally
        {
            await bus.StopAsync(CancellationToken.None);
            bus.Dispose();
        }
    }

    [Fact]
    public async Task A_queue_full_after_a_failed_send_is_still_logged()
    {
        // The queue-full line is the api's only sign that kicks are being lost: a payload a failed send dropped before must
        // not silence it (both once shared one counter, logged at 1, 1001, …).
        await using var nowhere = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Username=nobody;Password=x;Timeout=2");
        var logger = new LinesLogger();
        var bus = new PostgresClusterBus(nowhere, TimeProvider.System, logger, TestMeterFactory.Shared);
        await bus.StartAsync(Ct);
        try
        {
            bus.Publish(new PlayerLocked(1));
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct))
            {
                timeout.CancelAfter(Patience);
                while (bus.Dropped == 0)
                {
                    await Task.Delay(50, timeout.Token);
                }
            }

            // Just past what the queue holds while the send loop is busy failing one batch (at most 256 events): fewer than a
            // thousand drops, so a counter shared with the failed send above never reaches its next logged value (1001).
            for (var i = 0; i < PostgresClusterBus.QueueCapacity + 300; i++)
            {
                bus.Publish(new PlayerLocked(i));
            }

            Assert.Contains(logger.Lines, line => line.Contains("queue full", StringComparison.Ordinal));
        }
        finally
        {
            await bus.StopAsync(CancellationToken.None);
            bus.Dispose();
        }
    }

    [Fact]
    public async Task Events_published_and_awaited_reach_the_subscriber_of_another_process_in_order()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var sender = await StartAsync(db.App);
        await using var receiver = await StartAsync(db.App);
        var subscriber = new RecordingSubscriber();
        using var subscription = receiver.Bus.Subscribe(subscriber);
        await subscriber.ResyncedAsync(1);

        await sender.Bus.PublishAsync(
            [new PlayerBalancesChanged(new PlayerBalances(9, 100, 3, 0, 1)), new LobbyTickerChanged(["Chào"]), new PlayerLocked(4)], Ct);

        var events = await subscriber.EventsAsync(3);
        Assert.Equal(new PlayerBalances(9, 100, 3, 0, 1), Assert.IsType<PlayerBalancesChanged>(events[0]).Balances);
        Assert.Equal(["Chào"], Assert.IsType<LobbyTickerChanged>(events[1]).Lines);
        Assert.Equal(4, Assert.IsType<PlayerLocked>(events[2]).PlayerId);
        Assert.Equal(1, sender.Bus.Sent);
    }

    [Fact]
    public async Task A_send_the_database_refuses_throws_to_the_caller_who_awaited_it()
    {
        // A port nothing listens on: the caller (an outbox consumer) must learn it, and keep its message pending.
        await using var nowhere = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Username=nobody;Password=x;Timeout=2");
        await using var bus = await StartAsync(nowhere);

        await Assert.ThrowsAnyAsync<NpgsqlException>(() => bus.Bus.PublishAsync([new PlayerLocked(1)], Ct));
        Assert.Equal(0, bus.Bus.Sent);
        Assert.Equal(0, bus.Bus.Dropped);
        // A ticker too long for a payload is the publisher's mistake, told before anything is sent.
        await Assert.ThrowsAsync<ArgumentException>(() => bus.Bus.PublishAsync([new LobbyTickerChanged([new string('x', 8_000)])], Ct));
        Assert.Throws<ArgumentException>(() => bus.Bus.Publish(new LobbyTickerChanged([new string('x', 8_000)])));
    }

    [Fact]
    public async Task Publishing_never_throws_and_a_payload_the_database_refuses_is_dropped_and_counted()
    {
        // A port nothing listens on: every send fails fast.
        await using var nowhere = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Username=nobody;Password=x;Timeout=2");
        await using var bus = await StartAsync(nowhere);

        bus.Bus.Publish(new PlayerLocked(1));

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(Patience);
        while (bus.Bus.Dropped == 0)
        {
            await Task.Delay(50, timeout.Token);
        }

        Assert.Equal(1, bus.Bus.Dropped);
        Assert.Equal(0, bus.Bus.Sent);
    }

    /// <summary>The sessions of this test's database named as the listener, idle or not.</summary>
    private static async Task<long> ListenersAsync(TestDatabase db)
    {
        await using var count = db.Admin.CreateCommand(
            $"SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND application_name = '{PostgresClusterBus.ListenerName}'");
        return (long)(await count.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<RunningBus> StartAsync(NpgsqlDataSource dataSource)
    {
        var bus = new PostgresClusterBus(dataSource, TimeProvider.System, NullLogger<PostgresClusterBus>.Instance, TestMeterFactory.Shared);
        await bus.StartAsync(Ct);
        return new RunningBus(bus);
    }

    private sealed class RunningBus(PostgresClusterBus bus) : IAsyncDisposable
    {
        public PostgresClusterBus Bus { get; } = bus;

        public async ValueTask DisposeAsync()
        {
            await Bus.StopAsync(CancellationToken.None);
            Bus.Dispose();
        }
    }

    private sealed class RecordingSubscriber : IClusterSubscriber
    {
        private readonly Channel<ClusterEvent> _events = Channel.CreateUnbounded<ClusterEvent>();
        private int _resynced;

        public Task OnEventAsync(ClusterEvent clusterEvent, CancellationToken cancellationToken) =>
            _events.Writer.WriteAsync(clusterEvent, cancellationToken).AsTask();

        public Task OnResyncedAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _resynced);
            return Task.CompletedTask;
        }

        public async Task ResyncedAsync(int times)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(Patience);
            while (Volatile.Read(ref _resynced) < times)
            {
                await Task.Delay(20, timeout.Token);
            }
        }

        public async Task<List<ClusterEvent>> EventsAsync(int count)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(Patience);
            var events = new List<ClusterEvent>();
            while (events.Count < count)
            {
                events.Add(await _events.Reader.ReadAsync(timeout.Token));
            }

            return events;
        }
    }

    /// <summary>Holds the dispatch at its first event until released: handlers that fell behind.</summary>
    private sealed class HeldSubscriber : IClusterSubscriber
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release() => _release.TrySetResult();

        public Task OnEventAsync(ClusterEvent clusterEvent, CancellationToken cancellationToken) => _release.Task.WaitAsync(cancellationToken);

        public Task OnResyncedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    /// <summary>A bus's numbers as its meter reports them, summed by instrument and tag values ("cluster.bus.dropped|send-failed").</summary>
    private sealed class MeterReadings : IDisposable
    {
        private readonly MeterListener _listener = new();
        private readonly ConcurrentDictionary<string, long> _totals = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, long> _probedAtFirst = new(StringComparer.Ordinal);

        /// <param name="probe">Read at each instrument's first reading — what a public counter said at that moment.</param>
        public MeterReadings(Meter meter, Func<long>? probe = null)
        {
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (ReferenceEquals(instrument.Meter, meter))
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            };
            _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            {
                var key = string.Join('|', new[] { instrument.Name }.Concat(tags.ToArray().Select(tag => tag.Value?.ToString())));
                if (probe is not null)
                {
                    _probedAtFirst.TryAdd(key, probe());
                }

                _totals.AddOrUpdate(key, value, (_, total) => total + value);
            });
            _listener.Start();
        }

        public long this[string key] => _totals.GetValueOrDefault(key);

        /// <summary>What the probe said when <paramref name="key"/> was first read, or -1.</summary>
        public long ProbedAtFirst(string key) => _probedAtFirst.GetValueOrDefault(key, -1);

        public void Dispose() => _listener.Dispose();
    }

    /// <summary>Throws its own cancellation from every event: plainly, or as a timeout of its own would (TaskCanceledException).</summary>
    private sealed class CancelledSubscriber(bool timedOut) : IClusterSubscriber
    {
        public async Task OnEventAsync(ClusterEvent clusterEvent, CancellationToken cancellationToken)
        {
            if (!timedOut)
            {
                throw new OperationCanceledException("a subscriber's own cancellation");
            }

            using var budget = new CancellationTokenSource(TimeSpan.FromMilliseconds(1));
            await Task.Delay(TimeSpan.FromSeconds(30), budget.Token);
        }

        public Task OnResyncedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    /// <summary>Keeps every line logged; throws while logging a line that contains <c>throwOn</c>.</summary>
    private sealed class LinesLogger(string? throwOn = null) : ILogger<PostgresClusterBus>
    {
        private readonly ConcurrentQueue<string> _lines = new();

        public IReadOnlyCollection<string> Lines => [.. _lines];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var line = formatter(state, exception);
            _lines.Enqueue(line);
            if (throwOn is not null && line.Contains(throwOn, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("a fault no path of the bus expects");
            }
        }
    }

    private sealed class FailingSubscriber : IClusterSubscriber
    {
        public Task OnEventAsync(ClusterEvent clusterEvent, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("a subscriber that fails");

        public Task OnResyncedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
