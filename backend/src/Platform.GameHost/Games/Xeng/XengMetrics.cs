using System.Diagnostics.Metrics;

namespace Platform.GameHost.Games.Xeng;

/// <summary>
/// Xèng's numbers as .NET meters, beside Tài Xỉu's under the same meter: the rounds' transitions and the lease, and the bets. Tags
/// are few and bounded — a kind, an outcome — never a player, a socket or a round.
/// </summary>
internal sealed class XengMetrics : IDisposable
{
    private readonly Counter<long> _transitions;
    private readonly Counter<long> _lease;
    private readonly Counter<long> _bets;

    public XengMetrics(IMeterFactory meters)
        : this(meters?.Create(TaiXiu.TaiXiuMetrics.MeterName) ?? throw new ArgumentNullException(nameof(meters)))
    {
    }

    private XengMetrics(Meter meter)
    {
        Meter = meter;
        _transitions = meter.CreateCounter<long>("xeng.round.transitions", description: "Xeng round transitions this host's driver made, by kind (steer: an admin lever chose the result)");
        _lease = meter.CreateCounter<long>("xeng.lease", description: "Xeng's lease acquired, lost, lapsed, offered, handed over, or taken, by this host");
        _bets = meter.CreateCounter<long>("xeng.bets", description: "Xeng betting requests answered, by outcome");
    }

    public Meter Meter { get; }

    /// <summary>For drivers and writers built without a host (tests): numbers nobody reads, shared.</summary>
    public static XengMetrics Unread { get; } = new(new Meter(TaiXiu.TaiXiuMetrics.MeterName));

    public void Transition(string kind) => _transitions.Add(1, new KeyValuePair<string, object?>("kind", kind));

    public void Lease(string what) => _lease.Add(1, new KeyValuePair<string, object?>("what", what));

    public void Bet(string outcome) => _bets.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void Dispose() => Meter.Dispose();
}
