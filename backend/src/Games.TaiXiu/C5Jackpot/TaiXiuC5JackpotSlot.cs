namespace Games.TaiXiu.C5Jackpot;

/// <summary>
/// When Tài Xỉu Jackpot's jackpot pops, and on which gates (docs/THIET-KE-TAI-XIU-JACKPOT.md §3.3). The page's rules image
/// (<c>c5_taixiujackpot/Data/assets_brand_s/Sprites/Popup/spr_introduce.png</c>): "Hũ Jackpot nổ cho cửa XỈU + LẺ khi kết quả trên Vòng quay slot
/// ra 1-1, và kết quả trên máy lắc xí ngầu ra 1-1-1" and "cho cửa TÀI + CHẴN khi … slot ra 6-6, và … 6-6-6" — a pair on the two-dice slot AND
/// the same face three times on the table, the face 1 or 6. The upstream agrees (capture of 2026-11-16, docs/HOP-DONG-TAI-XIU-JACKPOT.md §5):
/// 21 of its last 100 rounds had a pair whose side won without the triple and none popped; its last five pops were each the triple of its
/// pair. Whether a round pops is the upstream's word (<c>isJackpot</c>); these rules say on which gates. Pure.
/// </summary>
public static class TaiXiuC5JackpotSlot
{
    /// <summary>
    /// The gates the jackpot pops on in a round with the Dealer's <paramref name="resultRaw"/> and slot <paramref name="jackpotRaw"/>, the
    /// Tài-or-Xỉu first: the two gates the triple wins (1-1-1: Xỉu and Lẻ; 6-6-6: Tài and Chẵn). Empty when it does not pop — every other pair of
    /// strings, a missing or unreadable one included (never a guess).
    /// </summary>
    public static IReadOnlyList<short> PoppingGates(string? resultRaw, string? jackpotRaw)
    {
        if (TaiXiuC5JackpotRules.TryReadDice(resultRaw) is not { } dice || TryRead(jackpotRaw) is not { } slot)
        {
            return [];
        }

        var face = slot.First;
        if (face is not (1 or 6) || slot.Second != face || dice.First != face || dice.Second != face || dice.Third != face)
        {
            return [];
        }

        var side = dice.Winner == Side.Tai ? TaiXiuC5JackpotGate.Tai : TaiXiuC5JackpotGate.Xiu;
        var parity = dice.Total % 2 == 0 ? TaiXiuC5JackpotGate.Even : TaiXiuC5JackpotGate.Odd;
        return [TaiXiuC5JackpotRules.Gate(side), TaiXiuC5JackpotRules.Gate(parity)];
    }

    /// <summary>
    /// The slot's two dice as the mirror keeps them (<c>game.live_round.jackpot_raw</c>; the upstream sends <c>["1","1"]</c>, kept joined as
    /// <c>"1,1"</c> like Tài Xỉu Live's): exactly a face, a comma and a face, each an ASCII digit 1 to 6. Anything else: null. The upstream's slot
    /// shows only 1 and 6, but any face reads — a pair of another face simply does not pop.
    /// </summary>
    public static (int First, int Second)? TryRead(string? jackpotRaw)
    {
        if (jackpotRaw is not { Length: 3 } || jackpotRaw[1] != ','
            || !TaiXiuC5JackpotRules.IsFace(jackpotRaw[0]) || !TaiXiuC5JackpotRules.IsFace(jackpotRaw[2]))
        {
            return null;
        }

        return (jackpotRaw[0] - '0', jackpotRaw[2] - '0');
    }
}
