using Platform.Protocol.Lieng;

namespace Platform.GameHost.Games.Lieng;

/// <summary>
/// How long Liêng asks the frame to wait (docs/HOP-DONG-LIENG.md §10). Every number is the client's own time and a margin
/// after it: the server acts AFTER what the client shows has run out, never while a bar is still running. The frame owns
/// the clock itself — a round only asks for one, by a token.
/// </summary>
internal static class LiengClock
{
    /// <summary>The bar the client draws for a turn: a literal 20 s in its code (AlonePokerFullScreenGameView.ts:889).</summary>
    public static readonly TimeSpan TurnBar = TimeSpan.FromMilliseconds(LiengWire.TurnBarMilliseconds);

    /// <summary>What the server waits after the bar is empty before it moves for the seat.</summary>
    public static readonly TimeSpan TurnMargin = TimeSpan.FromMilliseconds(1_000);

    /// <summary>A turn: the same for every seat, with somebody behind it or not — a shorter one would tell the table which seat is absent.</summary>
    public static readonly TimeSpan Turn = TurnBar + TurnMargin;

    /// <summary>The client's deal animation: its squeeze countdown starts when the cards have landed, 1.37 s after the 700 (probe L3).</summary>
    public static readonly TimeSpan DealAnimation = TimeSpan.FromMilliseconds(1_500);

    /// <summary>The client's own squeeze countdown after the animation (AloneLiengFullScreenGameView.ts:430-456).</summary>
    public static readonly TimeSpan Squeeze = TimeSpan.FromMilliseconds(LiengWire.SqueezeMilliseconds);

    /// <summary>
    /// From the deal to the 701 that opens the betting: the animation, the squeeze, and a margin — the client turns its
    /// own cards up at that 701, never before its countdown is over.
    /// </summary>
    public static readonly TimeSpan SqueezePhase = DealAnimation + Squeeze + TurnMargin;

    /// <summary><c>tfeg</c>: how long the client shows a result, told to it in every snapshot (the lead's decision: 7 s; probe L5 7.02 s).</summary>
    public static readonly TimeSpan ResultDisplay = TimeSpan.FromMilliseconds(7_000);

    /// <summary>What the table waits after the client's result display before it invites the seats to the next round.</summary>
    public static readonly TimeSpan ResultMargin = TimeSpan.FromMilliseconds(1_500);

    /// <summary>The result phase of a round.</summary>
    public static readonly TimeSpan ResultPhase = ResultDisplay + ResultMargin;

    /// <summary><c>708.T</c>: the countdown from enough "ready" to the deal (the lead's decision: 15 s).</summary>
    public static readonly TimeSpan Countdown = TimeSpan.FromSeconds(15);

    /// <summary>
    /// What is left of the bar the client draws, when so much is left of the turn's clock: the bar ends a margin before
    /// the clock does, and says 20 s at the most (<c>rmT</c> of a resume: docs/HOP-DONG-LIENG.md §4.1).
    /// </summary>
    public static TimeSpan BarLeft(TimeSpan clockLeft) =>
        clockLeft <= TurnMargin ? TimeSpan.Zero : clockLeft - TurnMargin < TurnBar ? clockLeft - TurnMargin : TurnBar;
}
