namespace Games.Sicbo;

/// <summary>
/// What a gate returns, as the client's rules image prints it (cc30-sicbo-taiphu-3979/resources/images/popups/Popup_Help/
/// help_info_luatchoi.png, the "Bảng tỉ lệ trả thưởng" table; decided by the owner on 2026-10-11: "giữ đúng ảnh luật").
/// "1 ăn N" means a winning stake comes back N times — the stake included. The client holds no rate of its own: the server
/// sends them (<c>gr</c>, BTGameWriter.ts:140-150).
/// <list type="bullet">
/// <item>Tài (11–17), Xỉu (4–10), Chẵn, Lẻ: 2. A triple loses all four.</item>
/// <item>Đôi: 11 when exactly two dice show the face. A triple loses ("Lưu ý: Tài/Xỉu, Chẵn/Lẻ, Đôi sẽ bị tính là thua").</item>
/// <item>Bão bất kỳ: 31. Bộ ba: 181. Cặp số: 6.</item>
/// <item>Cược 1 mặt: 2, 3 or 4 when the face shows on one, two or three dice.</item>
/// <item>Tổng 4 and 17: 61 · 5, 16: 31 · 6, 15: 18 · 7, 14: 13 · 8, 13: 9 · 9 to 12: 7. The image excepts no total from a
///   triple, so a triple's total wins.</item>
/// </list>
/// </summary>
public static class Paytable
{
    /// <summary>The largest return of any gate: a specific triple.</summary>
    public const int HighestReturn = 181;

    /// <summary>How many times its stake a bet on <paramref name="gate"/> gets back on <paramref name="dice"/>; 0 when it loses.</summary>
    public static int ReturnMultiple(Gate gate, Dice dice) => gate.Kind switch
    {
        GateKind.Even => !dice.IsTriple && dice.Total % 2 == 0 ? 2 : 0,
        GateKind.Odd => !dice.IsTriple && dice.Total % 2 == 1 ? 2 : 0,
        GateKind.Tai => !dice.IsTriple && dice.Total >= 11 ? 2 : 0,
        GateKind.Xiu => !dice.IsTriple && dice.Total <= 10 ? 2 : 0,
        GateKind.SpecificDouble => dice.CountOf(gate.Face) == 2 ? 11 : 0,
        GateKind.AnyTriple => dice.IsTriple ? 31 : 0,
        GateKind.SpecificTriple => dice.IsTriple && dice.First == gate.Face ? HighestReturn : 0,
        GateKind.TwoDiceCombination => dice.CountOf(gate.Face) > 0 && dice.CountOf(gate.OtherFace) > 0 ? 6 : 0,
        GateKind.SingleFace => dice.CountOf(gate.Face) switch
        {
            0 => 0,
            1 => 2,
            2 => 3,
            _ => 4,
        },
        GateKind.Total => dice.Total == gate.Total ? TotalReturn(gate.Total) : 0,
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate.Kind, "Unknown gate kind."),
    };

    /// <summary>
    /// The rate the rules table lists for <paramref name="gate"/> (its "Tỉ lệ" column): for a single face, the one-die rate.
    /// </summary>
    public static int ListedReturn(Gate gate) => gate.Kind switch
    {
        GateKind.Even or GateKind.Odd or GateKind.Tai or GateKind.Xiu => 2,
        GateKind.SpecificDouble => 11,
        GateKind.AnyTriple => 31,
        GateKind.SpecificTriple => HighestReturn,
        GateKind.TwoDiceCombination => 6,
        GateKind.SingleFace => 2,
        GateKind.Total => TotalReturn(gate.Total),
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate.Kind, "Unknown gate kind."),
    };

    /// <summary>The most a bet on <paramref name="gate"/> can get back per coin, before any bonus: for a single face, three dice.</summary>
    public static int MostReturned(Gate gate) => gate.Kind == GateKind.SingleFace ? 4 : ListedReturn(gate);

    private static int TotalReturn(int total) => total switch
    {
        4 or 17 => 61,
        5 or 16 => 31,
        6 or 15 => 18,
        7 or 14 => 13,
        8 or 13 => 9,
        >= 9 and <= 12 => 7,
        _ => throw new ArgumentOutOfRangeException(nameof(total), total, "A total gate names 4 to 17."),
    };
}
