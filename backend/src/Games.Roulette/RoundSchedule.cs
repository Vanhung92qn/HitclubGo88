namespace Games.Roulette;

/// <summary>
/// The client's four phases, numbered as its state machine numbers them (GameState3959.ts:39-62). There is no 3: its table has no
/// entry for it, and a <c>cs</c> of 3 throws (BTGameStateTable.ts:108, 629). The result comes with phase 4.
/// </summary>
public enum RoulettePhase
{
    Start = 0,
    Betting = 1,
    EndBetting = 2,
    Finish = 4,
}

/// <summary>A phase as the client is told it: <c>cs = "phase:st:nt"</c>, both times absolute.</summary>
public readonly record struct PhaseWindow(RoulettePhase Phase, DateTimeOffset Starts, DateTimeOffset DeclaredEnd);

/// <summary>
/// How long each phase of a round lasts, copied into the round's row when it opens. No live measurement exists, so
/// <see cref="Approved"/> is fitted to the client and approved by the owner (2026-11-01, docs/THIET-KE-ROULETTE.md §4.2).
/// Phase 4 must last the client's whole show, or it skips the spinning ball (FinishState3959.ts:127): 28 s at most on a round
/// without the Wealth God (TIME_FINISH, Config3959.ts:191-214, docs/HOP-DONG-ROULETTE.md §6) plus a second. The client stops
/// betting 5 s before the end it is told (GameState3959.ts:95-97); the server takes bets until that end.
/// </summary>
public sealed record RoundSchedule
{
    public RoundSchedule(TimeSpan start, TimeSpan betting, TimeSpan locked, TimeSpan finish)
    {
        Positive(start, nameof(start));
        Positive(betting, nameof(betting));
        Positive(locked, nameof(locked));
        Positive(finish, nameof(finish));
        Start = start;
        Betting = betting;
        Locked = locked;
        Finish = finish;
    }

    /// <summary>5 s start · 35 s betting · 3 s lock · 29 s finish: 72 s a round.</summary>
    public static RoundSchedule Approved { get; } = new(
        start: TimeSpan.FromSeconds(5),
        betting: TimeSpan.FromSeconds(35),
        locked: TimeSpan.FromSeconds(3),
        finish: TimeSpan.FromSeconds(29));

    public TimeSpan Start { get; }

    public TimeSpan Betting { get; }

    public TimeSpan Locked { get; }

    public TimeSpan Finish { get; }

    /// <summary>The instants of a round that opens at <paramref name="opensAt"/>.</summary>
    public RoundTimes TimesFrom(DateTimeOffset opensAt)
    {
        var betting = opensAt + Start;
        var closes = betting + Betting;
        var settles = closes + Locked;
        return new RoundTimes(opensAt, betting, closes, settles, settles + Finish);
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
/// A round's instants: phase 0 from <see cref="Opens"/>, betting from <see cref="Betting"/> until <see cref="Closes"/>, the lock
/// until <see cref="Settles"/> — when the money moves, the result goes out and phase 4 begins — and the round is over at
/// <see cref="Ends"/>.
/// </summary>
public readonly record struct RoundTimes(
    DateTimeOffset Opens,
    DateTimeOffset Betting,
    DateTimeOffset Closes,
    DateTimeOffset Settles,
    DateTimeOffset Ends)
{
    /// <summary>The phase at <paramref name="now"/>, with the end the client is told; Finish lasts until the next round opens.</summary>
    public PhaseWindow PhaseAt(DateTimeOffset now)
    {
        if (now < Betting)
        {
            return new PhaseWindow(RoulettePhase.Start, Opens, Betting);
        }

        if (now < Closes)
        {
            return new PhaseWindow(RoulettePhase.Betting, Betting, Closes);
        }

        return now < Settles
            ? new PhaseWindow(RoulettePhase.EndBetting, Closes, Settles)
            : new PhaseWindow(RoulettePhase.Finish, Settles, Ends);
    }
}
