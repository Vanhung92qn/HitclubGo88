namespace Platform.Protocol.TaiXiu;

/// <summary>
/// Where Tài Xỉu travels and its command numbers, as the client spells them (docs/HOP-DONG-TAI-XIU.md). The client sends
/// <c>[6, Zone, Plugin, {cmd, …}]</c> on the minigame socket and reads <c>[5, {cmd, …}]</c>, routing every cmd from 1000
/// to 1099 to its Tài Xỉu handler (MiniGameNodeController.ts:898). Numbers collide across games: route by zone and
/// plugin first (CLAUDE.md §8).
/// </summary>
public static class TaiXiuWire
{
    public const string Zone = "MiniGame";

    public const string Plugin = "taixiuPlugin";

    // Client to server (TaiXiuMessageHandler.ts:19-30).
    public const long Bet = 1000;
    public const long Subscribe = 1005;
    public const long SessionDetail = 1007;

    /// <summary>The generation-B clients' "stop watching", sent when the window closes (docs/cong/go88/HOP-DONG-TAI-XIU.md §2, TRH:40-43).</summary>
    public const long Unsubscribe = 1006;
    public const long BetHistory = 1009;
    public const long Chat = 1011;

    /// <summary>The generation-B clients' jackpot history, asked and answered under this number (docs/cong/go88/HOP-DONG-TAI-XIU.md §2, §3.8).</summary>
    public const long JackpotHistory = 1013;

    // Server to client.
    public const long NewRound = 1002;
    public const long Result = 1003;
    public const long Settlement = 1004;
    public const long Totals = 1008;

    /// <summary>The minigame socket's error frame: the client toasts its <c>mgs</c> (MiniGameNodeController.ts:892-897).</summary>
    public const long Error = 1;

    /// <summary>
    /// <c>aid</c>: the asset a bet is in. The client knows one, 1 (TaiXiuGameView.ts:245), and ignores frames about another.
    /// </summary>
    public const long Asset = 1;

    /// <summary><c>eid</c> of each side (TaiXiuGameView.ts:340-341).</summary>
    public const int Tai = 1;

    public const int Xiu = 2;
}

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
    long? JackpotShown = null);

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
