using Platform.Protocol.Catte;

namespace Platform.GameHost.Games.Catte;

/// <summary>
/// How long Catte asks the frame to wait (docs/cong/go88/HOP-DONG-CATTE.md §13). Every number is the client's own time and a margin
/// after it, as Tiến Lên's and Phỏm's: the server moves for a seat AFTER the bar its page draws has run out. CC =
/// subgames/catte/scripts/T017/CatteController.ts of Go88 (Hitclub's T016, same lines).
/// </summary>
internal static class CatteClock
{
    /// <summary>
    /// A turn, from the 1802 that gives it: the page waits 2 s at most before it shows the turn (0.5 s within a round, 2 s when a round
    /// ends, CC:184-188, :250-252), then counts <c>timeForTurn − 2</c> = 18 s (CC:58, :265); one second of margin after it.
    /// </summary>
    public static readonly TimeSpan Turn = TimeSpan.FromSeconds(21);

    /// <summary>
    /// The deal: the page lets the cards fly (about 1.4 s, CC:126-175) and holds a 1802 that comes sooner until they have (CC:178-179).
    /// </summary>
    public static readonly TimeSpan DealAnimation = TimeSpan.FromSeconds(2);

    /// <summary>The first turn of a round: the deal, then a turn.</summary>
    public static readonly TimeSpan FirstTurn = DealAnimation + Turn;

    /// <summary><c>tfeg</c>: how long the page shows the money of a result (CC:571-573), told in every snapshot — Tiến Lên's 5 s.</summary>
    public static readonly TimeSpan ResultDisplay = TimeSpan.FromMilliseconds(5_000);

    /// <summary><c>tfegTb</c>: how long the page shows a result of round 6 (CC:574), told in every snapshot (<see cref="CatteWire.ShowdownResultMilliseconds"/>).</summary>
    public static readonly TimeSpan ShowdownDisplay = TimeSpan.FromMilliseconds(CatteWire.ShowdownResultMilliseconds);

    /// <summary>What the table waits after the page's result before it may deal again.</summary>
    public static readonly TimeSpan ResultMargin = TimeSpan.FromMilliseconds(1_500);

    /// <summary>Each seat of round 6 the page turns over, one after the other (CC:329-336, :431-441).</summary>
    public static readonly TimeSpan PerShowdownSeat = TimeSpan.FromSeconds(2);

    /// <summary>The early end after round 4: the page shows its "GietTung" for 4 s before the money (CC:407-419).</summary>
    public static readonly TimeSpan LastStandingShow = TimeSpan.FromSeconds(4);

    /// <summary>
    /// The result phase of an instant win: the page deals the hands itself and empties its queue at <c>max(9.5 s, tfeg + ~4.7 s)</c>
    /// (CC:316-319, :367-375) — 11.5 s with the margin.
    /// </summary>
    public static readonly TimeSpan InstantWinResultPhase = TimeSpan.FromMilliseconds(11_500);

    /// <summary>The result phase of an early end after round 4: <c>tfeg</c> + 4 s, and the margin.</summary>
    public static readonly TimeSpan LastStandingResultPhase = ResultDisplay + LastStandingShow + ResultMargin;

    /// <summary>The result phase of a round played to round 6 by <paramref name="showing"/> seats: <c>tfegTb</c> + 2 s a seat, and the margin.</summary>
    public static TimeSpan ShowdownResultPhase(int showing)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(showing, 2);
        return ShowdownDisplay + (PerShowdownSeat * showing) + ResultMargin;
    }
}
