namespace Games.Sicbo;

/// <summary>The client's five phases, numbered as its state machine numbers them (GameState3979.ts:24-52).</summary>
public enum SicboPhase
{
    Start = 0,
    Betting = 1,
    EndBetting = 2,
    ShowResult = 3,
    Finish = 4,
}

/// <summary>A phase as the client is told it: <c>cs = "phase:st:nt"</c>, both times absolute (BTGameState.ts:1803-1813).</summary>
public readonly record struct PhaseWindow(SicboPhase Phase, DateTimeOffset Starts, DateTimeOffset DeclaredEnd);

/// <summary>
/// How long each phase of a round lasts, copied into the round's row when it opens: the round keeps the schedule it was
/// opened with. <see cref="Measured"/> is the live game's, measured over 14 rounds on 2026-10-11 (docs/HOP-DONG-SICBO.md §7).
/// The "declared" lengths are what the client is told as a phase's end (<c>nt</c>): the live game declares betting 35 s and
/// the lock 8 s, and moves on after 32 s and 3.05 s — the client counts down to the declared end.
/// </summary>
public sealed record RoundSchedule
{
    public RoundSchedule(
        TimeSpan start,
        TimeSpan betting,
        TimeSpan declaredBetting,
        TimeSpan locked,
        TimeSpan declaredLocked,
        TimeSpan reveal,
        TimeSpan revealWithBonus,
        TimeSpan finish)
    {
        Positive(start, nameof(start));
        Positive(betting, nameof(betting));
        Positive(locked, nameof(locked));
        Positive(reveal, nameof(reveal));
        Positive(revealWithBonus, nameof(revealWithBonus));
        Positive(finish, nameof(finish));
        if (declaredBetting < betting || declaredLocked < locked)
        {
            throw new ArgumentException("A declared end is never before the phase really ends.");
        }

        Start = start;
        Betting = betting;
        DeclaredBetting = declaredBetting;
        Locked = locked;
        DeclaredLocked = declaredLocked;
        Reveal = reveal;
        RevealWithBonus = revealWithBonus;
        Finish = finish;
    }

    public static RoundSchedule Measured { get; } = new(
        start: TimeSpan.FromSeconds(5),
        betting: TimeSpan.FromSeconds(32),
        declaredBetting: TimeSpan.FromSeconds(35),
        locked: TimeSpan.FromMilliseconds(3_050),
        declaredLocked: TimeSpan.FromSeconds(8),
        reveal: TimeSpan.FromSeconds(10),
        revealWithBonus: TimeSpan.FromSeconds(22),
        finish: TimeSpan.FromSeconds(8));

    public TimeSpan Start { get; }

    public TimeSpan Betting { get; }

    public TimeSpan DeclaredBetting { get; }

    public TimeSpan Locked { get; }

    public TimeSpan DeclaredLocked { get; }

    public TimeSpan Reveal { get; }

    /// <summary>A round with a bonus shows its result longer: the toad's animation (22 s live, against 10).</summary>
    public TimeSpan RevealWithBonus { get; }

    public TimeSpan Finish { get; }

    /// <summary>The instants of a round that opens at <paramref name="opensAt"/>.</summary>
    public RoundTimes TimesFrom(DateTimeOffset opensAt, bool hasBonus)
    {
        var betting = opensAt + Start;
        var closes = betting + Betting;
        var reveals = closes + Locked;
        var settles = reveals + (hasBonus ? RevealWithBonus : Reveal);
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
    /// <summary>The phase at <paramref name="now"/>, with what the client is told of it; Finish lasts until the next round opens.</summary>
    public PhaseWindow PhaseAt(DateTimeOffset now, RoundSchedule schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        if (now < Betting)
        {
            return new PhaseWindow(SicboPhase.Start, Opens, Betting);
        }

        if (now < Closes)
        {
            return new PhaseWindow(SicboPhase.Betting, Betting, Betting + schedule.DeclaredBetting);
        }

        if (now < Reveals)
        {
            return new PhaseWindow(SicboPhase.EndBetting, Closes, Closes + schedule.DeclaredLocked);
        }

        return now < Settles
            ? new PhaseWindow(SicboPhase.ShowResult, Reveals, Settles)
            : new PhaseWindow(SicboPhase.Finish, Settles, Ends);
    }
}
