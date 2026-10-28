using Games.Poker;
using Platform.Protocol.Poker;

namespace Platform.GameHost.Games.Poker;

/// <summary>
/// How long Poker asks the frame to wait (docs/HOP-DONG-POKER.md §10). Every number is the client's own time — read from its
/// code and measured by the probes (e2e/probes-poker P3, P5, P6) — and a margin after it: the server acts AFTER what the
/// client shows has run out, never while a bar is still running. The frame owns the clock itself — a round only asks for
/// one, by a token.
/// </summary>
internal static class PokerClock
{
    /// <summary>The bar the client draws for a turn: a literal 20 s in its code (AlonePokerFullScreenGameView.ts:889).</summary>
    public static readonly TimeSpan TurnBar = TimeSpan.FromMilliseconds(PokerWire.TurnBarMilliseconds);

    /// <summary>What the server waits after the bar is empty before it moves for the seat.</summary>
    public static readonly TimeSpan TurnMargin = TimeSpan.FromMilliseconds(1_000);

    /// <summary>A turn: the same for every seat, with somebody behind it or not — a shorter one would tell the table which seat is absent.</summary>
    public static readonly TimeSpan Turn = TurnBar + TurnMargin;

    /// <summary>What a page's animation may run later than its code says: the frame travels, a page draws late.</summary>
    public static readonly TimeSpan AnimationSlack = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// The turns' start after a flop: the three cards turned one after another, the turn given with the last
    /// (AlonePokerFullScreenGameView.ts:2387-2408: 0.65 s; probe P5 666-669 ms).
    /// </summary>
    public static readonly TimeSpan Flop = TimeSpan.FromMilliseconds(650) + AnimationSlack;

    /// <summary>The turn's start after the turn or the river: one card turned (0.49 s; probe P5 495-503 ms).</summary>
    public static readonly TimeSpan OneCard = TimeSpan.FromMilliseconds(490) + AnimationSlack;

    /// <summary>
    /// Between two streets the board runs out on, and from the last of them to the result: the cards turned, and a moment
    /// to see them (docs/HOP-DONG-POKER.md §7.3; probe P8).
    /// </summary>
    public static readonly TimeSpan RunOutStreet = TimeSpan.FromMilliseconds(1_500);

    /// <summary><c>tfeg</c>: how long the client shows a result, told to it in every snapshot (7 s; probe P6: cards cleared at 6.03 s, the table waiting at 7.03 s).</summary>
    public static readonly TimeSpan ResultDisplay = TimeSpan.FromMilliseconds(7_000);

    /// <summary>What the table waits after the client's result display before it invites the seats to the next round.</summary>
    public static readonly TimeSpan ResultMargin = TimeSpan.FromMilliseconds(1_500);

    /// <summary>The result phase of a round.</summary>
    public static readonly TimeSpan ResultPhase = ResultDisplay + ResultMargin;

    /// <summary><c>754.T</c>: the countdown from enough "ready" to the deal (15 s, as Liêng).</summary>
    public static readonly TimeSpan Countdown = TimeSpan.FromSeconds(15);

    /// <summary>
    /// The client's deal animation up to the first turn, for <paramref name="dealt"/> seats dealt in: 0.8 + 0.18 × (2n − 1) s
    /// on the page that deals last — the seat of the lowest number, and a page that watches (AlonePokerFullScreenGameView.ts:
    /// 2236-2251, 2310; probe P3: 1,353 ms for two seats, 2,069 ms for four).
    /// </summary>
    public static TimeSpan DealAnimation(int dealt) => TimeSpan.FromMilliseconds(800 + (180 * ((2 * dealt) - 1))) + AnimationSlack;

    /// <summary>The animation of a new street before its first turn.</summary>
    public static TimeSpan StreetAnimation(Street street) => street == Street.Flop ? Flop : OneCard;

    /// <summary>
    /// What is left of the bar the client draws, when so much is left of the turn's clock: the bar ends a margin before
    /// the clock does, and says 20 s at the most (<c>rmT</c> of a resume: docs/HOP-DONG-POKER.md §4.1).
    /// </summary>
    public static TimeSpan BarLeft(TimeSpan clockLeft) =>
        clockLeft <= TurnMargin ? TimeSpan.Zero : clockLeft - TurnMargin < TurnBar ? clockLeft - TurnMargin : TurnBar;
}
