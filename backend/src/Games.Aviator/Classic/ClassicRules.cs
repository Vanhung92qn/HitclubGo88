namespace Games.Aviator.Classic;

/// <summary>
/// What is Classic's own in Aviator's rules: the plain plane of the gen-B clients (Go88, Hitclub), no feathers, no sky of events
/// (docs/cong/go88/HOP-DONG-AVIATOR.md §1; the owner's A20 and its correction, "tàu bay 1,000X sẽ Nổ Hũ"; the lead settled the rest
/// 2026-12-14, §15 of the contract). Its curve to ×2,000, its schedule, ordinary rounds held at ×900, and a jackpot that pops only when
/// the admin asks, the plane then flying past ×1,000 (<see cref="ClassicJackpotFlight"/>).
/// </summary>
public static class ClassicRules
{
    /// <summary>The gen-B clients' plain plane (Go88, Hitclub; client gid 221): no feathers, a jackpot past ×1,000. 2000 + 506.</summary>
    public const short GameId = 2506;

    /// <summary>
    /// The client's curve: <c>calHeSo(t)</c> is <c>Math.pow(Math.E, 6e-5 * t)</c>, t the milliseconds flown (Go88's
    /// T651/AviatorController.ts:645-647; Hitclub's AviatorController is the same). That is e^(0.06 · s) with no damping, written
    /// into the client (no <c>gsr</c>). The client sets no cap (<c>setStringHeSo</c>, AC:598-620); the version's is ×2,000 (the lead's
    /// question 1), reached after 126.682 s of flight.
    /// </summary>
    public static RateCurve Curve { get; } = new(speedPerSecond: 0.06, dampingPerSecond: 0, cap: RateCurve.Ceiling);

    /// <summary>
    /// The lead's question 5: betting 8 s (the <c>tFB</c> the client counts), 1 s from betting's close to the flight (the client has no
    /// take-off animation), 1 s from the crash (100007) to the round's end (100016), 3 s of rest before the next round (100005).
    /// </summary>
    public static RoundSchedule Schedule { get; } = new(
        betting: TimeSpan.FromSeconds(8),
        takeOff: TimeSpan.FromSeconds(1),
        crashToEnd: TimeSpan.FromSeconds(1),
        rest: TimeSpan.FromSeconds(3));

    /// <summary>
    /// ×900, the most an ordinary round flies (the lead's question 2 (i)): the client lights its jackpot past ×1,000 on its own clock
    /// (AC:140, 608-610), and runs on up to a second past a crash before the 100007 tells it (×1.0618 at most: ×955.6), so no ordinary
    /// round ever lights it. A draw at or above ×900 crashes at ×900: 0.97 / 900 = 0.1078 % of the rounds.
    /// </summary>
    public const int OrdinaryCeiling = 90_000;

    /// <summary>
    /// How much longer a round that popped rests: the next round's 100005 cuts the client's jackpot short (AC:258), whose congratulation
    /// plays about 3.1 s and "Thắng hũ" 3.25 s (AC:716-724, 738-756). The contract's §8, 4 s.
    /// </summary>
    public static TimeSpan JackpotRest { get; } = TimeSpan.FromSeconds(4);

    /// <summary>
    /// Classic as the family's store plays it: its curve, its schedule, ordinary rounds held at <see cref="OrdinaryCeiling"/>, and a
    /// jackpot whose round crashes no sooner than <see cref="ClassicJackpotFlight.CrashFloor"/>, resting <see cref="JackpotRest"/> longer,
    /// its open bets LOST at the crash as its client paints them (LUB:172-183; IUB:57-65, 101-107; the lead's question 4).
    /// </summary>
    public static AviatorVersion Version { get; } = new(
        Curve,
        Schedule,
        OrdinaryCeiling,
        new AviatorJackpotRule((crashRate, _) => ClassicJackpotFlight.Crash(crashRate), JackpotRest, openBetsWinAtCrash: false));
}
