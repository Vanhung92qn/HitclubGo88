namespace Games.RongHo.Ktek;

/// <summary>
/// A round's phases as the bundle numbers them (subgames/ktek_rng_3919/scripts/T367/GameDefine3919.js:5-11 STATES). 🔴 Four,
/// not the Dual version's five: there is no finish phase — the result phase runs until the next round opens. SQUEEZE_SHOW_RESULT
/// (100) is the client's own screen while a player turns a card over by hand; the server never sends it.
/// </summary>
public enum RongHoKtekPhase
{
    /// <summary>START: the table resets and the cards are dealt face down. No bet is taken.</summary>
    Start = 0,

    /// <summary>BETTING: the countdown the client shows, and the only phase a bet is taken in.</summary>
    Betting = 1,

    /// <summary>END_BETTING: the bets are locked while the round closes and settles.</summary>
    Locked = 2,

    /// <summary>SHOW_RESULT: the cards are turned over, the winners paid, the result added to the road.</summary>
    Result = 3,
}

/// <summary>A phase as the client is shown it: when it started and the end it is counting down to.</summary>
public readonly record struct RongHoKtekPhaseWindow(RongHoKtekPhase Phase, DateTimeOffset Starts, DateTimeOffset DeclaredEnd);

/// <summary>
/// How long each phase lasts, copied into the round's row when it opens: the round keeps the schedule it was opened with.
/// </summary>
public sealed record RongHoKtekSchedule
{
    public RongHoKtekSchedule(TimeSpan start, TimeSpan betting, TimeSpan locked, TimeSpan result)
    {
        Positive(start, nameof(start));
        Positive(betting, nameof(betting));
        Positive(locked, nameof(locked));
        Positive(result, nameof(result));
        Start = start;
        Betting = betting;
        Locked = locked;
        Result = result;
    }

    /// <summary>
    /// 37.5 s a round (docs/cong/go88/HOP-DONG-RONG-HO-3919.md §6): 3.5 s of dealing, the 17 s the client counts down, a 1 s
    /// lock while the round closes and settles, then 16 s of result — long enough for the squeeze animation a player who turns
    /// the cards over by hand sees, and for the road to update before the next round opens.
    /// </summary>
    public static RongHoKtekSchedule Default { get; } = new(
        start: TimeSpan.FromMilliseconds(3_500),
        betting: TimeSpan.FromSeconds(17),
        locked: TimeSpan.FromSeconds(1),
        result: TimeSpan.FromSeconds(16));

    public TimeSpan Start { get; }

    public TimeSpan Betting { get; }

    public TimeSpan Locked { get; }

    public TimeSpan Result { get; }

    /// <summary>The whole round, opening to the next round's opening.</summary>
    public TimeSpan Length => Start + Betting + Locked + Result;

    /// <summary>The instants of a round that opens at <paramref name="opensAt"/>.</summary>
    public RongHoKtekTimes TimesFrom(DateTimeOffset opensAt)
    {
        var betting = opensAt + Start;
        var closes = betting + Betting;
        var reveals = closes + Locked;
        return new RongHoKtekTimes(opensAt, betting, closes, reveals, reveals + Result);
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
/// lock until <see cref="Reveals"/> — when the cards are shown and the money has moved — and the round is over at
/// <see cref="Ends"/>, as the next one opens.
/// </summary>
public readonly record struct RongHoKtekTimes(
    DateTimeOffset Opens,
    DateTimeOffset Betting,
    DateTimeOffset Closes,
    DateTimeOffset Reveals,
    DateTimeOffset Ends)
{
    /// <summary>The phase at <paramref name="now"/>; the result phase lasts until the next round opens.</summary>
    public RongHoKtekPhaseWindow PhaseAt(DateTimeOffset now)
    {
        if (now < Betting)
        {
            return new RongHoKtekPhaseWindow(RongHoKtekPhase.Start, Opens, Betting);
        }

        if (now < Closes)
        {
            return new RongHoKtekPhaseWindow(RongHoKtekPhase.Betting, Betting, Closes);
        }

        return now < Reveals
            ? new RongHoKtekPhaseWindow(RongHoKtekPhase.Locked, Closes, Reveals)
            : new RongHoKtekPhaseWindow(RongHoKtekPhase.Result, Reveals, Ends);
    }
}
