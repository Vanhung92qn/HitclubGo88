namespace Games.RongHo.Ktek;

/// <summary>
/// A round's phases as the bundle numbers them (subgames/ktek_rng_3919/scripts/T367/GameDefine3919.js:5-11 STATES). 🔴 Four,
/// not five: there is no finish phase — the result phase runs until the next round opens. SQUEEZE_SHOW_RESULT (100) is the
/// client's own screen while a player turns a card over by hand; the server never sends it.
/// </summary>
public enum RongHoKtekPhase
{
    /// <summary>START: the table resets and the cards are dealt face down. No bet is taken.</summary>
    Start = 0,

    /// <summary>BETTING: the countdown the client shows, and the only phase a bet is taken in.</summary>
    Betting = 1,

    /// <summary>END_BETTING: the bets are locked while the round closes.</summary>
    Locked = 2,

    /// <summary>SHOW_RESULT: the cards are turned over, the winners paid, the result added to the road.</summary>
    Result = 3,
}

/// <summary>A phase as the client is shown it: when it started and the end it is counting down to (the frame's <c>nt</c>).</summary>
public readonly record struct RongHoKtekPhaseWindow(RongHoKtekPhase Phase, DateTimeOffset Starts, DateTimeOffset DeclaredEnd);

/// <summary>
/// The Ktek bundle's round on the family's <see cref="RoundSchedule"/>: the round row and the store are the family's, so the
/// six instants are too, and this is the ONE place they are read as the bundle's four phases. The family's reveal and finish
/// are both the bundle's phase 3 — the split inside them is the server's business (when the money moves), not something the
/// client is told.
/// </summary>
public static class RongHoKtekPhases
{
    /// <summary>
    /// 37.5 s a round (docs/cong/go88/HOP-DONG-RONG-HO-3919.md §6): 3.5 s of dealing, the 17 s the client counts down, a 1 s
    /// lock while the round closes, then 16 s of result — 5 s while the cards are turned over and the money moves, and 11 s
    /// more, long enough for the squeeze a player who turns them over by hand sees and for the road to update.
    /// </summary>
    public static RoundSchedule Schedule { get; } = new(
        start: TimeSpan.FromMilliseconds(3_500),
        betting: TimeSpan.FromSeconds(17),
        locked: TimeSpan.FromSeconds(1),
        reveal: TimeSpan.FromSeconds(5),
        finish: TimeSpan.FromSeconds(11));

    /// <summary>The whole round: 37.5 s.</summary>
    public static TimeSpan Length => Schedule.Length;

    /// <summary>The bundle's phase at <paramref name="now"/>, and the end its countdown runs to.</summary>
    public static RongHoKtekPhaseWindow PhaseAt(RoundTimes times, DateTimeOffset now)
    {
        if (now < times.Betting)
        {
            return new RongHoKtekPhaseWindow(RongHoKtekPhase.Start, times.Opens, times.Betting);
        }

        if (now < times.Closes)
        {
            return new RongHoKtekPhaseWindow(RongHoKtekPhase.Betting, times.Betting, times.Closes);
        }

        return now < times.Reveals
            ? new RongHoKtekPhaseWindow(RongHoKtekPhase.Locked, times.Closes, times.Reveals)
            : new RongHoKtekPhaseWindow(RongHoKtekPhase.Result, times.Reveals, times.Ends);
    }
}
