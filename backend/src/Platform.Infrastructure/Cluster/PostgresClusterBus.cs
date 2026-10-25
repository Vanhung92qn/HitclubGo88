using System.Diagnostics.Metrics;
using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Cluster;
using Platform.Infrastructure.Hosting;

namespace Platform.Infrastructure.Cluster;

/// <summary>
/// <see cref="IClusterBus"/> on PostgreSQL LISTEN/NOTIFY (docs/THIET-KE-P4.md §4.4), channel <see cref="Channel"/>.
/// <list type="bullet">
/// <item><b>Send.</b> <see cref="Publish"/> only queues (bounded: a full queue drops, counted and logged once a while). One
///   loop per process packs what is queued into payloads (<see cref="ClusterEventCodec"/>) and sends each with
///   <c>SELECT pg_notify</c> on a pooled connection, in a transaction of its own — never inside a money transaction (a
///   NOTIFY takes a cluster-wide lock at COMMIT). A failed send is tried again a few times, spread; then dropped.
///   <see cref="PublishAsync"/> sends the same way at once, and throws instead of dropping.</item>
/// <item><b>Listen.</b> Once something subscribes, one connection holds <c>LISTEN</c>. Quiet for
///   <see cref="ListenerProbe"/>, it is asked a <c>SELECT 1</c>: a dead peer sends nothing, and only a question finds
///   out. Lost, it reconnects after a spread pause, and every (re)connection raises
///   <see cref="IClusterSubscriber.OnResyncedAsync"/>: what was sent meanwhile is lost, receivers reconcile.</item>
/// <item><b>Dispatch.</b> One loop hands events to the handlers, one at a time, in arrival order; a handler that throws is
///   logged and the others still run — whatever it throws, its own cancellation (a timeout of its own) included: only the
///   bus stopping ends the dispatch. A payload no handler can read is lost to all of them: a resync follows, as for a
///   payload dropped because the handlers fell behind.</item>
/// </list>
/// The three loops run until the bus stops. One that ends before — a fault no path here expected — fails the bus at once,
/// and with it the host (Docker starts it again): never a bus that quietly stopped delivering, found out only at shutdown
/// (<see cref="BackgroundLoops"/>).
/// </summary>
public sealed partial class PostgresClusterBus(NpgsqlDataSource dataSource, TimeProvider time, ILogger<PostgresClusterBus> logger, IMeterFactory meters)
    : BackgroundService, IClusterBus
{
    public const string Channel = "platform_events";

    /// <summary>The bus's meter (<see cref="ClusterBusMetrics"/>): reconnections, events dropped, payloads unreadable or lost on arrival.</summary>
    public const string MeterName = "Platform.Cluster";

    /// <summary>
    /// The listener's <c>application_name</c> in <c>pg_stat_activity</c>: an operator — or the e2e harness's bus-outage
    /// hook (V7, docs/VAN-HANH.md) — finds and kills it alone. Its connection's own, from its start: the listener holds one
    /// outside the pool (<see cref="ListenerConnection"/>).
    /// </summary>
    public const string ListenerName = "platform-bus-listener";

    /// <summary>Events waiting to be sent. Far above any burst a sign-in storm makes: a full queue means the database is gone.</summary>
    public const int QueueCapacity = 4096;

    /// <summary>Payloads received and not yet handed out.</summary>
    public const int IncomingCapacity = 10_000;

    private const int SendAttempts = 3;
    private const int MaxEventsPerSend = 256;

    public static readonly TimeSpan ListenerProbe = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan[] ReconnectPauses =
        [TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)];

    private readonly Channel<ClusterEvent> _outgoing = System.Threading.Channels.Channel.CreateBounded<ClusterEvent>(
        new BoundedChannelOptions(QueueCapacity) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });

    // A null payload: the listener (re)connected.
    private readonly Channel<string?> _incoming = System.Threading.Channels.Channel.CreateBounded<string?>(
        new BoundedChannelOptions(IncomingCapacity) { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait });

    private readonly ClusterBusMetrics _metrics = new(meters);
    private readonly TaskCompletionSource _subscribed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _handlersLock = new();
    private IClusterSubscriber[] _handlers = [];

    // Each counted after its meter reading (review P4.6 round 4): a test waiting for one to move then reads the meter, and
    // found it not yet moved now and then.
    private long _dropped;
    private long _queueFull;
    private long _sent;
    private long _connections;
    private long _unreadable;
    private long _overflowed;
    private int _incomingLost;

    /// <summary>
    /// Events dropped before they were sent — the queue full, or not sent after every attempt — as their receivers count
    /// them (a long login.ended once per piece). Before review P4.6 round 2 a failed payload counted 1 for up to 256 events.
    /// </summary>
    public long Dropped => Interlocked.Read(ref _dropped);

    /// <summary>Payloads sent.</summary>
    public long Sent => Interlocked.Read(ref _sent);

    /// <summary>Times the listener connected (1 after the first LISTEN).</summary>
    public long Connections => Interlocked.Read(ref _connections);

    /// <summary>Payloads received that this build cannot read.</summary>
    public long Unreadable => Interlocked.Read(ref _unreadable);

    /// <summary>Payloads received and dropped because the handlers fell behind.</summary>
    public long Overflowed => Interlocked.Read(ref _overflowed);

    /// <summary>The meter of this bus's numbers.</summary>
    internal Meter Meter => _metrics.Meter;

    public void Publish(ClusterEvent clusterEvent)
    {
        ArgumentNullException.ThrowIfNull(clusterEvent);
        var events = ClusterEventCodec.Check(clusterEvent);
        if (!_outgoing.Writer.TryWrite(clusterEvent))
        {
            _metrics.DroppedQueueFull(events);
            Interlocked.Add(ref _dropped, events);
            // Counted apart from the payloads failed sends drop: one of those must not silence this line, in the api the only
            // sign that kicks are being lost.
            if (Interlocked.Increment(ref _queueFull) % 1000 == 1)
            {
                Log.QueueFull(logger, Interlocked.Read(ref _queueFull));
            }
        }
    }

    public async Task PublishAsync(IReadOnlyList<ClusterEvent> events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        foreach (var clusterEvent in events)
        {
            ClusterEventCodec.Check(clusterEvent);
        }

        foreach (var payload in ClusterEventCodec.Pack(events))
        {
            await using var notify = dataSource.CreateCommand("SELECT pg_notify($1, $2)");
            notify.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = Channel });
            notify.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = payload.Text });
            await notify.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            Interlocked.Increment(ref _sent);
        }
    }

    public IDisposable Subscribe(IClusterSubscriber handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        lock (_handlersLock)
        {
            _handlers = [.. _handlers, handler];
        }

        _subscribed.TrySetResult();
        return new Subscription(this, handler);
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        BackgroundLoops.SuperviseAsync("the cluster bus", stoppingToken, SendLoopAsync(stoppingToken), ListenLoopAsync(stoppingToken), DispatchLoopAsync(stoppingToken));

    private async Task SendLoopAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (await _outgoing.Reader.WaitToReadAsync(stoppingToken).ConfigureAwait(false))
            {
                var batch = new List<ClusterEvent>();
                while (batch.Count < MaxEventsPerSend && _outgoing.Reader.TryRead(out var next))
                {
                    batch.Add(next);
                }

                foreach (var payload in ClusterEventCodec.Pack(batch))
                {
                    await SendAsync(payload, stoppingToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping: what is still queued is lost — receivers reconcile.
        }
    }

    private async Task SendAsync(ClusterEventCodec.Payload payload, CancellationToken stoppingToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var notify = dataSource.CreateCommand("SELECT pg_notify($1, $2)");
                notify.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = Channel });
                notify.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = payload.Text });
                await notify.ExecuteNonQueryAsync(stoppingToken).ConfigureAwait(false);
                Interlocked.Increment(ref _sent);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                if (attempt == SendAttempts)
                {
                    _metrics.DroppedSendFailed(payload.Events);
                    Interlocked.Add(ref _dropped, payload.Events);
                    Log.SendFailed(logger, attempt, ex);
                    return;
                }

                await Task.Delay(Spread(TimeSpan.FromMilliseconds(200 * attempt)), time, stoppingToken).ConfigureAwait(false);
            }
        }
    }

    private async Task ListenLoopAsync(CancellationToken stoppingToken)
    {
        try
        {
            await _subscribed.Task.WaitAsync(stoppingToken).ConfigureAwait(false);
            for (var failures = 0; ; failures++)
            {
                NpgsqlConnection? connection = null;
                try
                {
                    connection = ListenerConnection();
                    connection.Notification += OnNotification;
                    await connection.OpenAsync(stoppingToken).ConfigureAwait(false);
                    await using (var listen = new NpgsqlCommand("LISTEN " + Channel, connection))
                    {
                        await listen.ExecuteNonQueryAsync(stoppingToken).ConfigureAwait(false);
                    }

                    failures = -1;
                    _metrics.Connected();
                    Interlocked.Increment(ref _connections);
                    Log.Listening(logger, Channel);
                    // After LISTEN: an event sent from now on arrives; one sent before may be lost — reconcile.
                    Deliver(null);
                    while (true)
                    {
                        if (!await connection.WaitAsync(ListenerProbe, stoppingToken).ConfigureAwait(false))
                        {
                            await using var probe = new NpgsqlCommand("SELECT 1", connection) { CommandTimeout = (int)ProbeTimeout.TotalSeconds };
                            await probe.ExecuteScalarAsync(stoppingToken).ConfigureAwait(false);
                        }
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    Log.ListenerLost(logger, ex);
                }
                finally
                {
                    if (connection is not null)
                    {
                        connection.Notification -= OnNotification;
                        await connection.DisposeAsync().ConfigureAwait(false);
                    }
                }

                await Task.Delay(Spread(ReconnectPauses[Math.Min(Math.Max(failures, 0), ReconnectPauses.Length - 1)]), time, stoppingToken)
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping.
        }
    }

    /// <summary>
    /// The listener's own connection: the pool's settings and credentials, outside the pool, named <see cref="ListenerName"/>
    /// from its start. Lost or stopped, it is closed. A pooled one went back to the pool still listening and still named —
    /// the pool's reset waits for the connection's next use — when a probe timed out on a connection that was not broken:
    /// the bus-outage hook then killed it along with the new listener, its next borrower failed once, and it was sent every
    /// payload, read by nobody (review P4.6 round 2).
    /// </summary>
    internal NpgsqlConnection ListenerConnection()
    {
        // The data source's connection string leaves the password out; CloneWith keeps the credentials.
        using var pooled = dataSource.CreateConnection();
        var settings = new NpgsqlConnectionStringBuilder(pooled.ConnectionString) { Pooling = false, ApplicationName = ListenerName };
        return pooled.CloneWith(settings.ConnectionString);
    }

    private void OnNotification(object sender, NpgsqlNotificationEventArgs notification)
    {
        if (notification.Channel == Channel)
        {
            Deliver(notification.Payload);
        }
    }

    /// <summary>Queues a payload (or a resync, null) for the handlers. Full: dropped — and a resync is owed.</summary>
    private void Deliver(string? payload)
    {
        if (!_incoming.Writer.TryWrite(payload))
        {
            _metrics.Overflowed();
            Interlocked.Increment(ref _overflowed);
            Interlocked.Exchange(ref _incomingLost, 1);
        }
    }

    private async Task DispatchLoopAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var payload in _incoming.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
            {
                if (Interlocked.Exchange(ref _incomingLost, 0) == 1)
                {
                    Log.IncomingLost(logger);
                    await ToHandlersAsync(handler => handler.OnResyncedAsync(stoppingToken), stoppingToken).ConfigureAwait(false);
                }

                if (payload is null)
                {
                    await ToHandlersAsync(handler => handler.OnResyncedAsync(stoppingToken), stoppingToken).ConfigureAwait(false);
                }
                else if (ClusterEventCodec.TryUnpack(payload, out var events, out var problem))
                {
                    foreach (var clusterEvent in events)
                    {
                        await ToHandlersAsync(handler => handler.OnEventAsync(clusterEvent, stoppingToken), stoppingToken).ConfigureAwait(false);
                    }
                }
                else
                {
                    // Up to 256 events, the readable ones of it included, lost to every handler here: as lost, reconcile.
                    _metrics.Unreadable();
                    Interlocked.Increment(ref _unreadable);
                    Log.Unreadable(logger, problem ?? "unknown");
                    await ToHandlersAsync(handler => handler.OnResyncedAsync(stoppingToken), stoppingToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping.
        }
    }

    private async Task ToHandlersAsync(Func<IClusterSubscriber, Task> call, CancellationToken stoppingToken)
    {
        IClusterSubscriber[] handlers;
        lock (_handlersLock)
        {
            handlers = _handlers;
        }

        foreach (var handler in handlers)
        {
            try
            {
                await call(handler).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                // A handler's own cancellation — its timeout — is its failure like any other: before, it escaped and ended
                // the dispatch for good, in silence (review P4.6 round 1).
                Log.HandlerFailed(logger, handler.GetType().Name, ex);
            }
        }
    }

    private void Unsubscribe(IClusterSubscriber handler)
    {
        lock (_handlersLock)
        {
            _handlers = [.. _handlers.Where(h => !ReferenceEquals(h, handler))];
        }
    }

    /// <summary>×[0.5; 1.5): processes that lost the database together do not come back together.</summary>
    private static TimeSpan Spread(TimeSpan nominal) => nominal * (0.5 + Random.Shared.NextDouble());

    private sealed class Subscription(PostgresClusterBus bus, IClusterSubscriber handler) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                bus.Unsubscribe(handler);
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Cluster bus listening on {Channel}")]
        public static partial void Listening(ILogger logger, string channel);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Cluster bus listener lost; reconnecting (receivers reconcile meanwhile)")]
        public static partial void ListenerLost(ILogger logger, Exception exception);

        // Publish calls refused, not events: Dropped and cluster.bus.dropped count those as receivers would (review P4.6 round 3).
        [LoggerMessage(Level = LogLevel.Warning, Message = "Cluster bus queue full: {Refused} publishes refused so far (receivers reconcile)")]
        public static partial void QueueFull(ILogger logger, long refused);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Cluster bus could not send a payload after {Attempts} attempts; dropped (receivers reconcile)")]
        public static partial void SendFailed(ILogger logger, int attempts, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Cluster bus received more than its handlers keep up with; some events were dropped, a resync follows")]
        public static partial void IncomingLost(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Cluster bus received a payload it cannot read ({Problem}); skipped, a resync follows")]
        public static partial void Unreadable(ILogger logger, string problem);

        [LoggerMessage(Level = LogLevel.Error, Message = "Cluster bus handler {Handler} failed")]
        public static partial void HandlerFailed(ILogger logger, string handler, Exception exception);
    }
}
