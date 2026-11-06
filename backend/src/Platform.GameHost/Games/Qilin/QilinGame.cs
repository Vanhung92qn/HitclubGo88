using System.Diagnostics.Metrics;
using Games.Qilin;
using Platform.Protocol.Qilin;

namespace Platform.GameHost.Games.Qilin;

/// <summary>The game on this host: its gid and what its rounds are played under (docs/THIET-KE-QILIN.md §6, the owner's Q5-Q6).</summary>
internal static class QilinGame
{
    /// <summary>The client's gid (QilinWire.GameId), as the keyed services and the database's rows name it.</summary>
    public const short GameId = (short)QilinWire.GameId;

    public static QilinOptions Production { get; } = new(GameId, RoundSchedule.Default, BetAdmission.LeastStake, BetAdmission.MostStake);
}

/// <summary>What Kỳ Lân's rounds are played under: the schedule, the least stake, the most one player may hold on a gate.</summary>
internal sealed record QilinOptions(short GameId, RoundSchedule Schedule, long MinimumStake, long MaximumStake);

/// <summary>
/// What a player reads in the banner (<c>{cmd:1, mgs}</c>, 1.5 s: the client's only way to show a refusal) — docs/HOP-DONG-QILIN.md §12,
/// approved with the plan (owner Q11, 2026-11-06). Two are the client's own words (QilinBannerTexts.ts).
/// </summary>
internal static class QilinMessages
{
    /// <summary>QILIN_BANNER_TEXTS.BETTING_TIME_OVER.</summary>
    public const string BettingClosed = "Hết thời gian cược!";

    /// <summary>QILIN_BANNER_TEXTS.INSUFFICIENT_MONEY.</summary>
    public const string NoFunds = "Không đủ tiền để cược";

    /// <summary>Below the least stake, a chip of 0, an unknown gate, a broken body.</summary>
    public const string BadBet = "Cược không hợp lệ";

    public const string OverLimit = "Vượt mức cược tối đa của cửa";

    public const string TooFast = "Thao tác quá nhanh, vui lòng thử lại.";

    public const string ChatSpam = "Bạn không thể spam chat";

    public const string Voided = "Phiên bị huỷ, đã hoàn cược";

    /// <summary>An outcome not known: never "failed" (CLAUDE.md rule 10) — the request may have gone in, the table shows what stands.</summary>
    public const string Busy = "Hệ thống bận, vui lòng thử lại.";

    /// <summary>The login that sent the bet has ended: the platform's words for it (Aviator's, docs/HOP-DONG-AVIATOR.md §9).</summary>
    public const string SessionEnded = "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.";
}

/// <summary>
/// Kỳ Lân's numbers as .NET meters, beside Tài Xỉu's under the same meter. Tags are few and bounded, never a player or a round.
/// </summary>
internal sealed class QilinMetrics : IDisposable
{
    private readonly Meter _meter;
    private readonly Counter<long> _transitions;
    private readonly Counter<long> _lease;
    private readonly Counter<long> _bets;
    private readonly Counter<long> _behind;

    public QilinMetrics(IMeterFactory meters)
        : this(meters?.Create(TaiXiu.TaiXiuMetrics.MeterName) ?? throw new ArgumentNullException(nameof(meters)))
    {
    }

    private QilinMetrics(Meter meter)
    {
        _meter = meter;
        _transitions = meter.CreateCounter<long>("qilin.round.transitions", description: "Qilin round transitions this host's driver made, by kind");
        _lease = meter.CreateCounter<long>("qilin.lease", description: "Qilin's lease acquired, lost, lapsed, offered, handed over");
        _bets = meter.CreateCounter<long>("qilin.bets", description: "Qilin bet requests answered, by outcome");
        _behind = meter.CreateCounter<long>("qilin.narrator.behind", description: "Qilin zones given a table in place of what was told them, by why");
    }

    /// <summary>For drivers and narrators built without a host (tests): numbers nobody reads.</summary>
    public static QilinMetrics Unread { get; } = new(new Meter(TaiXiu.TaiXiuMetrics.MeterName));

    public void Transition(string kind) => _transitions.Add(1, new KeyValuePair<string, object?>("kind", kind));

    public void Lease(string what) => _lease.Add(1, new KeyValuePair<string, object?>("what", what));

    public void Bet(string outcome) => _bets.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void Behind(string why) => _behind.Add(1, new KeyValuePair<string, object?>("why", why));

    public void Dispose() => _meter.Dispose();
}
