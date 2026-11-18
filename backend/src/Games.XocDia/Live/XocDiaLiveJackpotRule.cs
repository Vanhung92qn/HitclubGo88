namespace Games.XocDia.Live;

/// <summary>
/// When Xóc Đĩa Live's jackpot pops, and on which gate (docs/THIET-KE-XOC-DIA-LIVE.md §3, §9.1). The jackpot is a mini slot of four dice
/// the upstream spins with every round (<c>jackpotResultRaw</c>, e.g. <c>"5,3,2,1"</c>; <c>game.live_round.jackpot_raw</c>). The rules
/// image (assets/xocdia_livestream/data/sprites/tutorial/tut_xd.png): "Nếu 4 hột xúc xắc trùng nhau và trùng với điểm xúc xắc tượng
/// trưng cho 6 cửa cược thì hũ sẽ nổ" — four equal faces pop the gate whose button shows that face
/// (prefab_xocdialive.prefab: <c>chan_bet</c> Ig_bet_chan 6, <c>le_bet</c> Ig_bet_le 1, <c>4_do</c> Ig_bet_2 2, <c>3_trang</c> Ig_bet_3 3,
/// <c>4_trang</c> Ig_bet_4 4, <c>3_do</c> Ig_bet_5 5) — and Sunwin pops it only when that gate WINS the round (<see cref="PoppedGate(string?, int)"/>;
/// prod, 2026-11-13: round 2586621, slot 3,3,3,3 with 3 red faces — 3 Trắng lost — did not pop; round 2586636, slot 1,1,1,1 with 1 red face —
/// Lẻ won — popped). Pure.
/// </summary>
public static class XocDiaLiveJackpotRule
{
    /// <summary>The dice of the mini slot.</summary>
    public const int Dice = 4;

    /// <summary>
    /// The gate the mini slot pops, or null when it pops none — four faces not all equal, or a string that is not exactly four faces
    /// <c>'1'</c>..<c>'6'</c> parted by commas (no space, no sign, nothing else). A string it cannot read never pops: nothing is paid on a guess.
    /// </summary>
    public static XocDiaLiveGate? PoppedGate(string? jackpotRaw)
    {
        if (!IsReadable(jackpotRaw))
        {
            return null;
        }

        var face = jackpotRaw![0];
        for (var i = 2; i < jackpotRaw.Length; i += 2)
        {
            if (jackpotRaw[i] != face)
            {
                return null;
            }
        }

        return GateOfFace(face - '0');
    }

    /// <summary>
    /// The gate the jackpot pops on in a round of <paramref name="reds"/> red faces: the gate the slot names (<see cref="PoppedGate(string?)"/>) when
    /// that gate wins the round; null otherwise — four equal faces on a losing gate pop nothing.
    /// </summary>
    public static XocDiaLiveGate? PoppedGate(string? jackpotRaw, int reds) =>
        PoppedGate(jackpotRaw) is { } gate && XocDiaLiveGates.Wins(gate, reds) ? gate : null;

    /// <summary>
    /// Whether <paramref name="jackpotRaw"/> is a spin of the mini slot at all: exactly four faces <c>'1'</c>..<c>'6'</c> parted by commas
    /// ("f,f,f,f", seven characters) — popping or not.
    /// </summary>
    public static bool IsReadable(string? jackpotRaw)
    {
        if (jackpotRaw is not { Length: (Dice * 2) - 1 })
        {
            return false;
        }

        for (var i = 0; i < jackpotRaw.Length; i++)
        {
            if (i % 2 == 0 ? jackpotRaw[i] is < '1' or > '6' : jackpotRaw[i] != ',')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The gate whose bet button shows <paramref name="face"/> (1 to 6).</summary>
    public static XocDiaLiveGate GateOfFace(int face) => face switch
    {
        1 => XocDiaLiveGate.Odd,
        2 => XocDiaLiveGate.RedX4,
        3 => XocDiaLiveGate.WhiteX3,
        4 => XocDiaLiveGate.WhiteX4,
        5 => XocDiaLiveGate.RedX3,
        6 => XocDiaLiveGate.Even,
        _ => throw new ArgumentOutOfRangeException(nameof(face), face, "A die face is 1 to 6."),
    };
}
