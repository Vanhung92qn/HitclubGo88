namespace Games.Aviator.SunPhung;

/// <summary>
/// The flight of a Sun Phung round that pops the jackpot (docs/THIET-KE-AVIATOR.md §17, J4–J5): its sky has five feathers
/// (<see cref="SunPhungFlightScript.Of(long, bool)"/>), and its bird lives long enough after the fifth for the client's jackpot to play — the
/// feather flies to the bird in 1.5 s and to its slot in 0.3 s, then the jackpot starts (AviatorConstant.ts:45-47;
/// AviatorJackpotObject.ts:201-221). The crash point is the drawn one, raised to that floor when it comes earlier. Pure.
/// </summary>
public static class SunPhungJackpotFlight
{
    /// <summary>How long the bird flies on after the fifth feather, at least, before it may crash.</summary>
    public const int LeadMs = 3_000;

    /// <summary>The lowest crash point the popping sky allows: one hundredth past the rate <see cref="LeadMs"/> after its fifth feather.</summary>
    public static int CrashFloor(SunPhungFlightScript script)
    {
        ArgumentNullException.ThrowIfNull(script);
        var fifth = script.FifthFeatherMs ?? throw new ArgumentException("A sky that pops the jackpot has five feathers.", nameof(script));
        return Math.Min(SunPhungRules.Curve.AtMs(fifth + LeadMs) + 1, SunPhungRules.Curve.Cap);
    }

    /// <summary>The crash of a popping round: <paramref name="drawn"/>, or the floor of its sky when that is higher.</summary>
    public static int Crash(int drawn, SunPhungFlightScript script) => Math.Max(drawn, CrashFloor(script));
}
