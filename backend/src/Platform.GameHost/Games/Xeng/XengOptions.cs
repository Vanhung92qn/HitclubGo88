using Games.Xeng;

namespace Platform.GameHost.Games.Xeng;

/// <summary>
/// What a Xèng version's rounds are played under (docs/THIET-KE-XENG.md §4.1–4.2, approved 2026-11-05): its gid, the schedule, the
/// minimum, the per-gate limits and the chips. Copied into each round's row when it opens, where it matters for money (the minimum,
/// the schedule). Not configurable: nobody asked for it, and a change is a decision.
/// </summary>
internal sealed record XengOptions(short GameId, RoundSchedule Schedule, long MinimumStake, GateLimits Limits, IReadOnlyList<long> Chips)
{
    /// <summary>
    /// Xèng Tài Xỉu, gid 404: 3 / 25 / 2 s, then 8 s of light (+3 s a LUCKY pick) and 7 s of payouts (14 s on JACKPOT); from 1,000;
    /// 50 M a picture gate, 200 M on Tài and on Xỉu; the client's own chips (Config3985.ts:46-52 <c>rob</c>).
    /// </summary>
    public static XengOptions TaiXiu { get; } = new(
        404,
        RoundSchedule.Approved,
        RoundRules.StakeUnit,
        GateLimits.Approved,
        [1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 2_000_000, 5_000_000, 10_000_000, 50_000_000]);
}
