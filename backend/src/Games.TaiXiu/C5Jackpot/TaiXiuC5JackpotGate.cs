namespace Games.TaiXiu.C5Jackpot;

/// <summary>
/// The four gates of Tài Xỉu Jackpot (gid 327) as the money layer stores them (<c>game.live_bet.gate</c>; docs/THIET-KE-TAI-XIU-JACKPOT.md
/// §3.1). Tài and Xỉu keep the family's <see cref="Side"/> values, as Tài Xỉu Live's do. The page names them <c>big</c>, <c>small</c>,
/// <c>even</c>, <c>odd</c> (c5_taixiujackpot r003/C5TXJP_Define.ts:55-60); the wire names live with the protocol, not here.
/// </summary>
public enum TaiXiuC5JackpotGate : short
{
    /// <summary>Tài: a total above 10.</summary>
    Tai = 1,

    /// <summary>Xỉu: a total of 10 or less.</summary>
    Xiu = 2,

    /// <summary>Chẵn: an even total.</summary>
    Even = 3,

    /// <summary>Lẻ: an odd total.</summary>
    Odd = 4,
}
