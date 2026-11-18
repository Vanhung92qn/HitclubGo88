namespace Games.XocDia.Live;

/// <summary>
/// The six gates of Xóc Đĩa Live (gid 306), numbered as the live money layer stores them (<c>game.live_bet.gate</c>, 1..999;
/// docs/THIET-KE-XOC-DIA-LIVE.md §3). The client names each by the <c>entry_name</c> of its bet button
/// (xocdia_livestream/data/prefabs/prefab_xocdialive.prefab: EVEN, ODD, RED_X4, WHITE_X4, WHITE_X3, RED_X3) — see
/// <see cref="XocDiaLiveGates.WireName"/>. There is no "Sấp Đôi" gate: the client has six buttons (XocDiaLiveStreamController.ts:246).
/// The Dealer's result is the number of RED faces of the four coins, 0 to 4 (docs/HOP-DONG-XOC-DIA-LIVE.md §4.1).
/// </summary>
public enum XocDiaLiveGate : short
{
    /// <summary>"Chẵn": an even number of red faces (0, 2, 4).</summary>
    Even = 1,

    /// <summary>"Lẻ": an odd number of red faces (1, 3).</summary>
    Odd = 2,

    /// <summary>"4 Đỏ": every coin red (4).</summary>
    RedX4 = 3,

    /// <summary>"4 Trắng": every coin white (0 red).</summary>
    WhiteX4 = 4,

    /// <summary>"3 Đỏ": three red, one white (3).</summary>
    RedX3 = 5,

    /// <summary>"3 Trắng": three white, one red (1).</summary>
    WhiteX3 = 6,
}

/// <summary>The gates of Xóc Đĩa Live: their wire names, their words, and who wins.</summary>
public static class XocDiaLiveGates
{
    /// <summary>The most red faces: all four coins.</summary>
    public const int MostReds = 4;

    /// <summary>Every gate, by its stored number.</summary>
    public static IReadOnlyList<XocDiaLiveGate> All { get; } =
        [XocDiaLiveGate.Even, XocDiaLiveGate.Odd, XocDiaLiveGate.RedX4, XocDiaLiveGate.WhiteX4, XocDiaLiveGate.RedX3, XocDiaLiveGate.WhiteX3];

    /// <summary>Whether <paramref name="number"/> is a stored gate of the game.</summary>
    public static bool IsGate(short number) => number is >= (short)XocDiaLiveGate.Even and <= (short)XocDiaLiveGate.WhiteX3;

    /// <summary>
    /// The gate's name on the wire, letter for letter: the bet buttons' <c>entry_name</c> (prefab_xocdialive.prefab lines 87653, 87779,
    /// 94276, 94368, 94460, 94552) and the history's words (XocDiaLiveStreamController.ts:981).
    /// </summary>
    public static string WireName(XocDiaLiveGate gate) => gate switch
    {
        XocDiaLiveGate.Even => "EVEN",
        XocDiaLiveGate.Odd => "ODD",
        XocDiaLiveGate.RedX4 => "RED_X4",
        XocDiaLiveGate.WhiteX4 => "WHITE_X4",
        XocDiaLiveGate.RedX3 => "RED_X3",
        XocDiaLiveGate.WhiteX3 => "WHITE_X3",
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate of Xóc Đĩa Live."),
    };

    /// <summary>The gate a wire name names, exactly as the client writes it (case and all); false for anything else.</summary>
    public static bool TryParseWireName(string? name, out XocDiaLiveGate gate)
    {
        foreach (var candidate in All)
        {
            if (string.Equals(WireName(candidate), name, StringComparison.Ordinal))
            {
                gate = candidate;
                return true;
            }
        }

        gate = default;
        return false;
    }

    /// <summary>The gate in the game's own words (XocDiaLiveStreamController.ts:981).</summary>
    public static string Words(XocDiaLiveGate gate) => gate switch
    {
        XocDiaLiveGate.Even => "Chẵn",
        XocDiaLiveGate.Odd => "Lẻ",
        XocDiaLiveGate.RedX4 => "4 Đỏ",
        XocDiaLiveGate.WhiteX4 => "4 Trắng",
        XocDiaLiveGate.RedX3 => "3 Đỏ",
        XocDiaLiveGate.WhiteX3 => "3 Trắng",
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate of Xóc Đĩa Live."),
    };

    /// <summary>
    /// Whether <paramref name="gate"/> wins on <paramref name="reds"/> red faces (0 to 4) — the family's condition
    /// (<see cref="Gates.Wins"/>), which reads white faces: 4 − <paramref name="reds"/>.
    /// </summary>
    public static bool Wins(XocDiaLiveGate gate, int reds)
    {
        if (reds is < 0 or > MostReds)
        {
            throw new ArgumentOutOfRangeException(nameof(reds), reds, "A red-face count is 0 to 4.");
        }

        return Gates.Wins(FamilyGate(gate), Gates.MaxWhiteCount - reds);
    }

    /// <summary>The gates <paramref name="reds"/> red faces win, by stored number: always Chẵn or Lẻ, and at most one more.</summary>
    public static IReadOnlyList<XocDiaLiveGate> Winning(int reds) => [.. All.Where(gate => Wins(gate, reds))];

    /// <summary>The family's gate the live gate wins as (Games.XocDia.Gate).</summary>
    private static Gate FamilyGate(XocDiaLiveGate gate) => gate switch
    {
        XocDiaLiveGate.Even => Gate.Even,
        XocDiaLiveGate.Odd => Gate.Odd,
        XocDiaLiveGate.RedX4 => Gate.FourRed,
        XocDiaLiveGate.WhiteX4 => Gate.FourWhite,
        XocDiaLiveGate.RedX3 => Gate.ThreeRed,
        XocDiaLiveGate.WhiteX3 => Gate.ThreeWhite,
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate of Xóc Đĩa Live."),
    };
}
