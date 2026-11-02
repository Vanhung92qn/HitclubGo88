using Platform.Protocol.XiTo;

namespace Platform.GameHost.Games.XiTo;

/// <summary>
/// How long Xì Tố asks the frame to wait (docs/HOP-DONG-XI-TO.md §7). Every number is the client's own time and a margin
/// after it: the server acts AFTER what the client shows has run out, never while a bar is still running. The frame owns
/// the clock itself — a round only asks for one, by a token.
/// </summary>
internal static class XiToClock
{
    /// <summary>The bar the client draws for a turn: a literal 20 s in its code (AlonePokerFullScreenGameView.ts:889).</summary>
    public static readonly TimeSpan TurnBar = TimeSpan.FromMilliseconds(XiToWire.TurnBarMilliseconds);

    /// <summary>What the server waits after a bar is empty before it moves for the seat.</summary>
    public static readonly TimeSpan TurnMargin = TimeSpan.FromMilliseconds(1_000);

    /// <summary>A turn: the same for every seat, with somebody behind it or not — a shorter one would tell the table which seat is absent.</summary>
    public static readonly TimeSpan Turn = TurnBar + TurnMargin;

    /// <summary>
    /// The client's animation of a street's card before it gives the turn: 0.6 s and 0.08 s a card before it, 0.84 s at
    /// the most (AloneXitoFullScreenGameView.ts:479-486, 549-555). The first turn of a street waits for it too.
    /// </summary>
    public static readonly TimeSpan StreetAnimation = TimeSpan.FromMilliseconds(1_000);

    /// <summary>The first turn of streets 2 to 4: the card's animation, then a turn.</summary>
    public static readonly TimeSpan TurnAfterStreet = StreetAnimation + Turn;

    /// <summary>The client's deal animation of two cards: its bar to choose starts when they have landed, 1.28 s after the 801 (AloneXitoFullScreenGameView.ts:263-279).</summary>
    public static readonly TimeSpan DealAnimation = TimeSpan.FromMilliseconds(1_500);

    /// <summary>The client's own bar to choose the card to turn up (AloneXitoFullScreenGameView.ts:408).</summary>
    public static readonly TimeSpan RevealBar = TimeSpan.FromMilliseconds(XiToWire.RevealBarMilliseconds);

    /// <summary>From the deal to the 802 the server sends for whoever has not chosen: the animation, the bar, a margin.</summary>
    public static readonly TimeSpan RevealPhase = DealAnimation + RevealBar + TurnMargin;

    /// <summary>The latest a bot chooses its card, from the deal: a little of the client's bar still to run, the machine's choice well after.</summary>
    public static readonly TimeSpan LatestReveal = DealAnimation + RevealBar - TimeSpan.FromMilliseconds(1_500);

    /// <summary><c>tfeg</c>: how long the client shows a result, told to it in every snapshot (as Liêng: 7 s).</summary>
    public static readonly TimeSpan ResultDisplay = TimeSpan.FromMilliseconds(7_000);

    /// <summary>What the table waits after the client's result display before it invites the seats to the next round.</summary>
    public static readonly TimeSpan ResultMargin = TimeSpan.FromMilliseconds(1_500);

    /// <summary>The result phase of a round.</summary>
    public static readonly TimeSpan ResultPhase = ResultDisplay + ResultMargin;

    /// <summary><c>800.T</c>: the countdown from enough "ready" to the deal (as Liêng: 15 s).</summary>
    public static readonly TimeSpan Countdown = TimeSpan.FromSeconds(15);

    /// <summary>
    /// What is left of the bar the client draws, when so much is left of the turn's clock: the bar ends a margin before
    /// the clock does, and says 20 s at the most (<c>rmT</c> of a resume: docs/HOP-DONG-XI-TO.md §3.2).
    /// </summary>
    public static TimeSpan BarLeft(TimeSpan clockLeft) =>
        clockLeft <= TurnMargin ? TimeSpan.Zero : clockLeft - TurnMargin < TurnBar ? clockLeft - TurnMargin : TurnBar;
}
