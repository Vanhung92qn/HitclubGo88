namespace Games.LoDe;

/// <summary>The lottery's regions. The numbers are the client's own (lode Define2.ts:18-21: BAC 1, TRUNG 2, NAM 3).</summary>
public enum Region
{
    North = 1,
    Central = 2,
    South = 3,
}

/// <summary>A prize of a sheet, from the special prize down. Only the Central and South layout has an eighth.</summary>
public enum Prize
{
    Special = 0,
    First = 1,
    Second = 2,
    Third = 3,
    Fourth = 4,
    Fifth = 5,
    Sixth = 6,
    Seventh = 7,
    Eighth = 8,
}

/// <summary>One prize of a layout: how many numbers it draws and how many digits each of them has.</summary>
public readonly record struct PrizeTier(Prize Prize, int Count, int Digits);

/// <summary>
/// The shape of a sheet — the state lottery's (docs/THIET-KE-LO-DE.md §4.1). <see cref="North"/>: 27 numbers, a special
/// of five digits, no eighth prize; it is also Lô Đề Nhanh's sheet (its live board has exactly these slots,
/// lodesieutoc.scene). <see cref="CentralAndSouth"/>: 18 numbers, a special of six digits, an eighth of two. Both checked
/// against the published results of 20–28 October 2026 (xskt.com.vn and minhngoc.net.vn agree digit for digit).
/// </summary>
public sealed class SheetLayout
{
    public static readonly SheetLayout North = new(
        nameof(North),
        [
            new(Prize.Special, 1, 5),
            new(Prize.First, 1, 5),
            new(Prize.Second, 2, 5),
            new(Prize.Third, 6, 5),
            new(Prize.Fourth, 4, 4),
            new(Prize.Fifth, 6, 4),
            new(Prize.Sixth, 3, 3),
            new(Prize.Seventh, 4, 2),
        ]);

    public static readonly SheetLayout CentralAndSouth = new(
        nameof(CentralAndSouth),
        [
            new(Prize.Special, 1, 6),
            new(Prize.First, 1, 5),
            new(Prize.Second, 1, 5),
            new(Prize.Third, 2, 5),
            new(Prize.Fourth, 7, 5),
            new(Prize.Fifth, 1, 4),
            new(Prize.Sixth, 3, 4),
            new(Prize.Seventh, 1, 3),
            new(Prize.Eighth, 1, 2),
        ]);

    private SheetLayout(string name, PrizeTier[] tiers)
    {
        Name = name;
        Tiers = tiers;
        Positions = tiers.Sum(tier => tier.Count);
    }

    public string Name { get; }

    /// <summary>From the special prize down: the order a sheet keeps its numbers in.</summary>
    public IReadOnlyList<PrizeTier> Tiers { get; }

    /// <summary>How many numbers a sheet of this layout has: 27 or 18.</summary>
    public int Positions { get; }

    /// <summary>The prize whose last digits "đề đầu" bets on: the first drawn — the first prize in the North, the eighth elsewhere.</summary>
    public Prize HeadPrize => this == North ? Prize.First : Prize.Eighth;

    public static SheetLayout Of(Region region) => region switch
    {
        Region.North => North,
        Region.Central or Region.South => CentralAndSouth,
        _ => throw new ArgumentOutOfRangeException(nameof(region), region, "Not a region of the lottery."),
    };

    /// <summary>The tier of <paramref name="prize"/>, or null when this layout has no such prize.</summary>
    public PrizeTier? TierOf(Prize prize)
    {
        foreach (var tier in Tiers)
        {
            if (tier.Prize == prize)
            {
                return tier;
            }
        }

        return null;
    }

    public override string ToString() => Name;
}
