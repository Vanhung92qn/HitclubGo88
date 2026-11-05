namespace Games.Xeng;

/// <summary>The client's five phases, numbered as its state machine numbers them (GameState3985.ts:51-79).</summary>
public enum XengPhase
{
    Start = 0,
    Betting = 1,
    EndBetting = 2,
    ShowResult = 3,
    Finish = 4,
}

/// <summary>A phase as the client is told it: <c>cs = "phase:st:nt"</c>, both times absolute.</summary>
public readonly record struct PhaseWindow(XengPhase Phase, DateTimeOffset Starts, DateTimeOffset DeclaredEnd);

/// <summary>
/// How long each phase of a round lasts. No live measurement exists; <see cref="Approved"/> is fitted to the client's show and
/// approved by the owner (Q6, 2026-11-05, docs/THIET-KE-XENG.md §4.2). Phase 3 is the light's run: the client spreads its plain
/// run over whatever is left after the stop's slow-down (≤ 1.3 s), 2 s per LUCKY pick and 1.4 s of rest (RollerSymbols3985.ts
/// 411-437), and a pick really takes up to 2.4 s (measured, A0) — so each pick gets 3 s. Phase 4 must last the client's queue of
/// payouts, about 5 s, about 11.5 s with the JACKPOT show (FinishState3985.ts; docs/HOP-DONG-XENG.md §7). The client stops
/// betting 1.5 s before the end it is told (GameState3985.ts:319-321); the server takes bets until that end.
/// </summary>
public sealed record RoundSchedule
{
    public RoundSchedule(
        TimeSpan start, TimeSpan betting, TimeSpan locked, TimeSpan show, TimeSpan perPick, TimeSpan finish, TimeSpan jackpotFinish)
    {
        Positive(start, nameof(start));
        Positive(betting, nameof(betting));
        Positive(locked, nameof(locked));
        Positive(show, nameof(show));
        Positive(perPick, nameof(perPick));
        Positive(finish, nameof(finish));
        Positive(jackpotFinish, nameof(jackpotFinish));
        Start = start;
        Betting = betting;
        Locked = locked;
        Show = show;
        PerPick = perPick;
        Finish = finish;
        JackpotFinish = jackpotFinish;
    }

    /// <summary>3 s start · 25 s betting · 2 s lock · 8 s show (+3 s a LUCKY pick) · 7 s finish (14 s on JACKPOT): 45 s to 54 s.</summary>
    public static RoundSchedule Approved { get; } = new(
        start: TimeSpan.FromSeconds(3),
        betting: TimeSpan.FromSeconds(25),
        locked: TimeSpan.FromSeconds(2),
        show: TimeSpan.FromSeconds(8),
        perPick: TimeSpan.FromSeconds(3),
        finish: TimeSpan.FromSeconds(7),
        jackpotFinish: TimeSpan.FromSeconds(14));

    public TimeSpan Start { get; }

    public TimeSpan Betting { get; }

    public TimeSpan Locked { get; }

    public TimeSpan Show { get; }

    public TimeSpan PerPick { get; }

    public TimeSpan Finish { get; }

    public TimeSpan JackpotFinish { get; }

    /// <summary>
    /// The instants of a round that opens at <paramref name="opensAt"/>, as a plain round's: its result is not drawn before the
    /// lock, so the settling and the end stand for a round without LUCKY or JACKPOT until then (<see cref="For"/>).
    /// </summary>
    public RoundTimes TimesFrom(DateTimeOffset opensAt)
    {
        var betting = opensAt + Start;
        var closes = betting + Betting;
        var reveals = closes + Locked;
        var settles = reveals + Show;
        return new RoundTimes(opensAt, betting, closes, reveals, settles, settles + Finish);
    }

    /// <summary>The instants of an opened round once its result is known: the same up to the reveal, the rest as long as it needs.</summary>
    public RoundTimes For(RoundTimes opened, RoundResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var settles = opened.Reveals + Show + (PerPick * result.Picks.Count);
        return opened with { Settles = settles, Ends = settles + (result.IsJackpot ? JackpotFinish : Finish) };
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
/// until <see cref="Reveals"/>, the light's run until <see cref="Settles"/> — when the money moves and phase 4 begins — and the
/// round is over at <see cref="Ends"/>.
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
            return new PhaseWindow(XengPhase.Start, Opens, Betting);
        }

        if (now < Closes)
        {
            return new PhaseWindow(XengPhase.Betting, Betting, Closes);
        }

        if (now < Reveals)
        {
            return new PhaseWindow(XengPhase.EndBetting, Closes, Reveals);
        }

        return now < Settles
            ? new PhaseWindow(XengPhase.ShowResult, Reveals, Settles)
            : new PhaseWindow(XengPhase.Finish, Settles, Ends);
    }
}
