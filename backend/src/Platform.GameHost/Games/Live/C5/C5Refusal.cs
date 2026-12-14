using Platform.Core.Live;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Live.C5;

/// <summary>What a C5 seat refused of a page: a bet or a tip, and on what ground — the desk's reason, the admin's ban, or a desk too busy to answer.</summary>
internal enum C5Refused
{
    Bet = 1,
    Tip,
    BetBanned,
    BetBusy,
    TipBanned,
    TipBusy,
}

/// <summary>
/// A C5 seat's refusal of a page's bet or tip, by its kind — never by its words —, so that each wire says it in its own code
/// (<see cref="IC5Dialect.Refusal"/>): Sunwin's the frame the seat built, the generation-B clients' the code their bundle reads
/// (docs/cong/THIET-KE-C5-DOI-B.md §2.3, §8.1 question 3).
/// </summary>
internal sealed record C5Refusal
{
    private C5Refusal(C5Refused what, LiveBetRefusal? betReason, LiveTipRefusal? tipReason)
    {
        What = what;
        BetReason = betReason;
        TipReason = tipReason;
    }

    public static C5Refusal BetBanned { get; } = new(C5Refused.BetBanned, null, null);

    public static C5Refusal BetBusy { get; } = new(C5Refused.BetBusy, null, null);

    public static C5Refusal TipBanned { get; } = new(C5Refused.TipBanned, null, null);

    public static C5Refusal TipBusy { get; } = new(C5Refused.TipBusy, null, null);

    /// <summary>Every refusal a seat can say: each reason of both enums, and the four others — what the tables over all of them run on.</summary>
    public static IReadOnlyList<C5Refusal> All { get; } =
    [
        .. Enum.GetValues<LiveBetRefusal>().Select(Bet),
        .. Enum.GetValues<LiveTipRefusal>().Select(Tip),
        BetBanned,
        BetBusy,
        TipBanned,
        TipBusy,
    ];

    public C5Refused What { get; }

    /// <summary>The desk's reason for a refused bet (<see cref="C5Refused.Bet"/>); else none.</summary>
    public LiveBetRefusal? BetReason { get; }

    /// <summary>The desk's reason for a refused tip (<see cref="C5Refused.Tip"/>); else none.</summary>
    public LiveTipRefusal? TipReason { get; }

    public static C5Refusal Bet(LiveBetRefusal reason) => new(C5Refused.Bet, reason, null);

    public static C5Refusal Tip(LiveTipRefusal reason) => new(C5Refused.Tip, null, reason);

    public override string ToString() => What switch
    {
        C5Refused.Bet => $"bet {BetReason}",
        C5Refused.Tip => $"tip {TipReason}",
        _ => What.ToString(),
    };
}
