namespace Games.BauCua;

/// <summary>A round's phases. The client counts a 20 s bet window on START_GAME and shows the result on FINISH_GAME; the
/// narrator maps these to its frames (docs/THIET-KE-BAU-CUA.md §4.2). No bonus phase: Bau Cua's standard bundle has none.</summary>
public enum BauCuaPhase
{
    Start = 0,
    Betting = 1,
    Locked = 2,
    Result = 3,
    Finish = 4,
}

/// <summary>A phase as the client is shown it: when it started and the end it is counting down to.</summary>
public readonly record struct PhaseWindow(BauCuaPhase Phase, DateTimeOffset Starts, DateTimeOffset DeclaredEnd);

/// <summary>
/// How long each phase of a round lasts, copied into the round's row when it opens: the round keeps the schedule it was
/// opened with. Tuned against the client (B.4): on START_GAME it shakes the dish for 3 s with betting off, then counts a
/// hard-coded 20 s with betting on (BauCuaController.startGame: delay(3), then startCountDown(20)) — so the start phase is
/// 3 s and the bet window 20 s, and the server takes bets exactly while the client counts. No bonus variant (unlike Sicbo).
/// </summary>
public sealed record RoundSchedule
{
    public RoundSchedule(TimeSpan start, TimeSpan betting, TimeSpan locked, TimeSpan reveal, TimeSpan finish)
    {
        Positive(start, nameof(start));
        Positive(betting, nameof(betting));
        Positive(locked, nameof(locked));
        Positive(reveal, nameof(reveal));
        Positive(finish, nameof(finish));
        Start = start;
        Betting = betting;
        Locked = locked;
        Reveal = reveal;
        Finish = finish;
    }

    /// <summary>
    /// The schedule, 32 s a round, as the live table plays (measured 2026-10-15, docs/THIET-KE-BAU-CUA.md §11; owner approved
    /// the same day): the result as the client's countdown ends — 23.5 s in, live 23.0 —, the payment 2 s after it — live
    /// 2.1 s —, the next round 6.5 s after that — live 7.0. A start of 1 s closed the bets 2 s before the client's countdown
    /// ended, refusing the last bets it let through; the half-second lock leaves the driver time to close before the reveal.
    /// </summary>
    public static RoundSchedule Default { get; } = new(
        start: TimeSpan.FromSeconds(3),
        betting: TimeSpan.FromSeconds(20),
        locked: TimeSpan.FromMilliseconds(500),
        reveal: TimeSpan.FromSeconds(2),
        finish: TimeSpan.FromMilliseconds(6_500));

    public TimeSpan Start { get; }

    public TimeSpan Betting { get; }

    public TimeSpan Locked { get; }

    public TimeSpan Reveal { get; }

    public TimeSpan Finish { get; }

    /// <summary>The instants of a round that opens at <paramref name="opensAt"/>.</summary>
    public RoundTimes TimesFrom(DateTimeOffset opensAt)
    {
        var betting = opensAt + Start;
        var closes = betting + Betting;
        var reveals = closes + Locked;
        var settles = reveals + Reveal;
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
/// lock until <see cref="Reveals"/>, the result until <see cref="Settles"/> — when the money moves and the finish begins —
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
    /// <summary>The phase at <paramref name="now"/>; Finish lasts until the next round opens.</summary>
    public PhaseWindow PhaseAt(DateTimeOffset now)
    {
        if (now < Betting)
        {
            return new PhaseWindow(BauCuaPhase.Start, Opens, Betting);
        }

        if (now < Closes)
        {
            return new PhaseWindow(BauCuaPhase.Betting, Betting, Closes);
        }

        if (now < Reveals)
        {
            return new PhaseWindow(BauCuaPhase.Locked, Closes, Reveals);
        }

        return now < Settles
            ? new PhaseWindow(BauCuaPhase.Result, Reveals, Settles)
            : new PhaseWindow(BauCuaPhase.Finish, Settles, Ends);
    }
}
