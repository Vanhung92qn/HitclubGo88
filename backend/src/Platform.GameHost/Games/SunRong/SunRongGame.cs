using System.Diagnostics.Metrics;
using Games.SunRong;
using Platform.Protocol.SunRong;

namespace Platform.GameHost.Games.SunRong;

/// <summary>The game on this host: its gid and what its rounds are played under (docs/THIET-KE-SUN-RONG.md §3, the owner's Q2-Q3).</summary>
internal static class SunRongGame
{
    /// <summary>The client's gid (SunRongWire.GameId), as the keyed services and the database's rows name it.</summary>
    public const short GameId = (short)SunRongWire.GameId;

    public static SunRongOptions Production { get; } = new(GameId, RoundSchedule.Default, BetAdmission.LeastStake, BetAdmission.MostStake);
}

/// <summary>What Sun Rồng's rounds are played under: the schedule, the least stake, the most one player may hold on a colour.</summary>
internal sealed record SunRongOptions(short GameId, RoundSchedule Schedule, long MinimumStake, long MaximumStake);

/// <summary>
/// What a player reads in the floating words (<c>{cmd:1, mgs}</c>) and the refund's notice: the words the owner approved 2026-11-05
/// (docs/HOP-DONG-SUN-RONG.md §9). "Cược không hợp lệ" is hidden by the client (SDBViewController.ts:704), "Bạn không thể spam chat"
/// goes to its chat box.
/// </summary>
internal static class SunRongMessages
{
    public const string BettingClosed = "Ngưng đặt cược";

    public const string NoFunds = "Không đủ tiền để cược!";

    public const string BadStake = "Mức cược không hợp lệ";

    /// <summary>An unknown colour, a round that is not the one taking bets, a broken body: hidden by the client, as the original.</summary>
    public const string BadBet = "Cược không hợp lệ";

    public const string TooFast = "Thao tác quá nhanh, vui lòng thử lại.";

    public const string ChatSpam = "Bạn không thể spam chat";

    public const string Voided = "Phiên bị huỷ, đã hoàn cược";

    public const string Maintenance = "Sun Rồng đang bảo trì, vui lòng quay lại sau";

    /// <summary>An outcome not known: never "failed" (CLAUDE.md rule 10).</summary>
    public const string Busy = "Hệ thống bận, vui lòng thử lại";

    /// <summary>The login that sent the bet has ended: the platform's words for it (Aviator's, docs/HOP-DONG-AVIATOR.md §9).</summary>
    public const string SessionEnded = "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.";
}

/// <summary>
/// Sun Rồng's numbers as .NET meters, beside Tài Xỉu's under the same meter. Tags are few and bounded, never a player or a round.
/// </summary>
internal sealed class SunRongMetrics : IDisposable
{
    private readonly Meter _meter;
    private readonly Counter<long> _transitions;
    private readonly Counter<long> _lease;
    private readonly Counter<long> _bets;
    private readonly Counter<long> _behind;

    public SunRongMetrics(IMeterFactory meters)
        : this(meters?.Create(TaiXiu.TaiXiuMetrics.MeterName) ?? throw new ArgumentNullException(nameof(meters)))
    {
    }

    private SunRongMetrics(Meter meter)
    {
        _meter = meter;
        _transitions = meter.CreateCounter<long>("sunrong.round.transitions", description: "Sun Rong round transitions this host's driver made, by kind");
        _lease = meter.CreateCounter<long>("sunrong.lease", description: "Sun Rong's lease acquired, lost, lapsed, offered, handed over");
        _bets = meter.CreateCounter<long>("sunrong.bets", description: "Sun Rong bet requests answered, by outcome");
        _behind = meter.CreateCounter<long>("sunrong.narrator.behind", description: "Sun Rong zones given a table in place of what was told them, by why");
    }

    /// <summary>For drivers and narrators built without a host (tests): numbers nobody reads.</summary>
    public static SunRongMetrics Unread { get; } = new(new Meter(TaiXiu.TaiXiuMetrics.MeterName));

    public void Transition(string kind) => _transitions.Add(1, new KeyValuePair<string, object?>("kind", kind));

    public void Lease(string what) => _lease.Add(1, new KeyValuePair<string, object?>("what", what));

    public void Bet(string outcome) => _bets.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void Behind(string why) => _behind.Add(1, new KeyValuePair<string, object?>("why", why));

    public void Dispose() => _meter.Dispose();
}
