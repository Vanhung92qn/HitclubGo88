namespace Games.Baccarat;

/// <summary>The client's five phases, numbered as its state machine numbers them (GameState3971.ts:22-49).</summary>
public enum BaccaratPhase
{
    Start = 0,
    Betting = 1,
    EndBetting = 2,
    ShowResult = 3,
    Finish = 4,
}

/// <summary>A phase as the client is told it: <c>cs = "phase:st:nt"</c>, both times absolute (BTGameState.ts:1803-1813).</summary>
public readonly record struct PhaseWindow(BaccaratPhase Phase, DateTimeOffset Starts, DateTimeOffset DeclaredEnd);

/// <summary>
/// How long each phase of a round lasts, copied into the round's row when it opens: the round keeps the schedule it was
/// opened with. No live measurement exists for this variant (unlike Sicbo), so <see cref="Approved"/> is fitted to the
/// client and approved by the owner (2026-10-28, docs/THIET-KE-BACCARAT.md §4.2): the start holds the client's face-down deal
/// (8 s, Config3971.ts TIME_DEAL_CARD_NORMAL_V2) and the MD5; betting is the rules image's 25 s; the result phase is the
/// client's full show of the coup (5 / 8 / 11 s for 4 / 5 / 6 cards, TOTAL_TIME_DEAL_CARD_V2) plus a second; the finish its
/// full payout (7 s, TOTAL_TIME_FINISH_V2) plus a second. The client is told each phase's real end — it stops betting on
/// its own 3 s before (BTGameStateTable.ts:79-81, 490-495); the server takes bets until the end it declared.
/// </summary>
public sealed record RoundSchedule
{
    public RoundSchedule(TimeSpan start, TimeSpan betting, TimeSpan locked, TimeSpan reveal, TimeSpan revealPerThirdCard, TimeSpan finish)
    {
        Positive(start, nameof(start));
        Positive(betting, nameof(betting));
        Positive(locked, nameof(locked));
        Positive(reveal, nameof(reveal));
        Positive(finish, nameof(finish));
        if (revealPerThirdCard < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(revealPerThirdCard), revealPerThirdCard, "A third card never shortens the show.");
        }

        Start = start;
        Betting = betting;
        Locked = locked;
        Reveal = reveal;
        RevealPerThirdCard = revealPerThirdCard;
        Finish = finish;
    }

    /// <summary>9 s start · 25 s betting · 3 s lock · 6 / 9 / 12 s result · 8 s finish: 51 to 57 s a round.</summary>
    public static RoundSchedule Approved { get; } = new(
        start: TimeSpan.FromSeconds(9),
        betting: TimeSpan.FromSeconds(25),
        locked: TimeSpan.FromSeconds(3),
        reveal: TimeSpan.FromSeconds(6),
        revealPerThirdCard: TimeSpan.FromSeconds(3),
        finish: TimeSpan.FromSeconds(8));

    public TimeSpan Start { get; }

    public TimeSpan Betting { get; }

    public TimeSpan Locked { get; }

    /// <summary>The result phase of a four-card coup.</summary>
    public TimeSpan Reveal { get; }

    /// <summary>What each third card adds to the result phase: the client deals and turns it.</summary>
    public TimeSpan RevealPerThirdCard { get; }

    public TimeSpan Finish { get; }

    /// <summary>The result phase of a coup of <paramref name="cardCount"/> cards (4, 5 or 6).</summary>
    public TimeSpan RevealFor(int cardCount) =>
        cardCount is >= 4 and <= 6
            ? Reveal + (RevealPerThirdCard * (cardCount - 4))
            : throw new ArgumentOutOfRangeException(nameof(cardCount), cardCount, "A coup has 4 to 6 cards.");

    /// <summary>
    /// The instants of a round that opens at <paramref name="opensAt"/> with a coup of <paramref name="cardCount"/> cards.
    /// Up to the reveal they do not depend on the coup — so a coup the admin replaces at the close moves only the settle and
    /// the end, and the client has been told nothing about either before the result phase begins.
    /// </summary>
    public RoundTimes TimesFrom(DateTimeOffset opensAt, int cardCount)
    {
        var betting = opensAt + Start;
        var closes = betting + Betting;
        var reveals = closes + Locked;
        var settles = reveals + RevealFor(cardCount);
        return new RoundTimes(opensAt, betting, closes, reveals, settles, settles + Finish);
    }

    private static void Positive(TimeSpan value, string name)
    {
        if (value <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(name, value, "A phase lasts some time.");
        }
    }
}

/// <summary>
/// A round's instants: phase 0 from <see cref="Opens"/>, betting from <see cref="Betting"/> until <see cref="Closes"/>, the
/// lock until <see cref="Reveals"/>, the result until <see cref="Settles"/> — when the money moves and phase 4 begins —
/// and the round is over at <see cref="Ends"/>.
/// </summary>
public readonly record struct RoundTimes(
    DateTimeOffset Opens,
    DateTimeOffset Betting,
    DateTimeOffset Closes,
    DateTimeOffset Reveals,
    DateTimeOffset Settles,
    DateTimeOffset Ends)
{
    /// <summary>The phase at <paramref name="now"/>, with the end the client is told; Finish lasts until the next round opens.</summary>
    public PhaseWindow PhaseAt(DateTimeOffset now)
    {
        if (now < Betting)
        {
            return new PhaseWindow(BaccaratPhase.Start, Opens, Betting);
        }

        if (now < Closes)
        {
            return new PhaseWindow(BaccaratPhase.Betting, Betting, Closes);
        }

        if (now < Reveals)
        {
            return new PhaseWindow(BaccaratPhase.EndBetting, Closes, Reveals);
        }

        return now < Settles
            ? new PhaseWindow(BaccaratPhase.ShowResult, Reveals, Settles)
            : new PhaseWindow(BaccaratPhase.Finish, Settles, Ends);
    }
}
