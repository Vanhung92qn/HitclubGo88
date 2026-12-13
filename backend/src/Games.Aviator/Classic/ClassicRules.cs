namespace Games.Aviator.Classic;

/// <summary>
/// What is Classic's own in Aviator's rules: the plain plane of the gen-B clients (Go88, Hitclub), no feathers, no sky of events. Its
/// curve, and no jackpot yet: the gen-B jackpot waits for the owner (docs/cong/SO-LUAT-NHOM-A.md, A20), so a store playing this
/// version feeds no pool, decides no ask and never pops.
/// </summary>
public static class ClassicRules
{
    /// <summary>
    /// The client's curve: <c>calHeSo(t)</c> is <c>Math.pow(Math.E, 6e-5 * t)</c>, t the milliseconds flown (Go88's
    /// T651/AviatorController.ts:645-647; Hitclub's AviatorController is the same). That is e^(0.06 · s) with no damping, written
    /// into the client (no <c>gsr</c>). It reaches the cap after 76.753 s of flight.
    /// </summary>
    public static RateCurve Curve { get; } = new(speedPerSecond: 0.06, dampingPerSecond: 0);

    /// <summary>Classic as the family's store plays it: its curve, and no jackpot.</summary>
    public static AviatorVersion Version { get; } = new(Curve, jackpot: null);
}
