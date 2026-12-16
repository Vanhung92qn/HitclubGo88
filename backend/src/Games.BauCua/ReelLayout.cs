namespace Games.BauCua;

/// <summary>
/// The slot reels a Bầu Cua version draws with its dice, kept on the round's row (game.baucua_round.reel1…reel4): what a jackpot pop
/// lays and what the round's history shows besides the dice. The value is the number of reels.
/// </summary>
public enum ReelLayout
{
    /// <summary>No reel: the classic version (12). A pop lays the asked gate's animal on all three dice.</summary>
    None = 0,

    /// <summary>Lộc Thú's slot machine (16): two reels. A pop lays the asked gate's animal on the three dice and both reels (V032).</summary>
    Two = 2,

    /// <summary>
    /// The generation-B clients' four mini-slot cells (2012, FourReels; docs/cong/go88/HOP-DONG-BAU-CUA.md §9): the jackpot pops when
    /// all four show one animal, the dice play no part (<see cref="FourReels.BauCuaFourReels"/>).
    /// </summary>
    Four = 4,
}
