using Games.BauCua;

namespace Platform.GameHost.Games.BauCua;

/// <summary>
/// What a Bau Cua version's rounds are played under (docs/THIET-KE-BAU-CUA.md §4.1–4.2, owner approved 2026-10-15): its game
/// (the client's gid, the rounds' game_id), the schedule, the minimum and the per-gate limits. Copied into each round's row
/// when it opens, where it matters for money (the minimum, the schedule, the result). Not configurable: nobody asked for it,
/// and a change is a decision. No bonus (unlike Sicbo). <paramref name="Reels"/>: the version has Lộc Thú's slot machine — two
/// reels drawn at the open with the dice by the same cryptographic source and kept on the round's row (V032).
/// </summary>
internal sealed record BauCuaOptions(short GameId, RoundSchedule Schedule, long MinimumStake, GateLimits Limits, bool Reels = false);
