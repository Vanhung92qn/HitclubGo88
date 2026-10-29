namespace Games.RongHo;

/// <summary>A round's phases. The client counts a 17 s bet window from 2.5 s after START_GAME and shows the cards on
/// FINISH_GAME; the narrator maps these to its frames (docs/HOP-DONG-RONG-HO.md §6).</summary>
public enum RongHoPhase
{
    Start = 0,
    Betting = 1,
    Locked = 2,
    Result = 3,
    Finish = 4,
}

/// <summary>A phase as the client is shown it: when it started and the end it is counting down to.</summary>
public readonly record struct PhaseWindow(RongHoPhase Phase, DateTimeOffset Starts, DateTimeOffset DeclaredEnd);

/// <summary>
/// How long each phase of a round lasts, copied into the round's row when it opens: the round keeps the schedule it was
/// opened with. On START_GAME the client plays its "versus" animation and, 2.5 s later, counts a hard-coded 17 s with
/// betting on (RHViewController.ts:1180-1193: scheduleOnce(…, 2.5), then startCountDown(17)) — so the start phase is 2.5 s.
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
    /// 32 s a round (no live measurement yet — tuned with the real client; docs/HOP-DONG-RONG-HO.md §6): betting from 2.5 s,
    /// as the client's countdown starts, to 20 s — half a second after the client stops at 19.5 s, so a bet sent as its
    /// countdown ends still lands —; the cards at 20.5 s; the money 4 s later, as the client has flipped both cards and
    /// shown the winner (FINISH_GAME → 2 s → Tiger's card → 0.87 s → Dragon's → 0.87 s, RHAnim.ts:222-245); the next
    /// round at 32 s, after the cards have faded (7 s after the winner shows, RHAnim.ts:354-376).
    /// </summary>
    public static RoundSchedule Default { get; } = new(
        start: TimeSpan.FromMilliseconds(2_500),
        betting: TimeSpan.FromMilliseconds(17_500),
        locked: TimeSpan.FromMilliseconds(500),
        reveal: TimeSpan.FromSeconds(4),
        finish: TimeSpan.FromMilliseconds(7_500));

    /// <summary>The client's own count of the bets, from 2.5 s after START_GAME (RHViewController.ts:1183).</summary>
    public static readonly TimeSpan ClientCountdown = TimeSpan.FromSeconds(17);

    public TimeSpan Start { get; }

    public TimeSpan Betting { get; }

    public TimeSpan Locked { get; }

    public TimeSpan Reveal { get; }

    public TimeSpan Finish { get; }

    /// <summary>The whole round, opening to the next round's opening.</summary>
    public TimeSpan Length => Start + Betting + Locked + Reveal + Finish;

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
/// lock until <see cref="Reveals"/> — when the cards are shown —, the result until <see cref="Settles"/> — when the money
/// moves and the finish begins — and the round is over at <see cref="Ends"/>.
/// </summary>
public readonly record struct RoundTimes(
    DateTimeOffset Opens,
    DateTimeOffset Betting,
    DateTimeOffset Closes,
    DateTimeOffset Reveals,
    DateTimeOffset Settles,
    DateTimeOffset Ends)
{
    /// <summary>
    /// When a client counting from START_GAME stops — <see cref="RoundSchedule.ClientCountdown"/> into the betting, never past
    /// the close: a table counts down to it, so that every client shows the same seconds.
    /// </summary>
    public DateTimeOffset CountdownEnds => Betting + RoundSchedule.ClientCountdown < Closes ? Betting + RoundSchedule.ClientCountdown : Closes;

    /// <summary>The phase at <paramref name="now"/>; Finish lasts until the next round opens.</summary>
    public PhaseWindow PhaseAt(DateTimeOffset now)
    {
        if (now < Betting)
        {
            return new PhaseWindow(RongHoPhase.Start, Opens, Betting);
        }

        if (now < Closes)
        {
            return new PhaseWindow(RongHoPhase.Betting, Betting, Closes);
        }

        if (now < Reveals)
        {
            return new PhaseWindow(RongHoPhase.Locked, Closes, Reveals);
        }

        return now < Settles
            ? new PhaseWindow(RongHoPhase.Result, Reveals, Settles)
            : new PhaseWindow(RongHoPhase.Finish, Settles, Ends);
    }
}
