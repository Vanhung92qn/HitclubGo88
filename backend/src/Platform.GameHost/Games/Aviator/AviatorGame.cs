using System.Diagnostics.Metrics;
using Games.Aviator;
using Games.Aviator.SunPhung;
using Platform.Protocol.Aviator;

namespace Platform.GameHost.Games.Aviator;

/// <summary>The game on this host, Sun Phung: its gid and what its rounds are played under (docs/THIET-KE-AVIATOR.md §3, the owner's Q1-Q3).</summary>
internal static class AviatorGame
{
    /// <summary>The client's gid (AviatorWire.GameId), as the keyed services and the database's rows name it.</summary>
    public const short GameId = (short)AviatorWire.GameId;

    public static AviatorOptions Production { get; } = new(GameId, RoundSchedule.Default, CrashPoint.DefaultEdgeBp, SunPhungRules.Version);
}

/// <summary>
/// What Aviator's rounds are played under: the schedule (copied into each round's row), the house's edge (read when it flies) and the
/// version's rules (its curve, the rate its client draws; its jackpot).
/// </summary>
internal sealed record AviatorOptions(short GameId, RoundSchedule Schedule, int EdgeBp, AviatorVersion Version)
{
    /// <summary>The numbers a table pins the client's own counts to: no jackpot time for a version without a jackpot.</summary>
    public AviatorPace Pace => new(
        Version.Curve.Speed,
        (long)Schedule.Rest.TotalMilliseconds,
        (long)Schedule.Betting.TotalMilliseconds,
        Version.Jackpot is { } jackpot ? (long)jackpot.Rest.TotalMilliseconds : 0);
}

/// <summary>What a player reads in the floating words (ERROR_MESSAGE): the words the owner approved 2026-11-01 (docs/HOP-DONG-AVIATOR.md §9).</summary>
internal static class AviatorMessages
{
    public const string BettingClosed = "Đã hết thời gian đặt cược";

    public const string NoFunds = "Số dư của bạn không đủ";

    public const string BadStake = "Mức cược không hợp lệ";

    public const string BadData = "Dữ liệu không hợp lệ";

    public const string NotFlying = "Phụng chưa bay";

    public const string Dead = "Phụng đã chết";

    public const string TooFast = "Thao tác quá nhanh, vui lòng thử lại.";

    public const string Busy = "Hệ thống đang bận, vui lòng thử lại.";

    public const string Voided = "Phiên bị huỷ, đã hoàn cược";

    public const string SessionEnded = "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.";
}

/// <summary>
/// Aviator's numbers as .NET meters, beside Tài Xỉu's under the same meter. Tags are few and bounded, never a player or a round. The
/// latency of a cash-out, from the frame read off the socket to its COMMIT, is what docs/THIET-KE-AVIATOR.md §8.4 measures.
/// </summary>
internal sealed class AviatorMetrics : IDisposable
{
    private readonly Meter _meter;
    private readonly Counter<long> _transitions;
    private readonly Counter<long> _lease;
    private readonly Counter<long> _bets;
    private readonly Counter<long> _cashOuts;
    private readonly Counter<long> _behind;
    private readonly Histogram<double> _cashOutLatency;

    public AviatorMetrics(IMeterFactory meters)
        : this(meters?.Create(TaiXiu.TaiXiuMetrics.MeterName) ?? throw new ArgumentNullException(nameof(meters)))
    {
    }

    private AviatorMetrics(Meter meter)
    {
        _meter = meter;
        _transitions = meter.CreateCounter<long>("aviator.round.transitions", description: "Aviator round transitions this host's driver made, by kind");
        _lease = meter.CreateCounter<long>("aviator.lease", description: "Aviator's lease acquired, lost, lapsed, offered, handed over");
        _bets = meter.CreateCounter<long>("aviator.bets", description: "Aviator bets answered, by outcome");
        _cashOuts = meter.CreateCounter<long>("aviator.cashouts", description: "Aviator cash-outs answered and automatic ones paid, by outcome");
        _behind = meter.CreateCounter<long>("aviator.narrator.behind", description: "Aviator zones given a table in place of what was told them, by why");
        _cashOutLatency = meter.CreateHistogram<double>("aviator.cashout.latency", unit: "ms", description: "A hand's cash-out from the frame read off the socket to the COMMIT");
    }

    /// <summary>For drivers and narrators built without a host (tests): numbers nobody reads.</summary>
    public static AviatorMetrics Unread { get; } = new(new Meter(TaiXiu.TaiXiuMetrics.MeterName));

    public void Transition(string kind) => _transitions.Add(1, new KeyValuePair<string, object?>("kind", kind));

    public void Lease(string what) => _lease.Add(1, new KeyValuePair<string, object?>("what", what));

    public void Bet(string outcome) => _bets.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void CashOut(string outcome) => _cashOuts.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void Behind(string why) => _behind.Add(1, new KeyValuePair<string, object?>("why", why));

    public void CashOutLatency(TimeSpan took) => _cashOutLatency.Record(took.TotalMilliseconds);

    public void Dispose() => _meter.Dispose();
}
