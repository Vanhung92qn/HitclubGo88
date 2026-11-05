using System.Diagnostics.Metrics;

namespace Platform.GameHost.Games.Keno;

/// <summary>
/// Keno's numbers as .NET meters, beside Tài Xỉu's under the same meter: the rounds' transitions and the lease, the side bets and the
/// ticket orders. Tags are few and bounded — a kind, an outcome — never a player, a socket or a round.
/// </summary>
internal sealed class KenoMetrics : IDisposable
{
    private readonly Counter<long> _transitions;
    private readonly Counter<long> _lease;
    private readonly Counter<long> _bets;
    private readonly Counter<long> _tickets;

    public KenoMetrics(IMeterFactory meters)
        : this(meters?.Create(TaiXiu.TaiXiuMetrics.MeterName) ?? throw new ArgumentNullException(nameof(meters)))
    {
    }

    private KenoMetrics(Meter meter)
    {
        Meter = meter;
        _transitions = meter.CreateCounter<long>("keno.round.transitions", description: "Keno round transitions this host's driver made, by kind (steer: an admin lever chose the balls)");
        _lease = meter.CreateCounter<long>("keno.lease", description: "Keno's lease acquired, lost, lapsed, offered, handed over, or taken, by this host");
        _bets = meter.CreateCounter<long>("keno.bets", description: "Keno side bet requests answered, by outcome");
        _tickets = meter.CreateCounter<long>("keno.tickets", description: "Keno ticket orders answered, by outcome");
    }

    public Meter Meter { get; }

    /// <summary>For drivers and writers built without a host (tests): numbers nobody reads, shared.</summary>
    public static KenoMetrics Unread { get; } = new(new Meter(TaiXiu.TaiXiuMetrics.MeterName));

    public void Transition(string kind) => _transitions.Add(1, new KeyValuePair<string, object?>("kind", kind));

    public void Lease(string what) => _lease.Add(1, new KeyValuePair<string, object?>("what", what));

    public void Bet(string outcome) => _bets.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void Ticket(string outcome) => _tickets.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void Dispose() => Meter.Dispose();
}
