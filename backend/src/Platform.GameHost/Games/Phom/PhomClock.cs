using Platform.Protocol.Phom;

namespace Platform.GameHost.Games.Phom;

/// <summary>
/// How long Phỏm asks the frame to wait (docs/HOP-DONG-PHOM.md §10). Every number is the client's own time and a margin
/// after it, as Tiến Lên's (TienLenClock): the server acts AFTER what the client shows has run out. A turn has ONE clock,
/// whatever it holds — a draw or an eat, a lay, sends, a discard: the client starts its bar only when the turn changes
/// (AlonePhomFullScreenGameView.ts:466).
/// </summary>
internal static class PhomClock
{
    /// <summary>The bar the client draws for a turn: a literal 20 s (AlonePhomFullScreenGameView.ts:466).</summary>
    public static readonly TimeSpan TurnBar = TimeSpan.FromMilliseconds(PhomWire.TurnBarMilliseconds);

    /// <summary>What the server waits after the bar is empty before it moves for the seat.</summary>
    public static readonly TimeSpan TurnMargin = TimeSpan.FromMilliseconds(1_000);

    /// <summary>A turn: the same for every seat, with somebody behind it or not.</summary>
    public static readonly TimeSpan Turn = TurnBar + TurnMargin;

    /// <summary>
    /// The client's deal animation: its first bar starts when the dealt cards have flown — the last of ten 0.92 s after the
    /// 850 plus its flight, 1.2 s for a page that watches (AlonePhomFullScreenGameView.ts:903-962). Tiến Lên's 2,500 ms.
    /// </summary>
    public static readonly TimeSpan DealAnimation = TimeSpan.FromMilliseconds(2_500);

    /// <summary>The first turn of a round: the deal animation, then a turn.</summary>
    public static readonly TimeSpan FirstTurn = DealAnimation + Turn;

    /// <summary><c>tfeg</c>: how long the client shows a result, told in every snapshot — Tiến Lên's 5 s.</summary>
    public static readonly TimeSpan ResultDisplay = TimeSpan.FromMilliseconds(5_000);

    /// <summary>What the table waits after the client's result display before it may deal again.</summary>
    public static readonly TimeSpan ResultMargin = TimeSpan.FromMilliseconds(1_500);

    /// <summary>
    /// After a declaration the client first lays out the winner's melds and waits 0.8 s, then shows the result for
    /// <c>tfeg</c> + 0.5 s (AlonePhomFullScreenGameView.ts:1818-1824, 2188).
    /// </summary>
    public static readonly TimeSpan WinDisplay = TimeSpan.FromMilliseconds(1_300);

    /// <summary>The result phase of a round played out: the client shows the result for <c>tfeg</c> (:568-570).</summary>
    public static readonly TimeSpan ResultPhase = ResultDisplay + ResultMargin;

    /// <summary>The result phase of a declared win.</summary>
    public static readonly TimeSpan WinResultPhase = WinDisplay + ResultDisplay + ResultMargin;

    /// <summary>What is left of the bar the client draws, when so much is left of the turn's clock.</summary>
    public static TimeSpan BarLeft(TimeSpan clockLeft) => clockLeft > TurnMargin ? clockLeft - TurnMargin : TimeSpan.Zero;
}
