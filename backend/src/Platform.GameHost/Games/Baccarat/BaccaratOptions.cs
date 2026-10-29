using Games.Baccarat;

namespace Platform.GameHost.Games.Baccarat;

/// <summary>
/// What a Baccarat version's rounds are played under (docs/THIET-KE-BACCARAT.md §4.1–4.2, approved 2026-10-28): its gid, the
/// schedule, the minimum and the per-gate limits. Copied into each round's row when it opens, where it matters for money (the
/// minimum, the schedule). Not configurable: nobody asked for it, and a change is a decision.
/// </summary>
internal sealed record BaccaratOptions(short GameId, RoundSchedule Schedule, long MinimumStake, GateLimits Limits)
{
    /// <summary>Kim Tài, gid 420: 9 / 25 / 3 / 6–12 / 8 s, from 1,000, Player and Banker to 1 billion, the rest to 120 million.</summary>
    public static BaccaratOptions KimTai { get; } = new(420, RoundSchedule.Approved, RoundRules.StakeUnit, GateLimits.Approved);
}
