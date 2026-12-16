using System.Diagnostics.Metrics;
using Games.Aviator;

namespace Platform.GameHost.Games.Aviator;

/// <summary>
/// What Aviator's rounds are played under: the schedule (copied into each round's row), the house's edge (read when it flies) and the
/// version's rules (its curve, the rate its client draws; its jackpot).
/// </summary>
internal sealed record AviatorOptions(short GameId, RoundSchedule Schedule, int EdgeBp, AviatorVersion Version)
{
    /// <summary>A version's options in production: its rules as <see cref="AviatorVersions"/> gives them, their schedule, and the default edge.</summary>
    public static AviatorOptions Of(short gameId)
    {
        var version = AviatorVersions.Of(gameId);
        return new(gameId, version.Schedule, CrashPoint.DefaultEdgeBp, version);
    }
}

/// <summary>
/// Aviator's instruments, beside Tài Xỉu's under the same meter, ONE set for the host: every version records through its own
/// <see cref="AviatorMetrics"/>, which tags each measurement with its game. Created once, so an instrument is never made twice under
/// one name.
/// </summary>
internal sealed class AviatorInstruments : IDisposable
{
    public AviatorInstruments(IMeterFactory meters)
        : this(meters?.Create(TaiXiu.TaiXiuMetrics.MeterName) ?? throw new ArgumentNullException(nameof(meters)))
    {
    }

    private AviatorInstruments(Meter meter)
    {
        Meter = meter;
        Transitions = meter.CreateCounter<long>("aviator.round.transitions", description: "Aviator round transitions this host's driver made, by kind and game");
        Lease = meter.CreateCounter<long>("aviator.lease", description: "Aviator's lease acquired, lost, lapsed, offered, handed over, by game");
        Bets = meter.CreateCounter<long>("aviator.bets", description: "Aviator bets answered, by outcome and game");
        CashOuts = meter.CreateCounter<long>("aviator.cashouts", description: "Aviator cash-outs answered and automatic ones paid, by outcome and game");
        Behind = meter.CreateCounter<long>("aviator.narrator.behind", description: "Aviator zones given a table in place of what was told them, by why and game");
        CashOutLatency = meter.CreateHistogram<double>("aviator.cashout.latency", unit: "ms", description: "A hand's cash-out from the frame read off the socket to the COMMIT, by game");
    }

    public Meter Meter { get; }

    /// <summary>For drivers and narrators built without a host (tests): numbers nobody reads, shared.</summary>
    public static AviatorInstruments Unread { get; } = new(new Meter(TaiXiu.TaiXiuMetrics.MeterName));

    internal Counter<long> Transitions { get; }

    internal Counter<long> Lease { get; }

    internal Counter<long> Bets { get; }

    internal Counter<long> CashOuts { get; }

    internal Counter<long> Behind { get; }

    internal Histogram<double> CashOutLatency { get; }

    public void Dispose() => Meter.Dispose();
}

/// <summary>
/// One Aviator version's numbers as .NET meters, each tagged with its game. Tags are few and bounded — a kind, an outcome, the game —
/// never a player or a round. The latency of a cash-out, from the frame read off the socket to its COMMIT, is what
/// docs/THIET-KE-AVIATOR.md §8.4 measures.
/// </summary>
internal sealed class AviatorMetrics(AviatorInstruments instruments, short gameId)
{
    private readonly KeyValuePair<string, object?> _game = new("game", gameId);

    /// <summary>The game every measurement is tagged with.</summary>
    public short GameId { get; } = gameId;

    /// <summary>For drivers and narrators built without a host (tests): numbers nobody reads, shared.</summary>
    public static AviatorMetrics Unread { get; } = new(AviatorInstruments.Unread, 0);

    public void Transition(string kind) => instruments.Transitions.Add(1, new KeyValuePair<string, object?>("kind", kind), _game);

    public void Lease(string what) => instruments.Lease.Add(1, new KeyValuePair<string, object?>("what", what), _game);

    public void Bet(string outcome) => instruments.Bets.Add(1, new KeyValuePair<string, object?>("outcome", outcome), _game);

    public void CashOut(string outcome) => instruments.CashOuts.Add(1, new KeyValuePair<string, object?>("outcome", outcome), _game);

    public void Behind(string why) => instruments.Behind.Add(1, new KeyValuePair<string, object?>("why", why), _game);

    public void CashOutLatency(TimeSpan took) => instruments.CashOutLatency.Record(took.TotalMilliseconds, _game);
}
