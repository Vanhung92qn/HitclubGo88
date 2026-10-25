namespace Games.XocDia;

/// <summary>
/// A round's phases, server-side. The client has no numbered state machine like cc30's; it reacts to START_GAME,
/// FINISH_GAME and PAY_MONEY and counts a betting timer down (XocDiaTuLinhGameView.ts: <c>startGame</c> plays the shake,
/// then <c>startCountDown(20)</c> opens betting; <c>IS_START</c> is the "betting open" flag).
/// </summary>
public enum XocDiaPhase
{
    /// <summary>The plate is shaken (cosmetic — the result is already drawn, the MD5 already published). Betting is not open.</summary>
    Shaking = 0,

    /// <summary>Players bet; <c>IS_START</c> is true.</summary>
    Betting = 1,

    /// <summary>Betting is closed, the plate not yet opened.</summary>
    Locked = 2,

    /// <summary>The plate is opened and the result shown.</summary>
    Revealing = 3,

    /// <summary>The money has moved; a pause before the next round opens.</summary>
    Finished = 4,
}

/// <summary>
/// How long each phase lasts, copied into the round's row when it opens (the round keeps the schedule it was opened with).
/// The result is drawn when the round OPENS, so nothing is chosen after bets are seen (CLAUDE.md rule 15). Betting is 20 s
/// (the owner chose it, 2026-10-15; the client hardcodes <c>startCountDown(20)</c>); the other lengths are estimates to tune
/// at runtime (the live Sunwin game cannot be measured from here — it blocks the VPS). All must be positive.
/// </summary>
public sealed record RoundSchedule
{
    public RoundSchedule(TimeSpan shaking, TimeSpan betting, TimeSpan locked, TimeSpan revealing, TimeSpan finish)
    {
        Shaking = Positive(shaking, nameof(shaking));
        Betting = Positive(betting, nameof(betting));
        Locked = Positive(locked, nameof(locked));
        Revealing = Positive(revealing, nameof(revealing));
        Finish = Positive(finish, nameof(finish));
    }

    /// <summary>Betting 20 s (the owner's choice); the rest are starting estimates to tune at runtime.</summary>
    public static RoundSchedule Default { get; } = new(
        shaking: TimeSpan.FromSeconds(3),
        betting: TimeSpan.FromSeconds(20),
        locked: TimeSpan.FromSeconds(2),
        revealing: TimeSpan.FromSeconds(5),
        finish: TimeSpan.FromSeconds(3));

    public TimeSpan Shaking { get; }

    public TimeSpan Betting { get; }

    public TimeSpan Locked { get; }

    public TimeSpan Revealing { get; }

    public TimeSpan Finish { get; }

    /// <summary>The instants of a round that opens at <paramref name="opensAt"/>.</summary>
    public RoundTimes TimesFrom(DateTimeOffset opensAt)
    {
        var bettingStarts = opensAt + Shaking;
        var closes = bettingStarts + Betting;
        var reveals = closes + Locked;
        var settles = reveals + Revealing;
        return new RoundTimes(opensAt, bettingStarts, closes, reveals, settles, settles + Finish);
    }

    private static TimeSpan Positive(TimeSpan value, string name) =>
        value > TimeSpan.Zero ? value : throw new ArgumentOutOfRangeException(name, value, "A phase lasts some time.");
}

/// <summary>
/// A round's instants: <see cref="XocDiaPhase.Shaking"/> from <see cref="Opens"/>, betting from <see cref="BettingStarts"/>
/// until <see cref="Closes"/>, the lock until <see cref="Reveals"/>, the result until <see cref="Settles"/> — when the money
/// moves — and the round is over at <see cref="Ends"/>.
/// </summary>
public readonly record struct RoundTimes(
    DateTimeOffset Opens,
    DateTimeOffset BettingStarts,
    DateTimeOffset Closes,
    DateTimeOffset Reveals,
    DateTimeOffset Settles,
    DateTimeOffset Ends)
{
    /// <summary>Whether a bet that arrives at <paramref name="now"/> is in the betting window.</summary>
    public bool TakesBetsAt(DateTimeOffset now) => now >= BettingStarts && now < Closes;

    /// <summary>The phase at <paramref name="now"/>; Finished lasts until the next round opens.</summary>
    public XocDiaPhase PhaseAt(DateTimeOffset now)
    {
        if (now < BettingStarts)
        {
            return XocDiaPhase.Shaking;
        }

        if (now < Closes)
        {
            return XocDiaPhase.Betting;
        }

        if (now < Reveals)
        {
            return XocDiaPhase.Locked;
        }

        return now < Settles ? XocDiaPhase.Revealing : XocDiaPhase.Finished;
    }
}
