using Games.Sicbo;

namespace Platform.GameHost.Games.Sicbo;

/// <summary>
/// What Sicbo's rounds are played under (docs/THIET-KE-SICBO.md §4.1–4.2, approved 2026-10-11): the live game's schedule,
/// minimum and per-gate limits, and the approved bonus. Copied into each round's row when it opens, where it matters
/// for money (the minimum, the schedule, the result). Not configurable: nobody asked for it, and a change is a decision.
/// </summary>
internal sealed record SicboOptions(RoundSchedule Schedule, long MinimumStake, GateLimits Limits, BonusOdds Bonus)
{
    public static SicboOptions Production { get; } = new(RoundSchedule.Measured, 1_000, GateLimits.Measured, BonusOdds.Approved);
}
