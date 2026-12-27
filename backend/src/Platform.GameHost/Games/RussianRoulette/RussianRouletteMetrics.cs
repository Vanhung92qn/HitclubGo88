using System.Diagnostics.Metrics;

namespace Platform.GameHost.Games.RussianRoulette;

/// <summary>
/// Russian Roulette 611's numbers as .NET meters, beside Tài Xỉu's under the same meter: the rounds' transitions, the lease, the bets and the minigame
/// zones told. Tags are few and bounded — a kind, an outcome — never a player, a socket or a round.
/// </summary>
internal sealed class RussianRouletteMetrics : IDisposable
{
    private readonly Counter<long> _transitions;
    private readonly Counter<long> _lease;
    private readonly Counter<long> _bets;
    private readonly Counter<long> _told;

    public RussianRouletteMetrics(IMeterFactory meters)
        : this(meters?.Create(TaiXiu.TaiXiuMetrics.MeterName) ?? throw new ArgumentNullException(nameof(meters)))
    {
    }

    private RussianRouletteMetrics(Meter meter)
    {
        Meter = meter;
        _transitions = meter.CreateCounter<long>("russianroulette611.round.transitions", description: "Russian Roulette 611 round transitions this host's driver made, by kind (steer: an admin lever chose the result)");
        _lease = meter.CreateCounter<long>("russianroulette611.lease", description: "Russian Roulette 611's lease acquired, lost, lapsed, offered, handed over, or taken, by this host");
        _bets = meter.CreateCounter<long>("russianroulette611.bets", description: "Russian Roulette 611 bets answered, by outcome");
        _told = meter.CreateCounter<long>("russianroulette611.told", description: "Russian Roulette 611 frames this host told its minigame zones, by kind");
    }

    public Meter Meter { get; }

    /// <summary>For parts built without a host (tests): numbers nobody reads, shared.</summary>
    public static RussianRouletteMetrics Unread { get; } = new(new Meter(TaiXiu.TaiXiuMetrics.MeterName));

    public void Transition(string kind) => _transitions.Add(1, new KeyValuePair<string, object?>("kind", kind));

    public void Lease(string what) => _lease.Add(1, new KeyValuePair<string, object?>("what", what));

    public void Bet(string outcome) => _bets.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void Told(string kind) => _told.Add(1, new KeyValuePair<string, object?>("kind", kind));

    public void Dispose() => Meter.Dispose();
}
