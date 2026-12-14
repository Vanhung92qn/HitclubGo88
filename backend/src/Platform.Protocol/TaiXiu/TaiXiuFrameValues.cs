namespace Platform.Protocol.TaiXiu;

/// <summary>
/// <c>gS</c> of a snapshot (TaiXiuGameView.ts:409-417): what the client does with a window opened mid-round.
/// </summary>
public enum TaiXiuPhase
{
    /// <summary>Neither betting nor showing a result (closing, or a round was voided): the client waits for 1002.</summary>
    Waiting = 1,

    /// <summary>Taking bets: the client counts <c>rmT</c> down to the close.</summary>
    Betting = 2,

    /// <summary>Showing the result: the last of <c>htr</c> is this round; the client counts <c>rmT</c> to the next one.</summary>
    Result = 3,
}

/// <summary>One side's live totals: <c>tB</c> the money on it, <c>tU</c> how many players.</summary>
public readonly record struct TaiXiuSideTotals(long Stake, long Players);

/// <summary>One finished round in <c>htr</c>, the trend strip and the session history.</summary>
public readonly record struct TaiXiuPastResult(long Sid, int Die1, int Die2, int Die3);

/// <summary>
/// The receiving player's own bet in this round (<c>gi[0].b</c>): its side's <c>eid</c> and amount; once the round is closed, what
/// it returned to the player (refund + payout) — <c>b.GX</c> on the generation-B wire (docs/cong/go88/HOP-DONG-TAI-XIU.md §3.1), not
/// on Sunwin's.
/// </summary>
public readonly record struct TaiXiuOwnBet(int Side, long Amount, long? Returned = null);

/// <summary>A chat line: who wrote it (display name) and what.</summary>
public readonly record struct TaiXiuChatLine(string From, string Message);

/// <summary>Everything a 1005 snapshot carries (TaiXiuMessageHandler.ts:59-85).</summary>
/// <param name="RemainingMilliseconds">Of the current phase, never negative: −1000 reads as "a new round" (TaiXiuGameView.ts:441, 450).</param>
/// <param name="History">Oldest first; in <see cref="TaiXiuPhase.Result"/>, the last one IS this round.</param>
/// <param name="JackpotShown">The game's jackpot, on a wire that shows one (<c>tJpV</c>, generation B); Sunwin's shows none.</param>
/// <param name="Md5">
/// The round's md5, published at its open, on a wire that shows a commitment (Tài Xỉu MD5, docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §5);
/// null on any other.
/// </param>
/// <param name="ResultString">
/// The round's result string (<c>rs</c>) once it has closed, on a wire that shows a commitment; null before the close — of a round still
/// taking bets it is its result — and on any other wire.
/// </param>
public sealed record TaiXiuSnapshot(
    long Sid,
    TaiXiuPhase Phase,
    long RemainingMilliseconds,
    long BettingMilliseconds,
    long PayingMilliseconds,
    IReadOnlyList<TaiXiuPastResult> History,
    TaiXiuSideTotals Tai,
    TaiXiuSideTotals Xiu,
    TaiXiuOwnBet? Own,
    IReadOnlyList<TaiXiuChatLine> Chat,
    long? JackpotShown = null,
    string? Md5 = null,
    string? ResultString = null);

/// <summary>One bet in a 1007 session detail; times are Unix milliseconds (the client builds a Date from them).</summary>
public readonly record struct TaiXiuSessionBet(int Side, string DisplayName, long Amount, long Refund, long PlacedAtUnixMilliseconds);

/// <summary>One round of the player's 1009 bet history.</summary>
public readonly record struct TaiXiuHistoryItem(
    long Sid,
    int Side,
    int Die1,
    int Die2,
    int Die3,
    long Stake,
    long Refund,
    long Payout,
    long PlacedAtUnixMilliseconds);
