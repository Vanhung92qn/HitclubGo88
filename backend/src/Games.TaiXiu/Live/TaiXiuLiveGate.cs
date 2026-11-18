namespace Games.TaiXiu.Live;

/// <summary>
/// The four gates of Tài Xỉu Live as the money layer stores them (<c>game.live_bet.gate</c>; docs/THIET-KE-TAI-XIU-LIVE.md §3.1). Tài and
/// Xỉu keep the family's <see cref="Side"/> values. The client names them <c>BIG</c>, <c>SMALL</c>, <c>EVEN</c>, <c>ODD</c>
/// (TaiXiuLiveStreamController.ts:644); the wire names live with the protocol, not here.
/// </summary>
public enum TaiXiuLiveGate : short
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
