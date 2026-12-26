using System.Diagnostics.Metrics;

namespace Platform.GameHost.Games.NumberGame;

/// <summary>
/// Number Game 609's numbers as .NET meters, beside Tài Xỉu's under the same meter: the windows' transitions, the lease, the bets and the
/// pages' sockets. Tags are few and bounded — a kind, an outcome — never a player, a socket, a table or a round.
/// </summary>
internal sealed class NumberGameMetrics : IDisposable
{
    private readonly Counter<long> _transitions;
    private readonly Counter<long> _lease;
    private readonly Counter<long> _bets;
    private readonly Counter<long> _answered;

    public NumberGameMetrics(IMeterFactory meters)
        : this(meters?.Create(TaiXiu.TaiXiuMetrics.MeterName) ?? throw new ArgumentNullException(nameof(meters)))
    {
    }

    private NumberGameMetrics(Meter meter)
    {
        Meter = meter;
        _transitions = meter.CreateCounter<long>("numbergame609.round.transitions", description: "Number Game 609 round and window transitions this host's driver made, by kind (steer: an admin lever chose the ball)");
        _lease = meter.CreateCounter<long>("numbergame609.lease", description: "Number Game 609's lease acquired, lost, lapsed, offered, handed over, or taken, by this host");
        _bets = meter.CreateCounter<long>("numbergame609.bets", description: "Number Game 609 bets answered, by outcome");
        _answered = meter.CreateCounter<long>("numbergame609.answered", description: "Number Game 609 socket frames this host answered, by command");
    }

    public Meter Meter { get; }

    /// <summary>For parts built without a host (tests): numbers nobody reads, shared.</summary>
    public static NumberGameMetrics Unread { get; } = new(new Meter(TaiXiu.TaiXiuMetrics.MeterName));

    public void Transition(string kind) => _transitions.Add(1, new KeyValuePair<string, object?>("kind", kind));

    public void Lease(string what) => _lease.Add(1, new KeyValuePair<string, object?>("what", what));

    public void Bet(string outcome) => _bets.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void Answered(string command) => _answered.Add(1, new KeyValuePair<string, object?>("command", command));

    public void Dispose() => Meter.Dispose();
}
