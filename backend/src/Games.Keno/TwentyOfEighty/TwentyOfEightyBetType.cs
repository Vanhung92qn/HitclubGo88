namespace Games.Keno.TwentyOfEighty;

/// <summary>
/// The nineteen gates of Keno 2415, numbered in the order the client's bet popup lists them (T126/PopupDanhKeno.ts:78-186). The number is
/// the database's (<c>bet_type</c> smallint); the wire carries the name (<see cref="TwentyOfEightyBetTypes.WireName"/>).
/// </summary>
public enum TwentyOfEightyBetType : short
{
    /// <summary>Tài: a total of 811 or more.</summary>
    Big = 1,

    /// <summary>Xỉu: 810 or less.</summary>
    Small = 2,

    /// <summary>Lẻ: an odd total.</summary>
    Odd = 3,

    /// <summary>Chẵn: an even total.</summary>
    Even = 4,

    /// <summary>Rồng: the tens digit of the total above its units digit.</summary>
    Dragon = 5,

    /// <summary>Hòa (Rồng Hổ): the two digits equal.</summary>
    DragonTigerTie = 6,

    /// <summary>Hổ: the units digit above the tens digit.</summary>
    Tiger = 7,

    /// <summary>Trên: more than ten balls of 1..40.</summary>
    Up = 8,

    /// <summary>Giữa / Hòa (Trên Dưới): ten and ten.</summary>
    UpDownTie = 9,

    /// <summary>Dưới: more than ten balls of 41..80.</summary>
    Down = 10,

    /// <summary>Tài Lẻ.</summary>
    BigOdd = 11,

    /// <summary>Xỉu Lẻ.</summary>
    SmallOdd = 12,

    /// <summary>Tài Chẵn.</summary>
    BigEven = 13,

    /// <summary>Xỉu Chẵn.</summary>
    SmallEven = 14,

    /// <summary>Kim: a total of 210..695.</summary>
    Gold = 15,

    /// <summary>Mộc: 696..763.</summary>
    Wood = 16,

    /// <summary>Thủy: 764..855.</summary>
    Water = 17,

    /// <summary>Hỏa: 856..923.</summary>
    Fire = 18,

    /// <summary>Thổ: 924..1,410.</summary>
    Earth = 19,
}

/// <summary>
/// The six groups the gates fall in: each draw has exactly one winner in each (a Hòa makes the two others of its group lose, the owner's
/// A22: docs/cong/SO-LUAT-NHOM-A.md §25). A group is also a field of a result row (<c>big_small</c>, <c>even_odd</c>, <c>double_odds</c>,
/// <c>dragon_tiger</c>, <c>up_down</c>, <c>five_elements</c>: docs/cong/go88/HOP-DONG-KENO.md §4.5).
/// </summary>
public enum TwentyOfEightyGroup
{
    BigSmall,
    EvenOdd,
    Combination,
    DragonTiger,
    UpDown,
    FiveElements,
}

/// <summary>The gates' names on the wire and their groups. Pure.</summary>
public static class TwentyOfEightyBetTypes
{
    private static readonly TwentyOfEightyBetType[] Every = Enum.GetValues<TwentyOfEightyBetType>();

    /// <summary>The nineteen gates, in their order.</summary>
    public static IReadOnlyList<TwentyOfEightyBetType> All => Every;

    /// <summary>
    /// The gate's <c>bet_type</c> — the client's fixed strings (T126/PopupDanhKeno.ts:78-186), also the keys of <c>odds</c> and the values of a
    /// result row's group fields. Spelled exactly as the client writes them (CLAUDE.md §2).
    /// </summary>
    public static string WireName(TwentyOfEightyBetType type) => type switch
    {
        TwentyOfEightyBetType.Big => "big",
        TwentyOfEightyBetType.Small => "small",
        TwentyOfEightyBetType.Odd => "odd",
        TwentyOfEightyBetType.Even => "even",
        TwentyOfEightyBetType.Dragon => "dragon",
        TwentyOfEightyBetType.DragonTigerTie => "dt_tie",
        TwentyOfEightyBetType.Tiger => "tiger",
        TwentyOfEightyBetType.Up => "up",
        TwentyOfEightyBetType.UpDownTie => "tie",
        TwentyOfEightyBetType.Down => "down",
        TwentyOfEightyBetType.BigOdd => "big_odd",
        TwentyOfEightyBetType.SmallOdd => "small_odd",
        TwentyOfEightyBetType.BigEven => "big_even",
        TwentyOfEightyBetType.SmallEven => "small_even",
        TwentyOfEightyBetType.Gold => "gold",
        TwentyOfEightyBetType.Wood => "wood",
        TwentyOfEightyBetType.Water => "water",
        TwentyOfEightyBetType.Fire => "fire",
        TwentyOfEightyBetType.Earth => "earth",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Not a gate of Keno 2415."),
    };

    /// <summary>The gate a wire name names; case and spaces matter, as the client never varies them.</summary>
    public static bool TryParse(string? wireName, out TwentyOfEightyBetType type)
    {
        foreach (var candidate in Every)
        {
            if (string.Equals(WireName(candidate), wireName, StringComparison.Ordinal))
            {
                type = candidate;
                return true;
            }
        }

        type = default;
        return false;
    }

    /// <summary>Whether a stored number is a gate.</summary>
    public static bool IsDefined(short value) => Enum.IsDefined((TwentyOfEightyBetType)value);

    /// <summary>The group a gate belongs to.</summary>
    public static TwentyOfEightyGroup GroupOf(TwentyOfEightyBetType type) => type switch
    {
        TwentyOfEightyBetType.Big or TwentyOfEightyBetType.Small => TwentyOfEightyGroup.BigSmall,
        TwentyOfEightyBetType.Odd or TwentyOfEightyBetType.Even => TwentyOfEightyGroup.EvenOdd,
        TwentyOfEightyBetType.BigOdd or TwentyOfEightyBetType.SmallOdd or TwentyOfEightyBetType.BigEven or TwentyOfEightyBetType.SmallEven
            => TwentyOfEightyGroup.Combination,
        TwentyOfEightyBetType.Dragon or TwentyOfEightyBetType.DragonTigerTie or TwentyOfEightyBetType.Tiger => TwentyOfEightyGroup.DragonTiger,
        TwentyOfEightyBetType.Up or TwentyOfEightyBetType.UpDownTie or TwentyOfEightyBetType.Down => TwentyOfEightyGroup.UpDown,
        TwentyOfEightyBetType.Gold or TwentyOfEightyBetType.Wood or TwentyOfEightyBetType.Water or TwentyOfEightyBetType.Fire
            or TwentyOfEightyBetType.Earth => TwentyOfEightyGroup.FiveElements,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Not a gate of Keno 2415."),
    };
}
