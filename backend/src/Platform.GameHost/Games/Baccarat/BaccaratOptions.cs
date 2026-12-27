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
    public static BaccaratOptions KimTai { get; } =
        new(BaccaratVariants.KimTaiGameId, RoundSchedule.Approved, RoundRules.StakeUnit, GateLimits.Approved);

    /// <summary>
    /// Baccarat Classic (the Ktek bundle <c>ktek_rng_3997</c>), gid 2420 (docs/cong/go88/HOP-DONG-BACCARAT-3997.md §5): the
    /// family's schedule and minimum, its own ceilings off the bundle's rules image — Player and Banker to 200 million, the
    /// rest to 60 million; and one deck, not eight (<see cref="Decks"/>).
    /// </summary>
    public static BaccaratOptions Classic { get; } =
        new(BaccaratVariants.ClassicGameId, RoundSchedule.Approved, RoundRules.StakeUnit, GateLimits.Classic);

    /// <summary>
    /// What a round of this version pays by, picked from its game id alone (<see cref="BaccaratVariants.PaytableOf"/>): the
    /// host, the narrator and the virtual table all read it here, so none of them can tell one table and pay by another.
    /// </summary>
    public Paytable Paytable { get; } = BaccaratVariants.PaytableOf(GameId);

    /// <summary>
    /// How many decks a round of this version is dealt from (<see cref="BaccaratVariants.DecksOf"/>): part of its odds, and
    /// read from the same place as its rates so the two are never mixed.
    /// </summary>
    public int Decks { get; } = BaccaratVariants.DecksOf(GameId);
}
