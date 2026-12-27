namespace Games.BauCua.Mini;

/// <summary>Bầu Cua Mini's identity, for every layer that names the game but not its wire (docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md).</summary>
public static class BauCuaMiniGame
{
    /// <summary>
    /// The canonical id (docs/cong/README.md §5): its rounds' <c>game_id</c>, its lease, its switch and its jackpot pool (V910).
    /// A version of the <c>BauCua</c> family, beside the classic 12, Lộc Thú 16, FourReels 2012 and Bonus 3012.
    /// </summary>
    public const short GameId = 4012;

    /// <summary>
    /// The one gate an operator's pop stands on (docs/THIET-KE-HU.md §4; the lead, 2026-12-27): a pop here is shared by each
    /// player's TOTAL stake in the round, not by an animal, so the ask names gate 0 — as every Aviator version's does.
    /// </summary>
    public const int JackpotGate = 0;
}
