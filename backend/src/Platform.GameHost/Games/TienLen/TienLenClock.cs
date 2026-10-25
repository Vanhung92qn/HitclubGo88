using Platform.Protocol.TienLen;

namespace Platform.GameHost.Games.TienLen;

/// <summary>
/// How long Tiến Lên asks the frame to wait (docs/THIET-KE-P6.md §5.3; docs/HOP-DONG-TIEN-LEN.md §8). Every number is
/// the client's own time and a margin after it: the server acts AFTER what the client shows has run out, never while a
/// bar is still running. The frame owns the clock itself — a round only asks for one, by a token.
/// </summary>
internal static class TienLenClock
{
    /// <summary>The bar the client draws for a turn: a literal 20 s in its code (TienLenFullScreenGameView.ts:1256, 1266).</summary>
    public static readonly TimeSpan TurnBar = TimeSpan.FromMilliseconds(TienLenWire.TurnBarMilliseconds);

    /// <summary>What the server waits after the bar is empty before it moves for the seat.</summary>
    public static readonly TimeSpan TurnMargin = TimeSpan.FromMilliseconds(1_000);

    /// <summary>A turn: the same for every seat, with somebody behind it or not — a shorter one would tell the table which seat is absent.</summary>
    public static readonly TimeSpan Turn = TurnBar + TurnMargin;

    /// <summary>
    /// The client's deal animation: the first turn's bar starts when the 13th card has landed, 1.94–2.08 s after the 250
    /// was sent (probe S2; the lead keeps 2,500 ms).
    /// </summary>
    public static readonly TimeSpan DealAnimation = TimeSpan.FromMilliseconds(2_500);

    /// <summary>The first turn of a round: the deal animation, then a turn.</summary>
    public static readonly TimeSpan FirstTurn = DealAnimation + Turn;

    /// <summary>
    /// <c>tfeg</c>: how long the client shows a result, told to it in every snapshot (the lead's decision L6: 5 s). It
    /// stays in "playing" that long after a 252, and a 250 that finds it there makes it drop its socket
    /// (TienLenFullScreenGameView.ts:739, 996).
    /// </summary>
    public static readonly TimeSpan ResultDisplay = TimeSpan.FromMilliseconds(5_000);

    /// <summary>What the table waits after the client's result display before it may deal again.</summary>
    public static readonly TimeSpan ResultMargin = TimeSpan.FromMilliseconds(1_500);

    /// <summary>The result phase of a round that was played.</summary>
    public static readonly TimeSpan ResultPhase = ResultDisplay + ResultMargin;

    /// <summary>After an instant win the client shows the result two seconds longer (<c>tfeg + 2</c>, TienLenFullScreenGameView.ts:996).</summary>
    public static readonly TimeSpan InstantWinDisplay = TimeSpan.FromMilliseconds(2_000);

    /// <summary>
    /// The result phase of an instant win: the client first plays the deal by itself from the 252
    /// (TienLenFullScreenGameView.ts:782-789, 1237), then shows the result for <c>tfeg</c> + 2 s.
    /// </summary>
    public static readonly TimeSpan InstantWinResultPhase = DealAnimation + ResultDisplay + InstantWinDisplay + ResultMargin;

    /// <summary>
    /// What is left of the bar the client draws, when so much is left of the turn's clock: the bar ends a margin before
    /// the clock does. (A frame says 20 s at the most, whatever is left: the first turn's clock is longer than a bar.)
    /// </summary>
    public static TimeSpan BarLeft(TimeSpan clockLeft) => clockLeft > TurnMargin ? clockLeft - TurnMargin : TimeSpan.Zero;
}
