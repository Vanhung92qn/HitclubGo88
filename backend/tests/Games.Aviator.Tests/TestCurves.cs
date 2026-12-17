using Games.Aviator.Classic;

namespace Games.Aviator.Tests;

/// <summary>
/// The caps and curves the tests name: Classic's cap, the family's ceiling, ×2,000; and a damped curve capped at ×100 with a version on it.
/// No game plays the damped one: the family's rules are tried on it where a damped climb, or a cap a smallint holds, matters.
/// </summary>
internal static class TestCurves
{
    /// <summary>×100: the cap of <see cref="Damped"/>.</summary>
    public const int Hundred = 10_000;

    public const int Classic = RateCurve.Ceiling;

    /// <summary>floor(100 · e^(0.058 · (1 − 0.0001 · s) · s)), held at ×100: it reaches the cap after 80.041 s of flight.</summary>
    public static RateCurve Damped { get; } = new(speedPerSecond: 0.058, dampingPerSecond: 0.0001, cap: Hundred);

    /// <summary>A version on <see cref="Damped"/>: Classic's schedule, its ordinary rounds flying to the cap, no jackpot.</summary>
    public static AviatorVersion DampedVersion { get; } = new(Damped, ClassicRules.Schedule, Hundred, jackpot: null);
}
