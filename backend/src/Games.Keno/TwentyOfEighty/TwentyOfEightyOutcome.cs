namespace Games.Keno.TwentyOfEighty;

/// <summary>
/// Which gates a draw wins: one in each of the six groups, from its total and how many of its balls are of 1..40 — the rules images
/// (<c>Sprites/luatCHoiKeno.png</c>, <c>luatCHoiKeno2.png</c>) and the client's own marking of the winners (T126/TableKenoUI.ts:523-637):
/// <list type="bullet">
/// <item>Tài at 811 and above, Xỉu at 810 and below; Chẵn / Lẻ by the total; their four combinations.</item>
/// <item>Rồng / Hổ on <c>total % 100</c>: its tens digit against its units digit, equal a Hòa (TKU:562-591).</item>
/// <item>Trên: more than ten balls of 1..40; Dưới: more than ten of 41..80; ten and ten a Hòa ("Giữa", TKU:593-602).</item>
/// <item>Kim 210–695, Mộc 696–763, Thủy 764–855, Hỏa 856–923, Thổ 924–1,410 (TKU:604-633).</item>
/// </list>
/// A Hòa wins its own gate alone: Rồng and Hổ, or Trên and Dưới, lose (the owner's A22, docs/cong/SO-LUAT-NHOM-A.md §25). Pure.
/// </summary>
public sealed class TwentyOfEightyOutcome
{
    /// <summary>The least total that is Tài.</summary>
    public const int LeastBig = 811;

    private TwentyOfEightyOutcome(int total, int lowCount)
    {
        Total = total;
        LowCount = lowCount;
        BigSmall = total >= LeastBig ? TwentyOfEightyBetType.Big : TwentyOfEightyBetType.Small;
        EvenOdd = total % 2 == 0 ? TwentyOfEightyBetType.Even : TwentyOfEightyBetType.Odd;
        Combination = (BigSmall, EvenOdd) switch
        {
            (TwentyOfEightyBetType.Big, TwentyOfEightyBetType.Odd) => TwentyOfEightyBetType.BigOdd,
            (TwentyOfEightyBetType.Big, _) => TwentyOfEightyBetType.BigEven,
            (_, TwentyOfEightyBetType.Odd) => TwentyOfEightyBetType.SmallOdd,
            _ => TwentyOfEightyBetType.SmallEven,
        };
        var tens = total % 100 / 10;
        var units = total % 10;
        DragonTiger = tens > units ? TwentyOfEightyBetType.Dragon : units > tens ? TwentyOfEightyBetType.Tiger : TwentyOfEightyBetType.DragonTigerTie;
        var highCount = TwentyOfEightyBalls.Drawn - lowCount;
        UpDown = lowCount > highCount ? TwentyOfEightyBetType.Up : highCount > lowCount ? TwentyOfEightyBetType.Down : TwentyOfEightyBetType.UpDownTie;
        FiveElements = total switch
        {
            <= 695 => TwentyOfEightyBetType.Gold,
            <= 763 => TwentyOfEightyBetType.Wood,
            <= 855 => TwentyOfEightyBetType.Water,
            <= 923 => TwentyOfEightyBetType.Fire,
            _ => TwentyOfEightyBetType.Earth,
        };
    }

    /// <summary>The sum of the twenty balls.</summary>
    public int Total { get; }

    /// <summary>How many balls are of 1..40.</summary>
    public int LowCount { get; }

    public TwentyOfEightyBetType BigSmall { get; }

    public TwentyOfEightyBetType EvenOdd { get; }

    /// <summary>Tài Lẻ, Xỉu Lẻ, Tài Chẵn or Xỉu Chẵn (a result row's <c>double_odds</c>).</summary>
    public TwentyOfEightyBetType Combination { get; }

    public TwentyOfEightyBetType DragonTiger { get; }

    public TwentyOfEightyBetType UpDown { get; }

    public TwentyOfEightyBetType FiveElements { get; }

    /// <summary>The six winners, one a group, in the groups' order.</summary>
    public IReadOnlyList<TwentyOfEightyBetType> Winners => [BigSmall, EvenOdd, Combination, DragonTiger, UpDown, FiveElements];

    public static TwentyOfEightyOutcome Of(TwentyOfEightyDraw draw)
    {
        ArgumentNullException.ThrowIfNull(draw);
        return new TwentyOfEightyOutcome(draw.Total, draw.LowCount);
    }

    /// <summary>The outcome of any draw with this total and this many low balls — every gate depends on these two alone.</summary>
    public static TwentyOfEightyOutcome Of(int total, int lowCount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(total, TwentyOfEightyBalls.LeastTotal);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(total, TwentyOfEightyBalls.MostTotal);
        ArgumentOutOfRangeException.ThrowIfNegative(lowCount);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(lowCount, TwentyOfEightyBalls.Drawn);
        return new TwentyOfEightyOutcome(total, lowCount);
    }

    /// <summary>The winner of a group.</summary>
    public TwentyOfEightyBetType WinnerOf(TwentyOfEightyGroup group) => group switch
    {
        TwentyOfEightyGroup.BigSmall => BigSmall,
        TwentyOfEightyGroup.EvenOdd => EvenOdd,
        TwentyOfEightyGroup.Combination => Combination,
        TwentyOfEightyGroup.DragonTiger => DragonTiger,
        TwentyOfEightyGroup.UpDown => UpDown,
        TwentyOfEightyGroup.FiveElements => FiveElements,
        _ => throw new ArgumentOutOfRangeException(nameof(group), group, "Not a group of Keno 2415."),
    };

    /// <summary>Whether a bet on <paramref name="type"/> wins.</summary>
    public bool Wins(TwentyOfEightyBetType type) => WinnerOf(TwentyOfEightyBetTypes.GroupOf(type)) == type;
}
