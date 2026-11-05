using Games.Keno;

namespace Platform.GameHost.Games.Keno;

/// <summary>
/// What a Keno version's rounds are played under (docs/THIET-KE-KENO.md §4.1–4.2, approved 2026-11-05): its gid, the schedule, the side gates'
/// minimum and the limits. Copied into each round's row when it opens, where it matters for money (the minimum, the schedule). Not
/// configurable: nobody asked for it, and a change is a decision.
/// </summary>
internal sealed record KenoOptions(short GameId, RoundSchedule Schedule, long MinimumStake, GateLimits Limits)
{
    /// <summary>Gid 415: 5 / 35 / 3 / 22 / 8 s, side bets from 1,000, the limits of §4.1 (tickets from 10,000 by the rules).</summary>
    public static KenoOptions Approved { get; } = new(415, RoundSchedule.Approved, RoundRules.StakeUnit, GateLimits.Approved);
}
