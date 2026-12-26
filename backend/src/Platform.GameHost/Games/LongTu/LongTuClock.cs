using Games.LongTu;
using Platform.Infrastructure.Games.LongTu;

namespace Platform.GameHost.Games.LongTu;

/// <summary>
/// Where a round stands at an instant of the DATABASE's clock: which turn is running, how many cards are face up, whether the cell is
/// still taking bets, and how long is left (contract §4). A round carries its own schedule in its row, so everything here is read off
/// <c>opens_at</c>, <c>closes_at</c> and <c>settles_at</c> — never off <see cref="RoundSchedule.Game"/>, which only says what a round
/// OPENS with.
/// <para>
/// 🔴 The same arithmetic as LongTuRoundStore's SQL (<c>TurnedNowSql</c>, <c>TakingBets</c>), so what a host shows and what the database
/// takes agree. It is still only what a host reckons: whether a request is taken is decided in its own transaction, on the database's own
/// clock. Here it buys a quick refusal and the frames' timings.
/// </para>
/// </summary>
internal static class LongTuClock
{
    /// <summary>How long one betting turn lasts: the betting time divided by the turns.</summary>
    public static TimeSpan Span(LongTuRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        return (round.SettlesAt - round.OpensAt) / RoundRules.Turns;
    }

    /// <summary>How long a turn stops taking bets before it ends (the wire's <c>tFD</c>).</summary>
    public static TimeSpan Denies(LongTuRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        return round.SettlesAt - round.ClosesAt;
    }

    /// <summary>
    /// How many cards each side has turned over at <paramref name="now"/>: one at the open and one more each turn gone by, never fewer
    /// than one or more than <see cref="RoundRules.Turns"/> — the fourth card is turned over by the result, not by the clock.
    /// </summary>
    public static int TurnedAt(LongTuRoundRecord round, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(round);
        var gone = (int)Math.Floor((now - round.OpensAt) / Span(round));
        return Math.Clamp(1 + gone, 1, RoundRules.Turns);
    }

    /// <summary>The betting turn <paramref name="now"/> falls in, 0 first.</summary>
    public static int TurnAt(LongTuRoundRecord round, DateTimeOffset now) => TurnedAt(round, now) - 1;

    /// <summary>When the turn <paramref name="now"/> falls in ends — when the next card is turned over, or when betting closes.</summary>
    public static DateTimeOffset TurnEndsAt(LongTuRoundRecord round, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(round);
        return round.OpensAt + (TurnedAt(round, now) * Span(round));
    }

    /// <summary>
    /// Whether the round takes bets at <paramref name="now"/>: open, and inside the running turn before its denied tail. The server's
    /// window is wider than the client's bar by the three seconds it spends dealing, so no tap the client allowed is ever refused here.
    /// </summary>
    public static bool TakesBets(LongTuRoundRecord round, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(round);
        return round.Status == LongTuRoundStatus.Open && now >= round.OpensAt && now < TurnEndsAt(round, now) - Denies(round);
    }

    /// <summary>
    /// Until when a settled round's result is shown: from there the table waits for the next round (<c>15022</c>, the wire's
    /// <c>tfS</c>), which opens at <see cref="LongTuRoundRecord.EndsAt"/>.
    /// <para>
    /// The row carries the round's own instants but not the split of its tail between the show and the wait, so the wait is the GAME's one
    /// setting (<see cref="RoundSchedule.Waits"/> of <see cref="RoundSchedule.Game"/>) — the only schedule this game opens rounds with.
    /// It decides when a frame goes out, never money.
    /// </para>
    /// </summary>
    public static DateTimeOffset ShowsUntil(LongTuRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        return round.EndsAt - RoundSchedule.Game.Waits;
    }

    /// <summary>Milliseconds from <paramref name="now"/> to <paramref name="until"/>, never below zero: a time for the wire.</summary>
    public static long MillisecondsTo(DateTimeOffset now, DateTimeOffset until) =>
        (long)Math.Max(0, Math.Round((until - now).TotalMilliseconds));
}
