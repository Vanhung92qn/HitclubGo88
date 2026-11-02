using System.Diagnostics.Metrics;

namespace Platform.GameHost.Games.Roulette;

/// <summary>
/// Roulette's numbers as .NET meters, beside Tài Xỉu's under the same meter: the rounds' transitions and the lease, and the
/// bets. Tags are few and bounded — a kind, an outcome — never a player, a socket or a round.
/// </summary>
internal sealed class RouletteMetrics : IDisposable
{
    private readonly Counter<long> _transitions;
    private readonly Counter<long> _lease;
    private readonly Counter<long> _bets;
    private readonly Counter<long> _cancels;

    public RouletteMetrics(IMeterFactory meters)
        : this(meters?.Create(TaiXiu.TaiXiuMetrics.MeterName) ?? throw new ArgumentNullException(nameof(meters)))
    {
    }

    private RouletteMetrics(Meter meter)
    {
        Meter = meter;
        _transitions = meter.CreateCounter<long>("roulette.round.transitions", description: "Roulette round transitions this host's driver made, by kind (steer: an admin lever chose the number)");
        _lease = meter.CreateCounter<long>("roulette.lease", description: "Roulette's lease acquired, lost, lapsed, offered, handed over, or taken, by this host");
        _bets = meter.CreateCounter<long>("roulette.bets", description: "Roulette betting requests answered, by outcome");
        _cancels = meter.CreateCounter<long>("roulette.cancels", description: "Roulette cancels answered, by outcome");
    }

    public Meter Meter { get; }

    /// <summary>For drivers and writers built without a host (tests): numbers nobody reads, shared.</summary>
    public static RouletteMetrics Unread { get; } = new(new Meter(TaiXiu.TaiXiuMetrics.MeterName));

    public void Transition(string kind) => _transitions.Add(1, new KeyValuePair<string, object?>("kind", kind));

    public void Lease(string what) => _lease.Add(1, new KeyValuePair<string, object?>("what", what));

    public void Bet(string outcome) => _bets.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void Cancel(string outcome) => _cancels.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void Dispose() => Meter.Dispose();
}
