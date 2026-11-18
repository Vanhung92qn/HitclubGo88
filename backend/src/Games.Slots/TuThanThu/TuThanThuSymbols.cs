namespace Games.Slots.TuThanThu;

/// <summary>
/// Tứ Thần Thú's symbols (docs/HOP-DONG-SLOT-CC30-CASCADE.md §2.3; SYMBOL_SPECIALS and WILD_SYMBOL, Config9948.ts:190-195): the four
/// gems that are plain symbols, the four guardians that are special ones, and the Wild. The codes are the lane's; the wire names are the
/// client's (<see cref="Name"/>).
/// </summary>
public static class TuThanThuSymbols
{
    public const int Reels = 5;

    public const int Rows = 5;

    public const int Cells = Reels * Rows;

    /// <summary>The green gem, "2".</summary>
    public const short Green = 2;

    /// <summary>The blue gem, "3".</summary>
    public const short Blue = 3;

    /// <summary>The yellow gem, "4".</summary>
    public const short Yellow = 4;

    /// <summary>The red gem, "5".</summary>
    public const short Red = 5;

    /// <summary>Huyền Vũ, the turtle: "T".</summary>
    public const short Turtle = 10;

    /// <summary>Thanh Long, the dragon: "X".</summary>
    public const short Dragon = 11;

    /// <summary>Bạch Hổ, the tiger: "Y".</summary>
    public const short Tiger = 12;

    /// <summary>Chu Tước, the phoenix: "Z".</summary>
    public const short Phoenix = 13;

    /// <summary>The Wild, "K": it stands for every symbol and has no pay of its own (Info_2).</summary>
    public const short Wild = 20;

    /// <summary>Every symbol that pays, in the paytable's order: the guardians, then the gems.</summary>
    public static IReadOnlyList<short> Paying { get; } = [Phoenix, Tiger, Dragon, Turtle, Red, Yellow, Blue, Green];

    /// <summary>The four plain symbols, the gems: what Huyền Vũ takes away and Chu Tước turns (the client's "≤ 5", FreeGameWriter9948.ts:96-102).</summary>
    public static IReadOnlyList<short> Plain { get; } = [Green, Blue, Yellow, Red];

    /// <summary>What Bạch Hổ lays and Chu Tước turns a gem into: a special symbol, the Wild with them (the recording's "T, X, Y, Z, K").</summary>
    public static IReadOnlyList<short> Special { get; } = [Turtle, Dragon, Tiger, Phoenix, Wild];

    public static bool IsPlain(short symbol) => symbol is >= Green and <= Red;

    /// <summary>A symbol's name on the wire.</summary>
    public static string Name(short symbol) => symbol switch
    {
        Green => "2",
        Blue => "3",
        Yellow => "4",
        Red => "5",
        Turtle => "T",
        Dragon => "X",
        Tiger => "Y",
        Phoenix => "Z",
        Wild => "K",
        _ => throw new ArgumentOutOfRangeException(nameof(symbol), symbol, "Not a symbol of Tứ Thần Thú."),
    };

    /// <summary>The symbol a wire name names.</summary>
    public static short Parse(string name) => name switch
    {
        "2" => Green,
        "3" => Blue,
        "4" => Yellow,
        "5" => Red,
        "T" => Turtle,
        "X" => Dragon,
        "Y" => Tiger,
        "Z" => Phoenix,
        "K" => Wild,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Not a symbol of Tứ Thần Thú."),
    };

    /// <summary>The cells beside a cell, in the order a cluster is told: above, left, below, right (the recording's order, §2.3).</summary>
    public static IEnumerable<int> Beside(int cell)
    {
        var (reel, row) = (cell / Rows, cell % Rows);
        if (row > 0)
        {
            yield return cell - 1;
        }

        if (reel > 0)
        {
            yield return cell - Rows;
        }

        if (row < Rows - 1)
        {
            yield return cell + 1;
        }

        if (reel < Reels - 1)
        {
            yield return cell + Rows;
        }
    }
}

/// <summary>
/// The paytable in coins (Info_2; docs/HOP-DONG-SLOT-CC30-CASCADE.md §2.3): a cluster of so many cells of a symbol, the Wilds in it counted,
/// pays the coins of its tier. Every recorded line of the tutorial is this table times the coin.
/// </summary>
public static class TuThanThuPaytable
{
    /// <summary>The fewest cells a cluster has (Info_1: four or more side by side).</summary>
    public const int LeastCells = 4;

    // The first size of each tier: 4, 5, 6, 7, 8, 9, 10–12, 13–14, 15–17, 18–20, 21–24, 25.
    private static readonly int[] TierFrom = [4, 5, 6, 7, 8, 9, 10, 13, 15, 18, 21, 25];

    // Coins by tier, a row a symbol in Paying's order: Z, Y, X, T, 5, 4, 3, 2.
    private static readonly int[][] Coins =
    [
        [30, 40, 50, 80, 100, 200, 400, 600, 1_000, 2_000, 8_000, 15_000],
        [20, 30, 40, 60, 70, 100, 200, 400, 500, 1_000, 2_000, 5_000],
        [15, 25, 35, 50, 60, 80, 150, 300, 400, 800, 1_000, 1_200],
        [10, 20, 30, 40, 50, 60, 100, 200, 300, 500, 800, 900],
        [5, 10, 20, 30, 40, 50, 60, 120, 200, 300, 400, 600],
        [4, 8, 12, 15, 20, 40, 50, 100, 150, 200, 300, 500],
        [3, 4, 5, 6, 7, 8, 20, 50, 80, 200, 300, 400],
        [2, 3, 4, 5, 6, 7, 10, 30, 50, 100, 200, 300],
    ];

    /// <summary>The coins a cluster of this symbol and size pays; 0 below <see cref="LeastCells"/> and for a symbol that pays nothing.</summary>
    public static int CoinsOf(short symbol, int cells)
    {
        var row = Index(symbol);
        if (row < 0 || cells < LeastCells)
        {
            return 0;
        }

        var tier = TierFrom.Length - 1;
        while (TierFrom[tier] > Math.Min(cells, TuThanThuSymbols.Cells))
        {
            tier--;
        }

        return Coins[row][tier];
    }

    private static int Index(short symbol)
    {
        for (var at = 0; at < TuThanThuSymbols.Paying.Count; at++)
        {
            if (TuThanThuSymbols.Paying[at] == symbol)
            {
                return at;
            }
        }

        return -1;
    }
}
