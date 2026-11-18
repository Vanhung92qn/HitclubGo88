using Games.Slots.Cc30;

namespace Games.Slots.BiNgo;

/// <summary>
/// Bí Ngô's symbols (docs/HOP-DONG-SLOT-CC30-RESPIN.md §2.4): the five high ones ("2"–"6", HIGHPAY_SYMBOL, Config9801.ts:176), the
/// five cards, the Wild ("K") and the Scatter ("A"), by the client's codes (NORMAL_SYMBOLS, Config9801.ts:148).
/// </summary>
public enum BiNgoSymbol : byte
{
    Spider = 2,
    Cat = 3,
    Bat = 4,
    Frog = 5,
    Bird = 6,
    Ace = 7,
    King = 8,
    Queen = 9,
    Jack = 10,
    Ten = 11,
    Wild = 12,
    Scatter = 13,
}

/// <summary>
/// A cell of the grid: its symbol and its mark (DataStore9801.ts:140-148, 225-256) — a Wild's multiplier ("K-2", "K-3"; 0 for a
/// plain "K"), a Scatter's push of the moon ("A-1"; 0 for an "A" that pushes nothing).
/// </summary>
public readonly record struct BiNgoCell(BiNgoSymbol Symbol, int Mark = 0)
{
    public bool IsWild => Symbol == BiNgoSymbol.Wild;

    /// <summary>One of the five high symbols, the ones a Wild beside them may turn (BNIMG 1, 3).</summary>
    public bool IsHigh => Symbol is >= BiNgoSymbol.Spider and <= BiNgoSymbol.Bird;

    /// <summary>A Scatter that pushes the moon a step ("A-1").</summary>
    public bool PushesMoon => Symbol == BiNgoSymbol.Scatter && Mark == 1;

    /// <summary>What the Wild adds to the multiplier of a line it pays on: its own, 0 for a plain one.</summary>
    public int Multiplier => IsWild ? Mark : 0;

    /// <summary>The cell as the frame writes it: "9", "K", "K-3", "A-1".</summary>
    public override string ToString() => Mark > 0 ? string.Concat(BiNgoSymbols.Code(Symbol), "-", Mark.ToString(System.Globalization.CultureInfo.InvariantCulture)) : BiNgoSymbols.Code(Symbol);

    /// <summary>A cell as a frame wrote it.</summary>
    public static BiNgoCell Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var dash = text.IndexOf('-', StringComparison.Ordinal);
        var symbol = BiNgoSymbols.Of(dash < 0 ? text : text[..dash]);
        var mark = dash < 0 ? 0 : int.Parse(text[(dash + 1)..], System.Globalization.CultureInfo.InvariantCulture);
        if (mark != 0 && !(symbol == BiNgoSymbol.Wild && mark is 2 or 3) && !(symbol == BiNgoSymbol.Scatter && mark == 1))
        {
            throw new FormatException($"\"{text}\" is no cell of Bí Ngô.");
        }

        return new BiNgoCell(symbol, mark);
    }
}

/// <summary>Bí Ngô's codes, table and lines.</summary>
public static class BiNgoSymbols
{
    public const int Columns = 5;
    public const int Rows = 3;
    public const int Cells = Columns * Rows;

    /// <summary>How many cells a line combination takes at least.</summary>
    public const int LeastCount = 3;

    private static readonly string[] Codes = ["", "", "2", "3", "4", "5", "6", "7", "8", "9", "J", "Q", "K", "A"];

    /// <summary>
    /// The 15 lines (PAY_LINE_MATRIX, Config9801.ts:159-175; BNIMG 6): each reel's row. The grid is written reel after reel, a reel's
    /// three rows top to bottom (cell = reel × 3 + row): nFRi "3" is the fourth reel's cells 9, 10, 11 (TutorialData9801.json v 4).
    /// </summary>
    public static readonly PayLines Lines = new(
        [.. new int[][]
        {
            [1, 1, 1, 1, 1], [0, 0, 0, 0, 0], [2, 2, 2, 2, 2], [1, 0, 0, 0, 1], [1, 2, 2, 2, 1],
            [0, 1, 1, 1, 0], [2, 1, 1, 1, 2], [0, 1, 0, 1, 0], [1, 0, 1, 0, 1], [1, 2, 1, 2, 1],
            [2, 1, 2, 1, 2], [2, 1, 0, 1, 2], [0, 1, 2, 1, 0], [2, 2, 1, 0, 0], [0, 0, 1, 2, 2],
        }.Select(rows => (IReadOnlyList<int>)[.. rows.Select((row, reel) => (reel * Rows) + row)])],
        Cells);

    /// <summary>What a line pays, in line bets, for 3, 4, 5 of a symbol (BNIMG 5); the Scatter pays nothing.</summary>
    public static int Pays(BiNgoSymbol symbol, int count)
    {
        if (count is < LeastCount or > Columns)
        {
            return 0;
        }

        int[] row = symbol switch
        {
            BiNgoSymbol.Wild => [30, 60, 150],
            BiNgoSymbol.Spider => [25, 50, 100],
            BiNgoSymbol.Cat or BiNgoSymbol.Bat => [20, 40, 80],
            BiNgoSymbol.Frog => [15, 30, 60],
            BiNgoSymbol.Bird => [8, 15, 40],
            BiNgoSymbol.Ace => [5, 10, 25],
            BiNgoSymbol.King or BiNgoSymbol.Queen or BiNgoSymbol.Jack => [3, 8, 15],
            BiNgoSymbol.Ten => [2, 5, 10],
            _ => [0, 0, 0],
        };
        return row[count - LeastCount];
    }

    /// <summary>A symbol's code on the wire.</summary>
    public static string Code(BiNgoSymbol symbol) => Codes[(int)symbol];

    /// <summary>The symbol of a code on the wire.</summary>
    public static BiNgoSymbol Of(string code)
    {
        var at = Array.IndexOf(Codes, code);
        return at >= (int)BiNgoSymbol.Spider ? (BiNgoSymbol)at : throw new FormatException($"\"{code}\" is no symbol of Bí Ngô.");
    }

    /// <summary>The reel and row of a cell.</summary>
    public static (int Reel, int Row) At(int cell) => (cell / Rows, cell % Rows);

    /// <summary>The cells beside a cell: above, below, left and right (BNIMG 1, 3).</summary>
    public static IEnumerable<int> Beside(int cell)
    {
        var (reel, row) = At(cell);
        if (row > 0)
        {
            yield return cell - 1;
        }

        if (row < Rows - 1)
        {
            yield return cell + 1;
        }

        if (reel > 0)
        {
            yield return cell - Rows;
        }

        if (reel < Columns - 1)
        {
            yield return cell + Rows;
        }
    }
}
