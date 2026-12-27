namespace Games.RongHo.Ktek;

/// <summary>
/// The values the Ktek bundle's version of Rồng Hổ is played with — the ONE place its game id, its board, its stakes and its
/// schedule live, so a round is never played under one set and settled under another.
/// </summary>
public static class RongHoKtekVariant
{
    /// <summary>
    /// Canonical id 2000 + 507 (docs/cong/README.md §5): the gen-B clients' Rồng Hổ, bundle <c>ktek_rng_3919</c>, scene R3919
    /// on the cc30 socket of Hitclub and Go88. 507 is the Dual bundle's version and 320 the Live one's — three versions, three
    /// ids, one family.
    /// </summary>
    public const short GameId = 2507;

    /// <summary>What its client calls the service in every frame and REST path (Config3919.js:19 <c>gameID</c>).</summary>
    public const string ServiceId = "3919";

    /// <summary>
    /// Seats at the one table (Config3919.js MAX_SEAT). Everybody else at the table is a watcher: the cc30 table seats the
    /// richest five of the people in the room, players and guests alike (<c>Cc30Table</c>).
    /// </summary>
    public const int Seats = 5;

    /// <summary>The least a gate takes from one player: the client's smallest chip (Config3919.js CHIP_VALUES).</summary>
    public const long MinimumStake = 1_000;

    /// <summary>The largest chip the client offers.</summary>
    public const long LargestChip = 50_000_000;

    /// <summary>The board: nineteen gates, one deck, no jackpot.</summary>
    public static IRongHoBoard Board => RongHoKtekBoard.Instance;

    /// <summary>
    /// The most one player may hold on each of the nineteen gates in one round — the client's <c>mxa</c>, and the list it
    /// builds its gate ids from, so every gate must be in it. The owner's flat cap, as the other table games use
    /// (100,000,000 a gate); the admin page may lower it per gate.
    /// </summary>
    public static GateLimits Limits { get; } = GateLimits.FlatOn(Board, 100_000_000);

    /// <summary>How long each phase lasts (the family's six instants; the bundle sees four phases).</summary>
    public static RoundSchedule Schedule => RongHoKtekPhases.Schedule;
}
