namespace Games.Sicbo.Live;

/// <summary>
/// What a gate of Sicbo Live (gid 322) returns, as the page's own rules image prints it (c5-sicbo-livestream
/// data/sprites/popup/rule-popup/spr_rules.png, "Trả thưởng"; the board, data/sprites/layer3/spr_full_board.png) and as the Dealer's table
/// settles it (docs/HOP-DONG-SICBO-LIVE.md §5.2, §11). "1:N" is a winning stake coming back N times, the stake included (Tài "1:2" is even
/// money), the family's "1 ăn N" (<see cref="Paytable"/>). The owner approved this table on 2026-11-17 (docs/THIET-KE-SICBO-LIVE.md §10).
/// <list type="bullet">
/// <item>Tài (11–17), Xỉu (4–10), Chẵn, Lẻ: 2. A triple loses all four ("Chú ý: Tài/Xỉu/Chẵn/Lẻ được tính thua khi ra bão bất kỳ").</item>
/// <item>Đôi: 9 when at least two dice show the face — a triple of the face too (the table's round 843899, "111": <c>s_pair:1</c> won).
///   The family's 407 pays 11 and only on exactly two.</item>
/// <item>Bão bất kỳ: 30. Bão (one face): 150. Cặp số: 6.</item>
/// <item>Mặt: 2, 3 or 4 when the face shows on one, two or three dice.</item>
/// <item>Tổng 4 and 17: 51 · 5, 16: 25 · 6, 15: 16 · 7, 14: 11 · 8, 13: 8 · 9 to 12: 7 — a triple's total too (round 843902, "444":
///   <c>points:12</c> won).</item>
/// </list>
/// The Dealer's "Siêu thắng lớn" multipliers are not paid (the owner's Q1 = A, 2026-11-17: the round mirror does not keep them). Pure.
/// </summary>
public static class SicboLivePaytable
{
    /// <summary>The largest return of any gate: a triple of one face.</summary>
    public const int HighestReturn = 150;

    /// <summary>How many times its stake a bet on <paramref name="gate"/> gets back on <paramref name="dice"/>; 0 when it loses.</summary>
    public static int ReturnMultiple(Gate gate, Dice dice) => gate.Kind switch
    {
        GateKind.Even => !dice.IsTriple && dice.Total % 2 == 0 ? 2 : 0,
        GateKind.Odd => !dice.IsTriple && dice.Total % 2 == 1 ? 2 : 0,
        GateKind.Tai => !dice.IsTriple && dice.Total >= 11 ? 2 : 0,
        GateKind.Xiu => !dice.IsTriple && dice.Total <= 10 ? 2 : 0,
        GateKind.SpecificDouble => dice.CountOf(gate.Face) >= 2 ? 9 : 0,
        GateKind.AnyTriple => dice.IsTriple ? 30 : 0,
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

    private static int TotalReturn(int total) => total switch
    {
        4 or 17 => 51,
        5 or 16 => 25,
        6 or 15 => 16,
        7 or 14 => 11,
        8 or 13 => 8,
        >= 9 and <= 12 => 7,
        _ => throw new ArgumentOutOfRangeException(nameof(total), total, "A total gate names 4 to 17."),
    };
}
