namespace Games.Blackjack;

/// <summary>
/// How long each phase of a round lasts, against what the client animates (docs/HOP-DONG-BLACKJACK.md §5,
/// docs/THIET-KE-BLACKJACK.md §6). The client's bars are written into it: a server that moves on before them leaves it behind,
/// and a 1000 that arrives before the client has cleared the table is overwritten (…FullScreenGameView.ts:424-431).
/// </summary>
public static class BlackjackClock
{
    /// <summary>The betting bar: the client scales its fill by 10 s (…FullScreenGameView.ts:641, 663).</summary>
    public static readonly TimeSpan Betting = TimeSpan.FromSeconds(10);

    /// <summary>The checking bar the client starts by itself once the deal is over (:1105, 7 s written in).</summary>
    public static readonly TimeSpan CheckingBar = TimeSpan.FromSeconds(7);

    /// <summary>A turn: <c>tft</c> of 202 (owner 2026-11-01, Q7).</summary>
    public static readonly TimeSpan Turn = TimeSpan.FromSeconds(15);

    /// <summary>What a turn lasts past its bar: the server never moves before the bar the client shows has run out.</summary>
    public static readonly TimeSpan TurnMargin = TimeSpan.FromSeconds(1);

    /// <summary>What the client holds the results for once they are shown, before it clears the table (:424-431).</summary>
    public static readonly TimeSpan ResultsShown = TimeSpan.FromSeconds(5.5);

    private static readonly TimeSpan CheckingMargin = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan ResultMargin = TimeSpan.FromSeconds(1);

    /// <summary>The time a dealt card takes on the dealer's side of the table (<c>_timeToDelayBetweenDealingCardTurn</c>, :103).</summary>
    private static readonly TimeSpan OneCard = TimeSpan.FromSeconds(1);

    /// <summary>The deal's animation for <paramref name="entries"/> entries of <c>ps</c>, the dealer's included (:1056).</summary>
    public static TimeSpan DealAnimation(int entries) => TimeSpan.FromSeconds(1.6 + 0.5 + (0.18 * ((2 * entries) - 1)) + 0.9);

    /// <summary>From the 1003 until the first turn: the deal, then the client's bar.</summary>
    public static TimeSpan Checking(int entries) => DealAnimation(entries) + CheckingBar + CheckingMargin;

    /// <summary>
    /// From the 1012 until the next round may open: <paramref name="lastMove"/> (what <c>previousTurn</c> of its <c>fP</c> takes), the
    /// dealer's cards turned one by one, the results held, and — a round that ended with no 1003 — the deal the 1012 animates first (:338-352).
    /// </summary>
    public static TimeSpan Results(int dealerCards, int lastMoveCards, int? dealtInTheEnd)
    {
        var turned = OneCard * Math.Max(dealerCards - 1, 0);
        var lastMove = OneCard * lastMoveCards;
        var deal = dealtInTheEnd is { } entries ? DealAnimation(entries) : TimeSpan.Zero;
        return OneCard + deal + lastMove + turned + OneCard + ResultsShown + ResultMargin;
    }
}
