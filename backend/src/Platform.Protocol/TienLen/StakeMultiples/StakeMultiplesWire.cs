namespace Platform.Protocol.TienLen.StakeMultiples;

/// <summary>
/// Tiến Lên Miền Nam's numbers on the generation-B wire (docs/cong/go88/HOP-DONG-BAN-CHOI.md §6, §9.3). Its commands are Tiến Lên's
/// (<see cref="TienLenWire"/>: TLMNRemakeController.ts reads 250-252 and sends 253, 254, as the Đếm Lá client does); only its gid is
/// its own.
/// </summary>
public static class StakeMultiplesWire
{
    /// <summary>
    /// The generation-B clients' <c>gid</c> of Tiến Lên Miền Nam: <c>TLMN = 11</c> (Go88: T642/MessageCardGameHandler.ts:91; Hitclub:
    /// T643/MessageCardGameHandler.ts:91).
    /// </summary>
    public const int GameId = 11;
}
