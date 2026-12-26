using System.Diagnostics.Metrics;

namespace Platform.GameHost.Games.HacHong;

/// <summary>
/// Hắc Hồng 610's numbers as .NET meters, beside Tài Xỉu's under the same meter: the rounds' transitions, the lease, the bets and the
/// minigame zones told. Tags are few and bounded — a kind, an outcome — never a player, a socket or a round.
/// </summary>
internal sealed class HacHongMetrics : IDisposable
{
    private readonly Counter<long> _transitions;
    private readonly Counter<long> _lease;
    private readonly Counter<long> _bets;
    private readonly Counter<long> _told;

    public HacHongMetrics(IMeterFactory meters)
        : this(meters?.Create(TaiXiu.TaiXiuMetrics.MeterName) ?? throw new ArgumentNullException(nameof(meters)))
    {
    }

    private HacHongMetrics(Meter meter)
    {
        Meter = meter;
        _transitions = meter.CreateCounter<long>("hachong610.round.transitions", description: "Hac Hong 610 round transitions this host's driver made, by kind (steer: an admin lever chose the result)");
        _lease = meter.CreateCounter<long>("hachong610.lease", description: "Hac Hong 610's lease acquired, lost, lapsed, offered, handed over, or taken, by this host");
        _bets = meter.CreateCounter<long>("hachong610.bets", description: "Hac Hong 610 bets answered, by outcome");
        _told = meter.CreateCounter<long>("hachong610.told", description: "Hac Hong 610 frames this host told its minigame zones, by kind");
    }

    public Meter Meter { get; }

    /// <summary>For parts built without a host (tests): numbers nobody reads, shared.</summary>
    public static HacHongMetrics Unread { get; } = new(new Meter(TaiXiu.TaiXiuMetrics.MeterName));

    public void Transition(string kind) => _transitions.Add(1, new KeyValuePair<string, object?>("kind", kind));

    public void Lease(string what) => _lease.Add(1, new KeyValuePair<string, object?>("what", what));

    public void Bet(string outcome) => _bets.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void Told(string kind) => _told.Add(1, new KeyValuePair<string, object?>("kind", kind));

    public void Dispose() => Meter.Dispose();
}
