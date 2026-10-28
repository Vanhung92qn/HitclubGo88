namespace Games.RongHo;

/// <summary>
/// The seven betting gates. The value is the client's bet id (<c>eid</c>, 1..7) and the client's bet area is
/// <c>rongHoBetEntries[eid − 1]</c> (RHViewController.ts:732-751 names them; the scene orders the areas rong, ho, hoa,
/// rong_den, ho_den, rong_do, ho_do).
/// </summary>
public enum Gate
{
    /// <summary>Rồng: the Dragon's card is higher.</summary>
    Dragon = 1,

    /// <summary>Hổ: the Tiger's card is higher.</summary>
    Tiger = 2,

    /// <summary>Hòa: equal ranks.</summary>
    Tie = 3,

    /// <summary>Rồng Đen: the Dragon wins with a black card.</summary>
    DragonBlack = 4,

    /// <summary>Hổ Đen: the Tiger wins with a black card.</summary>
    TigerBlack = 5,

    /// <summary>Rồng Đỏ: the Dragon wins with a red card.</summary>
    DragonRed = 6,

    /// <summary>Hổ Đỏ: the Tiger wins with a red card.</summary>
    TigerRed = 7,
}

/// <summary>The seven gates, by id (<c>eid</c> 1..7).</summary>
public static class Gates
{
    public const int Count = 7;

    /// <summary>Every gate, by ascending id.</summary>
    public static IReadOnlyList<Gate> All { get; } =
        [Gate.Dragon, Gate.Tiger, Gate.Tie, Gate.DragonBlack, Gate.TigerBlack, Gate.DragonRed, Gate.TigerRed];

    public static bool IsValid(int id) => id is >= 1 and <= Count;

    public static Gate Of(int id) =>
        IsValid(id) ? (Gate)id : throw new ArgumentOutOfRangeException(nameof(id), id, "A gate id is 1 to 7.");

    /// <summary>
    /// The ids of the gates <paramref name="coup"/> wins, ascending: a side's gate and that side's colour gate, or the tie
    /// gate alone. What the bet history's <c>rs</c> lists (docs/HOP-DONG-RONG-HO.md §5.8). A refunded gate does not win.
    /// </summary>
    public static IReadOnlyList<int> Winning(Coup coup) => coup.Kind switch
    {
        CoupKind.DragonBlack => [(int)Gate.Dragon, (int)Gate.DragonBlack],
        CoupKind.DragonRed => [(int)Gate.Dragon, (int)Gate.DragonRed],
        CoupKind.TigerBlack => [(int)Gate.Tiger, (int)Gate.TigerBlack],
        CoupKind.TigerRed => [(int)Gate.Tiger, (int)Gate.TigerRed],
        _ => [(int)Gate.Tie],
    };
}
