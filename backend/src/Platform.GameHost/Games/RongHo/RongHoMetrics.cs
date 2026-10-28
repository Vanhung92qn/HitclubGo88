using System.Diagnostics.Metrics;

namespace Platform.GameHost.Games.RongHo;

/// <summary>
/// Rong Ho's instruments, beside Tài Xỉu's and Sicbo's under the same meter, ONE set for the host: every version records
/// through its own <see cref="RongHoMetrics"/>, which tags each measurement with its game. Created once, so an instrument is
/// never made twice under one name.
/// </summary>
internal sealed class RongHoInstruments : IDisposable
{
    public RongHoInstruments(IMeterFactory meters)
        : this(meters?.Create(TaiXiu.TaiXiuMetrics.MeterName) ?? throw new ArgumentNullException(nameof(meters)))
    {
    }

    private RongHoInstruments(Meter meter)
    {
        Meter = meter;
        Transitions = meter.CreateCounter<long>("rongho.round.transitions", description: "Rong Ho round transitions this host's driver made, by kind and game");
        Lease = meter.CreateCounter<long>("rongho.lease", description: "Rong Ho's lease acquired, lost, lapsed, offered, handed over, or taken, by this host, by game");
        Bets = meter.CreateCounter<long>("rongho.bets", description: "Rong Ho betting requests answered, by outcome and game");
        Behind = meter.CreateCounter<long>("rongho.narrator.behind", description: "Rong Ho zones given a table in place of what was told them, by why and game");
    }

    public Meter Meter { get; }

    /// <summary>For drivers and writers built without a host (tests): numbers nobody reads, shared.</summary>
    public static RongHoInstruments Unread { get; } = new(new Meter(TaiXiu.TaiXiuMetrics.MeterName));

    internal Counter<long> Transitions { get; }

    internal Counter<long> Lease { get; }

    internal Counter<long> Bets { get; }

    internal Counter<long> Behind { get; }

    public void Dispose() => Meter.Dispose();
}

/// <summary>
/// One Rong Ho version's numbers as .NET meters: the rounds' transitions and the lease, the bets, the zones fallen behind —
/// each tagged with its game. Tags are few and bounded — a kind, an outcome, the game — never a player, a socket or a round.
/// </summary>
internal sealed class RongHoMetrics(RongHoInstruments instruments, short gameId)
{
    private readonly KeyValuePair<string, object?> _game = new("game", gameId);

    /// <summary>The game every measurement is tagged with.</summary>
    public short GameId { get; } = gameId;

    public Meter Meter => instruments.Meter;

    /// <summary>For drivers and writers built without a host (tests): numbers nobody reads, shared.</summary>
    public static RongHoMetrics Unread { get; } = new(RongHoInstruments.Unread, 0);

    public void Transition(string kind) => instruments.Transitions.Add(1, new KeyValuePair<string, object?>("kind", kind), _game);

    public void Lease(string what) => instruments.Lease.Add(1, new KeyValuePair<string, object?>("what", what), _game);

    public void Bet(string outcome) => instruments.Bets.Add(1, new KeyValuePair<string, object?>("outcome", outcome), _game);

    /// <summary>A zone fell behind: <paramref name="why"/> is overflow, late or queue-full.</summary>
    public void Behind(string why) => instruments.Behind.Add(1, new KeyValuePair<string, object?>("why", why), _game);
}
