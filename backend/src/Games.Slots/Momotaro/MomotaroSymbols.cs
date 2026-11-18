using Games.Slots.Cc30;

namespace Games.Slots.Momotaro;

/// <summary>
/// Momotaro's symbols (docs/HOP-DONG-SLOT-CC30-RESPIN.md §4.4.2), by the client's codes: the eight plain ones ("2" peach … "9" J), Momotaro
/// ("K", a Wild that slashes in a cross), his three animals — the dog ("R1", the respin), the monkey ("R2", turns or slays what is in its
/// reach), the pheasant ("R3", multiplies a row) — each a Wild of its own ("K1"–"K3") when Momotaro shows; the Oni soldier ("R4", which cuts a
/// line) and the slain one ("K4", a Wild); and the Oni King ("JP", a 2×2 Wild of the free game).
/// </summary>
public enum MomotaroSymbol : byte
{
    Peach = 2,
    Armor = 3,
    Geta = 4,
    Flag = 5,
    Ace = 6,
    King = 7,
    Queen = 8,
    Jack = 9,
    /// <summary>Momotaro himself ("K"): a Wild that slashes the Oni of his cross.</summary>
    Hero = 10,
    Dog = 11,
    Monkey = 12,
    Pheasant = 13,
    Oni = 14,
    DogWild = 15,
    MonkeyWild = 16,
    PheasantWild = 17,
    OniSlain = 18,
    OniKing = 19,
}

/// <summary>
/// Momotaro's grid and what reads it: six reels of four (NORMAL_TABLE_FORMAT [4,4,4,4,4,4], MOCFG:124-125), the cells by reel — cell = reel × 4
/// + row, row 0 at the top — twenty-five fixed lines (PAY_LINE_MATRIX, MOCFG:215-241), and the paytable in line bets (MOIMG 4).
/// </summary>
public static class MomotaroSymbols
{
    public const int Columns = 6;
    public const int Rows = 4;
    public const int Cells = Columns * Rows;

    /// <summary>The lines a spin pays on; a total bet is twenty-five line bets (MOIMG 6: "Tổng cược = [Cược] × [Tổng số dòng]").</summary>
    public const int LineCount = 25;

    private static readonly int[][] LineRows =
    [
        [1, 1, 1, 1, 1, 1], [0, 0, 0, 0, 0, 0], [2, 2, 2, 2, 2, 2], [3, 3, 3, 3, 3, 3], [1, 0, 0, 0, 0, 1],
        [1, 2, 2, 2, 2, 1], [0, 1, 1, 1, 1, 0], [2, 1, 1, 1, 1, 2], [2, 3, 3, 3, 3, 2], [3, 2, 2, 2, 2, 3],
        [1, 1, 0, 0, 1, 1], [1, 1, 2, 2, 1, 1], [0, 0, 1, 1, 0, 0], [2, 2, 1, 1, 2, 2], [2, 2, 3, 3, 2, 2],
        [3, 3, 2, 2, 3, 3], [1, 0, 1, 0, 1, 0], [1, 2, 1, 2, 1, 2], [1, 2, 3, 2, 1, 0], [0, 1, 0, 1, 0, 1],
        [0, 1, 2, 3, 2, 1], [2, 1, 2, 1, 2, 1], [2, 1, 0, 1, 2, 3], [2, 3, 2, 3, 2, 3], [3, 2, 3, 2, 3, 2],
    ];

    /// <summary>The twenty-five lines as cells of the grid.</summary>
    public static PayLines Lines { get; } = new([.. LineRows.Select(rows => (IReadOnlyList<int>)[.. rows.Select((row, reel) => (reel * Rows) + row)])], Cells);

    /// <summary>The cell of a reel and a row.</summary>
    public static int CellOf(int reel, int row) => (reel * Rows) + row;

    public static int ReelOf(int cell) => cell / Rows;

    public static int RowOf(int cell) => cell % Rows;

    /// <summary>The client's code of a symbol, as <c>mx</c> carries it.</summary>
    public static string Code(MomotaroSymbol symbol) => symbol switch
    {
        >= MomotaroSymbol.Peach and <= MomotaroSymbol.Jack => ((int)symbol).ToString(System.Globalization.CultureInfo.InvariantCulture),
        MomotaroSymbol.Hero => "K",
        MomotaroSymbol.Dog => "R1",
        MomotaroSymbol.Monkey => "R2",
        MomotaroSymbol.Pheasant => "R3",
        MomotaroSymbol.Oni => "R4",
        MomotaroSymbol.DogWild => "K1",
        MomotaroSymbol.MonkeyWild => "K2",
        MomotaroSymbol.PheasantWild => "K3",
        MomotaroSymbol.OniSlain => "K4",
        MomotaroSymbol.OniKing => "JP",
        _ => throw new ArgumentOutOfRangeException(nameof(symbol), symbol, "Not a symbol of Momotaro."),
    };

    /// <summary>The symbol of a client's code.</summary>
    public static MomotaroSymbol Of(string code) => code switch
    {
        "K" => MomotaroSymbol.Hero,
        "R1" => MomotaroSymbol.Dog,
        "R2" => MomotaroSymbol.Monkey,
        "R3" => MomotaroSymbol.Pheasant,
        "R4" => MomotaroSymbol.Oni,
        "K1" => MomotaroSymbol.DogWild,
        "K2" => MomotaroSymbol.MonkeyWild,
        "K3" => MomotaroSymbol.PheasantWild,
        "K4" => MomotaroSymbol.OniSlain,
        "JP" => MomotaroSymbol.OniKing,
        { Length: 1 } digit when digit[0] is >= '2' and <= '9' => (MomotaroSymbol)(digit[0] - '0'),
        _ => throw new FormatException($"\"{code}\" is no symbol of Momotaro."),
    };

    /// <summary>
    /// A Wild on the lines (SPECIAL_WILD_LIST "K K1 K2 K3 K4", MOCFG:179, and the Oni King: MOIMG 4's six Wilds). The animals and the Oni soldier
    /// are not: they cut a line (MOT frames 1, 2, 5, 6).
    /// </summary>
    public static bool IsWild(MomotaroSymbol symbol) =>
        symbol is MomotaroSymbol.Hero or MomotaroSymbol.DogWild or MomotaroSymbol.MonkeyWild or MomotaroSymbol.PheasantWild or MomotaroSymbol.OniSlain
            or MomotaroSymbol.OniKing;

    public static bool IsPlain(MomotaroSymbol symbol) => symbol is >= MomotaroSymbol.Peach and <= MomotaroSymbol.Jack;

    /// <summary>A dog, as drawn or as Momotaro's Wild: what holds the grid for a respin (MOIMG 1).</summary>
    public static bool IsDog(MomotaroSymbol symbol) => symbol is MomotaroSymbol.Dog or MomotaroSymbol.DogWild;

    /// <summary>
    /// What a combination of <paramref name="count"/> cells pays, in line bets (MOIMG 4): 3 / 4 / 5 / 6 of a plain symbol; six Wilds 200; a
    /// shorter run of Wilds alone nothing.
    /// </summary>
    public static int PayOf(MomotaroSymbol symbol, int count)
    {
        if (IsWild(symbol))
        {
            return count == Columns ? 200 : 0;
        }

        int[] pays = symbol switch
        {
            MomotaroSymbol.Peach => [25, 50, 80, 100],
            MomotaroSymbol.Armor => [20, 40, 60, 80],
            MomotaroSymbol.Geta or MomotaroSymbol.Flag => [10, 20, 40, 60],
            MomotaroSymbol.Ace or MomotaroSymbol.King => [5, 15, 30, 40],
            MomotaroSymbol.Queen or MomotaroSymbol.Jack => [5, 10, 20, 30],
            _ => [0, 0, 0, 0],
        };
        return count is >= 3 and <= Columns ? pays[count - 3] : 0;
    }

    /// <summary>
    /// What each line of a grid pays (§4.4.3), from reel 1: its best combination of three cells or more, the multiplier of each counted
    /// (<see cref="LineMultiplier"/>). <see cref="LinePay.Value"/> is in line bets, the multiplier in it; a run of Wilds alone is told by
    /// <see cref="LinePay.Symbol"/> = <see cref="MomotaroSymbol.Hero"/>.
    /// </summary>
    /// <param name="multipliers">The cells the pheasants raised and by how much (<c>mul</c>).</param>
    /// <param name="kingMultiplier">The Oni King's multiplier (<c>oKM</c>), once on a combination it is in; 0 outside the free game.</param>
    public static IReadOnlyList<LinePay> LinesOf(IReadOnlyList<MomotaroSymbol> grid, IReadOnlyDictionary<int, int> multipliers, int kingMultiplier)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(multipliers);
        LineCell[] cells = [.. grid.Select(symbol => new LineCell(IsPlain(symbol) || IsWild(symbol) ? (int)symbol : LineCell.Breaks, IsWild(symbol)))];
        return Lines.Read(
            cells,
            (int)MomotaroSymbol.Hero,
            3,
            (symbol, count, at) => (long)PayOf((MomotaroSymbol)symbol, count) * LineMultiplier(grid, at, multipliers, kingMultiplier));
    }

    /// <summary>
    /// The multiplier of a combination (§4.4.3, 98/98 lines of the recording): the sum of the pheasants' multipliers on its cells, plus the Oni
    /// King's once when one of its cells is the King; 1 when nothing raised it.
    /// </summary>
    public static int LineMultiplier(IReadOnlyList<MomotaroSymbol> grid, IReadOnlyList<int> cells, IReadOnlyDictionary<int, int> multipliers, int kingMultiplier)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentNullException.ThrowIfNull(multipliers);
        var sum = cells.Sum(cell => multipliers.TryGetValue(cell, out var times) ? times : 0);
        if (cells.Any(cell => grid[cell] == MomotaroSymbol.OniKing))
        {
            sum += kingMultiplier;
        }

        return Math.Max(1, sum);
    }

    /// <summary>The multiplier of a line as the frame tells it (<c>pl</c> field 5): <see cref="LineMultiplier"/> of the combination's cells.</summary>
    public static int MultiplierOf(LinePay line, IReadOnlyList<MomotaroSymbol> grid, IReadOnlyDictionary<int, int> multipliers, int kingMultiplier)
    {
        ArgumentNullException.ThrowIfNull(line);
        return LineMultiplier(grid, line.Cells, multipliers, kingMultiplier);
    }
}
