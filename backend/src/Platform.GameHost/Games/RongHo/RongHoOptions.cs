using Games.RongHo;

namespace Platform.GameHost.Games.RongHo;

/// <summary>
/// What Rồng Hổ's rounds are played under (docs/THIET-KE-RONG-HO.md §3-4): the client's gid, the schedule (32 s, tuned against
/// the client's own countdown), the minimum of one bet and each gate's cap (owner Q2: as Bầu Cua). Each round copies them
/// into its row when it opens; a change is a decision.
/// </summary>
internal sealed record RongHoOptions(short GameId, RoundSchedule Schedule, long MinimumStake, GateLimits Limits);
