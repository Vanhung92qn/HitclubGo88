namespace Games.XocDia.LiveSevenGates;

/// <summary>
/// The seven gates of Xóc Đĩa Live's gen-B version (gid 2306), numbered as the live money layer stores them (<c>game.live_bet.gate</c>,
/// 1..999): the six of Sunwin's 306 keep their numbers there (<c>Games.XocDia.Live.XocDiaLiveGate</c>), and 2 Đỏ 2 Trắng, the gen-B clients'
/// seventh, is 7. The clients name a gate by an <c>eid</c> 0..6 (0 4 Đỏ, 1 3 Đỏ - 1 Trắng, 2 2 Đỏ - 2 Trắng, 3 1 Đỏ - 3 Trắng, 4 4 Trắng,
/// 5 Chẵn, 6 Lẻ: Hitclub T775 and Go88 T774/TableCellLSHXocDiaLive.ts:95-111); the wire maps it to these (step L4), not the money.
/// </summary>
public enum XocDiaLiveSevenGate : short
{
    /// <summary>"Chẵn": an even number of red faces (0, 2, 4).</summary>
    Even = 1,

    /// <summary>"Lẻ": an odd number of red faces (1, 3).</summary>
    Odd = 2,

    /// <summary>"4 Đỏ": every coin red.</summary>
    FourRed = 3,

    /// <summary>"4 Trắng": every coin white (0 red).</summary>
    FourWhite = 4,

    /// <summary>"3 Đỏ - 1 Trắng".</summary>
    ThreeRed = 5,

    /// <summary>"1 Đỏ - 3 Trắng".</summary>
    ThreeWhite = 6,

    /// <summary>"2 Đỏ - 2 Trắng" (the family's <see cref="Gate.DoublePair"/>).</summary>
    DoublePair = 7,
}
