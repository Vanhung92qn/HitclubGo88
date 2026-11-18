namespace Games.TaiXiu.Live;

/// <summary>
/// When Tài Xỉu Live's jackpot pops, and on which gates (docs/THIET-KE-TAI-XIU-LIVE.md §3.5, §11): the client's rules image
/// (<c>tai_xiu_livestream/data/sprites/main/text_tutorials.png</c>, "Có 6 trường hợp nổ hũ") pops it when the mini slot's two dice show X-X
/// AND the table's three dice show X-X-X, the same X — on two gates, the Tài-or-Xỉu and the Chẵn-or-Lẻ that the triple's total wins
/// (1-1-1: Xỉu and Lẻ … 6-6-6: Tài and Chẵn). Both strings are the Dealer's, as the mirror stores them (<c>result_raw</c>, <c>jackpot_raw</c>),
/// so a round of ours pops exactly when the Dealer's did. Pure.
/// </summary>
public static class TaiXiuLiveJackpot
{
    /// <summary>
    /// The gates the jackpot pops on in a round with the Dealer's <paramref name="resultRaw"/> and mini slot <paramref name="jackpotRaw"/>,
    /// Tài-or-Xỉu first; empty when it does not pop — every other pair of strings, a missing or unreadable one included (never a guess).
    /// </summary>
    public static IReadOnlyList<short> PoppingGates(string? resultRaw, string? jackpotRaw)
    {
        if (TaiXiuLiveRules.TryReadDice(resultRaw) is not { } dice || TryReadSlot(jackpotRaw) is not { } slot)
        {
            return [];
        }

        var face = dice.First;
        if (dice.Second != face || dice.Third != face || slot.First != face || slot.Second != face)
        {
            return [];
        }

        var side = dice.Winner == Side.Tai ? TaiXiuLiveGate.Tai : TaiXiuLiveGate.Xiu;
        var parity = dice.Total % 2 == 0 ? TaiXiuLiveGate.Even : TaiXiuLiveGate.Odd;
        return [(short)side, (short)parity];
    }

    /// <summary>
    /// The mini slot's two dice as the Dealer sends them (<c>jackpotResultRaw</c> of 1956 / 1962, <c>"3,4"</c>): exactly a face, a comma and a
    /// face, each an ASCII digit 1 to 6. Anything else: null.
    /// </summary>
    public static (int First, int Second)? TryReadSlot(string? jackpotRaw)
    {
        if (jackpotRaw is not { Length: 3 } || jackpotRaw[1] != ',' || !TaiXiuLiveRules.IsFace(jackpotRaw[0]) || !TaiXiuLiveRules.IsFace(jackpotRaw[2]))
        {
            return null;
        }

        return (jackpotRaw[0] - '0', jackpotRaw[2] - '0');
    }
}
