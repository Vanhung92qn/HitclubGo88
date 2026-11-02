using Platform.Protocol.SamLoc;

namespace Platform.GameHost.Games.SamLoc;

/// <summary>
/// How long Sâm Lốc asks the frame to wait (docs/THIET-KE-SAM-LOC.md §4; docs/HOP-DONG-SAM-LOC.md §7, §10). Every number is
/// the client's own time and a margin after it: the server acts AFTER what the client shows has run out, never while a
/// bar is still running. The frame owns the clock itself — a round only asks for one, by a token.
/// </summary>
internal static class SamLocClock
{
    /// <summary>The bar the client draws for a turn: a literal 20 s in its code (SamFullScreenGameView.ts:1379, 1389).</summary>
    public static readonly TimeSpan TurnBar = TimeSpan.FromMilliseconds(SamLocWire.TurnBarMilliseconds);

    /// <summary>What the server waits after a bar is empty before it acts for the seat or the table.</summary>
    public static readonly TimeSpan Margin = TimeSpan.FromMilliseconds(1_000);

    /// <summary>
    /// A turn: the same for every seat, with somebody behind it or not — a shorter one would tell the table which seat is
    /// absent. The first turn too: the deal animation is over by the time the asking ends.
    /// </summary>
    public static readonly TimeSpan Turn = TurnBar + Margin;

    /// <summary>
    /// The client's deal animation: the tenth card lands and the two Sâm buttons appear 1.42 s after the 700 (probe P1-a).
    /// The asking never ends before it — a 703 that comes earlier leaves the Sâm buttons up through the play (P1-b) —
    /// and the server keeps Tiến Lên's 2,500 ms for it.
    /// </summary>
    public static readonly TimeSpan DealAnimation = TimeSpan.FromMilliseconds(2_500);

    /// <summary>
    /// One step of the client's bar of the asking: it runs <c>round(seconds)</c> steps of 0.8 s and a last 0.8 s
    /// (SamFullScreenGameView.ts:1347-1354, 869-876), whatever a second is.
    /// </summary>
    public static readonly TimeSpan DeclareBarStep = TimeSpan.FromMilliseconds(800);

    /// <summary>The bar of the asking at a deal: <c>tfbs</c> of 10 s is ten steps and the last — empty 8.8 s after it starts (P1-a: 8.78–8.79 s).</summary>
    public static readonly TimeSpan DeclareBar = DeclareBarStep * (SamLocWire.DeclareBarMilliseconds / 1_000 + 1);

    /// <summary>The latest a bot answers the asking, from the deal: the bar nearly empty, as a person who took their time.</summary>
    public static readonly TimeSpan LatestAnswer = DealAnimation + DeclareBar - Margin;

    /// <summary>The latest the asking ends, from the deal: the animation, the bar, a margin — about 12.3 s.</summary>
    public static readonly TimeSpan AskingCeiling = DealAnimation + DeclareBar + Margin;

    /// <summary>
    /// The second clock of the asking, when the first (<see cref="DealAnimation"/>) ran out with seats yet to answer: what
    /// is left to <see cref="AskingCeiling"/>.
    /// </summary>
    public static readonly TimeSpan AskingRest = AskingCeiling - DealAnimation;

    /// <summary>
    /// <c>tfeg</c>: how long the client shows a result, told to it in every snapshot (the lead's decision L6: 5 s). From a
    /// 701 to the client waiting again: 5.36–5.40 s (probe P4).
    /// </summary>
    public static readonly TimeSpan ResultDisplay = TimeSpan.FromMilliseconds(5_000);

    /// <summary>What the table waits after the client's result display before it may deal again.</summary>
    public static readonly TimeSpan ResultMargin = TimeSpan.FromMilliseconds(1_500);

    /// <summary>The result phase of a round that was played.</summary>
    public static readonly TimeSpan ResultPhase = ResultDisplay + ResultMargin;

    /// <summary>After a win at the deal the client shows the result two seconds longer (<c>tfeg + 2</c>, SamFullScreenGameView.ts:1099).</summary>
    public static readonly TimeSpan InstantWinDisplay = TimeSpan.FromMilliseconds(2_000);

    /// <summary>
    /// The result phase of a win at the deal: the client first deals by itself from the 701 (SamFullScreenGameView.ts
    /// :823-830, 1282-1356), then shows the result for <c>tfeg</c> + 2 s — 8.80–8.81 s in all (probe P4).
    /// </summary>
    public static readonly TimeSpan InstantWinResultPhase = DealAnimation + ResultDisplay + InstantWinDisplay + ResultMargin;

    /// <summary>
    /// What is left of the turn bar the client draws, when so much is left of the turn's clock: the bar ends a margin
    /// before the clock does. (The frame says 20 s at the most.)
    /// </summary>
    public static TimeSpan TurnBarLeft(TimeSpan clockLeft) => clockLeft > Margin ? clockLeft - Margin : TimeSpan.Zero;

    /// <summary>
    /// <c>rmT</c> of a seat that comes back while the seats are asked, when so much is left of the asking: the most whole
    /// seconds whose bar — that many steps and the last — ends a margin before the asking does. (The frame says 10 s at
    /// the most.) Zero shows the buttons with an empty bar; the server still takes an answer until its clock runs out.
    /// </summary>
    public static TimeSpan DeclareBarLeft(TimeSpan askingLeft)
    {
        var steps = (askingLeft - Margin - DeclareBarStep).Ticks / DeclareBarStep.Ticks;
        return steps > 0 ? TimeSpan.FromSeconds(steps) : TimeSpan.Zero;
    }
}
