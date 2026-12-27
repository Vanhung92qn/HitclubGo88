namespace Games.RussianRoulette;

/// <summary>
/// Russian Roulette's one version so far, the Hitclub and Go88 vgmn_98 (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md): its code lives in
/// the family's layer until a second version comes (CLAUDE.md §2), and then moves to a folder of its own with this id.
/// </summary>
public static class RussianRouletteGame
{
    /// <summary>
    /// The canonical id (docs/cong/README.md §5): the lease, the switch, the jackpot pool and the levers are the game's. A new
    /// family's, 601-999 — under the table pools' (4096) and the house rooms' (4700) limits.
    /// </summary>
    public const short GameId = 611;

    /// <summary>The id the clients know the game by (<c>vgmn_98</c>, the lobby tile and the bet history's filter).</summary>
    public const int ClientGameId = 98;
}
