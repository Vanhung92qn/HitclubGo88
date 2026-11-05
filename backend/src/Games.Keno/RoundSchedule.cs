namespace Games.Keno;

/// <summary>
/// The client's five phases, numbered as its state machine numbers them (GameState3995.ts:43-71): Keno has a result phase of its own (3),
/// unlike Roulette — the balls fall there (<c>pse</c>), the money comes with phase 4 (<c>pfe</c>).
/// </summary>
public enum KenoPhase
{
    Start = 0,
    Betting = 1,
    EndBetting = 2,
    ShowResult = 3,
    Finish = 4,
}

/// <summary>A phase as the client is told it: <c>cs = "phase:st:nt"</c>, both times absolute.</summary>
public readonly record struct PhaseWindow(KenoPhase Phase, DateTimeOffset Starts, DateTimeOffset DeclaredEnd);

/// <summary>
/// How long each phase of a round lasts, copied into the round's row when it opens. No live measurement exists, so <see cref="Approved"/>
/// is fitted to the client and approved by the owner (2026-11-05, docs/THIET-KE-KENO.md §4.2): the result phase lasts the client's whole
/// fall of the ten balls — 21 s (Config3995.ts TOTAL_TIME_SHOW_BALL_RESULT; ShowResultState3995.ts:52) — and a second; the finish its 4.25 s of
/// chips and amounts with room to spare. The client stops betting 1 s before the end it is told (GameState3995.ts:78-80); the server takes
/// bets and tickets until that end.
/// </summary>
public sealed record RoundSchedule
{
    public RoundSchedule(TimeSpan start, TimeSpan betting, TimeSpan locked, TimeSpan showing, TimeSpan finish)
    {
        Positive(start, nameof(start));
        Positive(betting, nameof(betting));
        Positive(locked, nameof(locked));
        Positive(showing, nameof(showing));
        Positive(finish, nameof(finish));
        Start = start;
        Betting = betting;
        Locked = locked;
        Showing = showing;
        Finish = finish;
    }

    /// <summary>5 s start · 35 s betting · 3 s lock · 22 s of balls · 8 s finish: 73 s a round.</summary>
    public static RoundSchedule Approved { get; } = new(
        start: TimeSpan.FromSeconds(5),
        betting: TimeSpan.FromSeconds(35),
        locked: TimeSpan.FromSeconds(3),
        showing: TimeSpan.FromSeconds(22),
        finish: TimeSpan.FromSeconds(8));

    public TimeSpan Start { get; }

    public TimeSpan Betting { get; }

    public TimeSpan Locked { get; }

    public TimeSpan Showing { get; }

    public TimeSpan Finish { get; }

    /// <summary>The instants of a round that opens at <paramref name="opensAt"/>.</summary>
    public RoundTimes TimesFrom(DateTimeOffset opensAt)
    {
        var betting = opensAt + Start;
        var closes = betting + Betting;
        var reveals = closes + Locked;
        var settles = reveals + Showing;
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
/// A round's instants: phase 0 from <see cref="Opens"/>, betting from <see cref="Betting"/> until <see cref="Closes"/> — the balls are drawn
/// then, in the lock's transaction —, the lock until <see cref="Reveals"/>, when the balls go out; they fall until <see cref="Settles"/>,
/// when the money moves and phase 4 begins; the round is over at <see cref="Ends"/>.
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
            return new PhaseWindow(KenoPhase.Start, Opens, Betting);
        }

        if (now < Closes)
        {
            return new PhaseWindow(KenoPhase.Betting, Betting, Closes);
        }

        if (now < Reveals)
        {
            return new PhaseWindow(KenoPhase.EndBetting, Closes, Reveals);
        }

        return now < Settles
            ? new PhaseWindow(KenoPhase.ShowResult, Reveals, Settles)
            : new PhaseWindow(KenoPhase.Finish, Settles, Ends);
    }
}
