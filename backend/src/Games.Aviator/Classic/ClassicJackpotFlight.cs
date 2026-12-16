namespace Games.Aviator.Classic;

/// <summary>
/// The flight of a Classic round that pops the jackpot (docs/cong/go88/HOP-DONG-AVIATOR.md §8, §15 question 2 (i)): the plane passes
/// ×1,000, the rate its client lights the jackpot at (<c>minOddToTriggerJackpot</c>, AC:140; <c>mOdd</c>), and flies on long enough for it
/// to be seen. Its crash is the one drawn — never held at the ordinary ceiling — raised to that floor when it comes earlier. Pure.
/// </summary>
public static class ClassicJackpotFlight
{
    /// <summary>×1,000: the rate past which the client lights the jackpot, the <c>mOdd</c> the server sends.</summary>
    public const int JackpotRate = 100_000;

    /// <summary>How long the plane flies on after ×1,000, at least, before it may crash: as Sun Phung's after its fifth feather.</summary>
    public const int LeadMs = 3_000;

    /// <summary>
    /// The lowest crash a popping round has: the rate <see cref="LeadMs"/> after the plane reaches ×1,000 — 115,130 ms, then 118,130 ms:
    /// ×1,197.27.
    /// </summary>
    public static int CrashFloor { get; } = ClassicRules.Curve.AtMs(ClassicRules.Curve.MsOf(JackpotRate) + LeadMs);

    /// <summary>The crash of a popping round: <paramref name="drawn"/>, or <see cref="CrashFloor"/> when that is higher.</summary>
    public static int Crash(int drawn) => Math.Max(drawn, CrashFloor);
}
