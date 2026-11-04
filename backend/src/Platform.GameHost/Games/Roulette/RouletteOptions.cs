using Games.Roulette;

namespace Platform.GameHost.Games.Roulette;

/// <summary>
/// What a Roulette version's rounds are played under (docs/THIET-KE-ROULETTE.md §4.1–4.2, approved 2026-11-01): its gid, the schedule, the
/// minimum and the per-group limits. Copied into each round's row when it opens, where it matters for money (the minimum, the schedule). Not
/// configurable: nobody asked for it, and a change is a decision.
/// </summary>
internal sealed record RouletteOptions(short GameId, RoundSchedule Schedule, long MinimumStake, GateLimits Limits)
{
    /// <summary>3D, gid 427: 5 / 35 / 3 / 29 s, from 1,000, the limits of §4.1.</summary>
    public static RouletteOptions ThreeD { get; } = new(427, RoundSchedule.Approved, RoundRules.StakeUnit, GateLimits.Approved);
}
