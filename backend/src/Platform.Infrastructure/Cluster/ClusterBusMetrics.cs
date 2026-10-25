using System.Diagnostics.Metrics;

namespace Platform.Infrastructure.Cluster;

/// <summary>
/// The cluster bus's numbers as .NET meters (<see cref="PostgresClusterBus.MeterName"/>), in every host that runs a bus —
/// the api, the worker, the gamehost: the gamehost's metrics line carries them (RealtimeMetricsLog), a collector all of
/// them later (P7). Events are counted as their receivers count them: a login.ended split over payloads counts once per
/// piece. A resync has three causes, each counted apart: the listener (re)connected, a payload could not be read, payloads
/// were dropped because the handlers fell behind (review P4.6 round 2: one counter of resyncs read as reconnects).
/// </summary>
internal sealed class ClusterBusMetrics
{
    private static readonly KeyValuePair<string, object?> QueueFull = new("reason", "queue-full");
    private static readonly KeyValuePair<string, object?> SendFailed = new("reason", "send-failed");

    private readonly Counter<long> _connections;
    private readonly Counter<long> _dropped;
    private readonly Counter<long> _unreadable;
    private readonly Counter<long> _overflowed;

    public ClusterBusMetrics(IMeterFactory meters)
    {
        ArgumentNullException.ThrowIfNull(meters);
        Meter = meters.Create(PostgresClusterBus.MeterName);
        _connections = Meter.CreateCounter<long>("cluster.bus.connections", description: "Times the listener connected: its first LISTEN, then each reconnection");
        _dropped = Meter.CreateCounter<long>("cluster.bus.dropped", description: "Events dropped before they were sent, by reason (queue-full, send-failed)");
        _unreadable = Meter.CreateCounter<long>("cluster.bus.unreadable", description: "Payloads received that this build cannot read, each followed by a resync");
        _overflowed = Meter.CreateCounter<long>(
            "cluster.bus.overflowed", description: "Payloads received and dropped because the handlers fell behind, a resync following");
    }

    public Meter Meter { get; }

    public void Connected() => _connections.Add(1);

    public void DroppedQueueFull(int events) => _dropped.Add(events, QueueFull);

    public void DroppedSendFailed(int events) => _dropped.Add(events, SendFailed);

    public void Unreadable() => _unreadable.Add(1);

    public void Overflowed() => _overflowed.Add(1);
}
