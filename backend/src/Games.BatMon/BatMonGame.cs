namespace Games.BatMon;

/// <summary>
/// Bát Môn's one version so far, the Hitclub and Go88 vgmn_99 (docs/cong/go88/HOP-DONG-BAT-MON.md): its code lives in the family's layer
/// until a second version comes (CLAUDE.md §2), and then moves to a folder of its own with this id.
/// </summary>
public static class BatMonGame
{
    /// <summary>
    /// The canonical id (docs/cong/README.md §5): the lease, the switch, the jackpot pool and the levers are the game's. A new family's,
    /// 601-999 — under the table pools' (4096) and the house rooms' (4700) limits.
    /// </summary>
    public const short GameId = 601;
}
