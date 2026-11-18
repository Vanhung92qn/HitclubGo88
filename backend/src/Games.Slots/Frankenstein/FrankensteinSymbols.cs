using Games.Slots.Cc30;

namespace Games.Slots.Frankenstein;

/// <summary>
/// Frankenstein's symbols (docs/HOP-DONG-SLOT-CC30-RESPIN.md §3.4.2), by the client's codes: the monster ("2") down to the J, the Wild
/// ("K", which stands in for every symbol but a pin), and the two energy pins no line pays — the Mini pin ("A1", one cell) and the Mega
/// pin ("A", a block of two reels by two rows, MEGA_SYMBOL_CODE, FR:r008/TableModuleConfig9765.ts:24-25).
/// </summary>
public enum FrankensteinSymbol : byte
{
    Monster = 2,
    Scientist = 3,
    Brain = 4,
    Potion = 5,
    Dna = 6,
    Ace = 7,
    King = 8,
    Queen = 9,
    Jack = 10,
    Wild = 11,
    MiniPin = 12,
    MegaPin = 13,
}

/// <summary>
/// Frankenstein's grid and what reads it: five reels of three (TABLE_FORMAT [3,3,3,3,3]), the cells by reel — cell = reel × 3 + row,
/// row 0 at the top (convertSlotMatrix, SL:8490-8498) — twenty fixed lines (FR:r007/PaylineConfig9765.ts:24-45), the paytable in line
/// bets (FRIMG Paytable_1), and the instant cash in total bets by the cells of pins a step shows (FRIMG Info_2).
/// </summary>
public static class FrankensteinSymbols
{
    public const int Columns = 5;
    public const int Rows = 3;
    public const int Cells = Columns * Rows;

    /// <summary>The lines a spin pays on; a total bet is twenty line bets (FRIMG Info_6: "Tổng cược: 20 x [Giá xu]").</summary>
    public const int LineCount = 20;

    /// <summary>The fewest pins of a free spin that hold them for a respin ("Tiếp Năng Lượng", FRIMG Info_3).</summary>
    public const int RespinPins = 5;

    /// <summary>The fewest pins that pay the instant cash (FRIMG Info_2).</summary>
    public const int LeastCashPins = 6;

    /// <summary>A grid of pins: the level's GRAND (FRIMG Info_5).</summary>
    public const int JackpotPins = Cells;

    // The rows each line takes, reel 1 to 5 (FR:r007/PaylineConfig9765.ts:24-45; FRIMG Paytable_2).
    private static readonly int[][] LineRows =
    [
        [0, 0, 0, 0, 0], [0, 0, 1, 2, 2], [0, 1, 0, 1, 0], [0, 1, 1, 1, 0], [0, 1, 2, 1, 0],
        [0, 2, 0, 2, 0], [1, 0, 0, 0, 1], [1, 0, 1, 0, 1], [1, 1, 0, 1, 1], [1, 1, 1, 1, 1],
        [1, 1, 2, 1, 1], [1, 2, 1, 2, 1], [1, 2, 2, 2, 1], [2, 0, 1, 0, 2], [2, 0, 2, 0, 2],
        [2, 1, 0, 1, 2], [2, 1, 1, 1, 2], [2, 1, 2, 1, 2], [2, 2, 1, 0, 0], [2, 2, 2, 2, 2],
    ];

    /// <summary>The twenty lines as cells of the grid.</summary>
    public static PayLines Lines { get; } = new([.. LineRows.Select(rows => (IReadOnlyList<int>)[.. rows.Select((row, reel) => (reel * Rows) + row)])], Cells);

    /// <summary>The instant cash in total bets by the pins of a step, 6 to 14 (FRIMG Info_2); 15 is the GRAND.</summary>
    private static readonly int[] CashTimes = [5, 10, 20, 30, 50, 100, 200, 300, 500];

    /// <summary>The client's code of a symbol, as <c>mx</c> carries it.</summary>
    public static string Code(FrankensteinSymbol symbol) => symbol switch
    {
        FrankensteinSymbol.Jack => "J",
        FrankensteinSymbol.Wild => "K",
        FrankensteinSymbol.MiniPin => "A1",
        FrankensteinSymbol.MegaPin => "A",
        >= FrankensteinSymbol.Monster and <= FrankensteinSymbol.Queen => ((int)symbol).ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => throw new ArgumentOutOfRangeException(nameof(symbol), symbol, "Not a symbol of Frankenstein."),
    };

    /// <summary>The symbol of a client's code.</summary>
    public static FrankensteinSymbol Of(string code) => code switch
    {
        "2" => FrankensteinSymbol.Monster,
        "3" => FrankensteinSymbol.Scientist,
        "4" => FrankensteinSymbol.Brain,
        "5" => FrankensteinSymbol.Potion,
        "6" => FrankensteinSymbol.Dna,
        "7" => FrankensteinSymbol.Ace,
        "8" => FrankensteinSymbol.King,
        "9" => FrankensteinSymbol.Queen,
        "J" => FrankensteinSymbol.Jack,
        "K" => FrankensteinSymbol.Wild,
        "A1" => FrankensteinSymbol.MiniPin,
        "A" => FrankensteinSymbol.MegaPin,
        _ => throw new FormatException($"\"{code}\" is no symbol of Frankenstein."),
    };

    public static bool IsPin(FrankensteinSymbol symbol) => symbol is FrankensteinSymbol.MiniPin or FrankensteinSymbol.MegaPin;

    /// <summary>
    /// What a combination of <paramref name="count"/> cells pays, in line bets (FRIMG Paytable_1): the Wild its own 20 / 40 / 100 like
    /// the monster's; the pins nothing.
    /// </summary>
    public static int PayOf(FrankensteinSymbol symbol, int count)
    {
        if (count is < 3 or > Columns)
        {
            return 0;
        }

        var (three, four, five) = symbol switch
        {
            FrankensteinSymbol.Wild or FrankensteinSymbol.Monster => (20, 40, 100),
            FrankensteinSymbol.Scientist => (15, 30, 60),
            FrankensteinSymbol.Brain => (12, 25, 50),
            FrankensteinSymbol.Potion => (10, 20, 40),
            FrankensteinSymbol.Dna => (8, 15, 30),
            FrankensteinSymbol.Ace or FrankensteinSymbol.King => (5, 10, 20),
            FrankensteinSymbol.Queen or FrankensteinSymbol.Jack => (3, 5, 10),
            _ => (0, 0, 0),
        };
        return count switch { 3 => three, 4 => four, _ => five };
    }

    /// <summary>
    /// What each line of a grid pays (§3.4.4): from reel 1, the Wild standing in for every symbol but a pin, a pin cutting the line;
    /// each line its best combination, a run of Wilds and a run of a symbol that pay the same told as the symbol's (TD[7] lines 12, 13:
    /// K,K,K,5,7 ⇒ "12;4;10000.0000;5"). <see cref="LinePay.Value"/> is in line bets.
    /// </summary>
    public static IReadOnlyList<LinePay> LinesOf(IReadOnlyList<FrankensteinSymbol> grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        LineCell[] cells = [.. grid.Select(symbol => new LineCell(IsPin(symbol) ? LineCell.Breaks : (int)symbol, symbol == FrankensteinSymbol.Wild))];
        return Lines.Read(cells, (int)FrankensteinSymbol.Wild, 3, (symbol, count, _) => PayOf((FrankensteinSymbol)symbol, count));
    }

    /// <summary>The cells of pins a grid shows, Mini and Mega alike, as the client counts them (FR:r001/DataStore9765.ts:44-46).</summary>
    public static int PinsOf(IReadOnlyList<FrankensteinSymbol> grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        return grid.Count(IsPin);
    }

    /// <summary>The cells of Mini pins a grid shows: what a free spin needs five of to respin, and what each respin adds to.</summary>
    public static int MiniPinsOf(IReadOnlyList<FrankensteinSymbol> grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        return grid.Count(symbol => symbol == FrankensteinSymbol.MiniPin);
    }

    /// <summary>The instant cash of so many pins, in total bets: 5 for 6 pins … 500 for 14; 0 below 6, and for 15 (the GRAND instead).</summary>
    public static int CashTimesOf(int pins) => pins is >= LeastCashPins and < JackpotPins ? CashTimes[pins - LeastCashPins] : 0;

    /// <summary>The cells a respin draws again: every one that holds no Mini pin (<c>rSi</c>; FR:r008/StickySymbolConfig9765.ts:21).</summary>
    public static IReadOnlyList<int> RespunOf(IReadOnlyList<FrankensteinSymbol> grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        return [.. Enumerable.Range(0, grid.Count).Where(cell => grid[cell] != FrankensteinSymbol.MiniPin)];
    }
}

/// <summary>
/// A Mega pin the grid shows (§3.5.2, §3.7.2): a block two reels wide and two rows high, its left reel <see cref="Column"/>. A whole
/// block (<see cref="Full"/>) sits on rows <see cref="Row"/> and <see cref="Row"/> + 1 and opens the free game; a block the grid cuts
/// shows one row of it — the top row (0) the block's lower half, the bottom row (2) its upper half — and opens nothing.
/// </summary>
/// <param name="Column">The block's left reel, 0 to 3.</param>
/// <param name="Row">A whole block's top row (0 or 1); a cut block's one row (0 or 2).</param>
public sealed record FrankensteinMega(int Column, int Row, bool Full)
{
    /// <summary>Where a whole block may sit: four pairs of reels, two pairs of rows.</summary>
    public static IReadOnlyList<FrankensteinMega> WholePlaces { get; } =
        [.. from column in Enumerable.Range(0, FrankensteinSymbols.Columns - 1) from row in new[] { 0, 1 } select new FrankensteinMega(column, row, true)];

    /// <summary>Where a cut block may show: four pairs of reels, the top row or the bottom one.</summary>
    public static IReadOnlyList<FrankensteinMega> CutPlaces { get; } =
        [.. from column in Enumerable.Range(0, FrankensteinSymbols.Columns - 1) from row in new[] { 0, 2 } select new FrankensteinMega(column, row, false)];

    /// <summary>The block's cells in the grid, ascending (left reel first): <c>fBi</c> "7,8,10,11", <c>hBi</c> "0,3".</summary>
    public IReadOnlyList<int> Cells
    {
        get
        {
            if (Column is < 0 or >= FrankensteinSymbols.Columns - 1 || (Full ? Row is not (0 or 1) : Row is not (0 or 2)))
            {
                throw new InvalidOperationException($"No Mega pin sits at reel {Column}, row {Row}.");
            }

            var left = Column * FrankensteinSymbols.Rows;
            var right = left + FrankensteinSymbols.Rows;
            return Full ? [left + Row, left + Row + 1, right + Row, right + Row + 1] : [left + Row, right + Row];
        }
    }

    /// <summary>The block as <c>fBi</c> (whole) or <c>hBi</c> (cut) carries it.</summary>
    public override string ToString() => string.Join(',', Cells);
}
