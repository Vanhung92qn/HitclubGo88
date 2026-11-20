using System.Globalization;
using Games.Slots.Cc30;

namespace Games.Slots.LocMaNhuY;

/// <summary>
/// Lộc Mã Như Ý's symbols of the grid (docs/HOP-DONG-LOC-MA-NHU-Y.md §4.1), by the client's codes: the gold bag ("2") down to the Q ("J"),
/// and the two Horse Wilds, each a whole reel — the Bronze Horse ("K1") and the Jade Horse ("K2"). The reels never draw a Wild: a Wild
/// is a Horse the bonus cell over reel 5 brought, walking left (IMG 1). <see cref="Wild"/> is no cell: it is what a line of Wilds alone is
/// told as (WILD_SYMBOL "K", LM:r007/BetHistoryConfig9756.ts:29).
/// </summary>
public enum LocMaNhuYSymbol : byte
{
    GoldBag = 2,
    CoinTree = 3,
    JadeRing = 4,
    Scroll = 5,
    SilverIngot = 6,
    Toad = 7,
    Ace = 8,
    King = 9,
    Queen = 10,
    BronzeHorse = 11,
    JadeHorse = 12,
    Wild = 13,
}

/// <summary>
/// The two bonus cells (<c>sSm</c>): the left one, over reel 1, shows the Drum or the Firework (IMG 2); the right one, over reel 5, a Horse
/// (IMG 1); either may show the Scatter (IMG 3) or nothing (LM:r009/TableModuleConfig9756.ts:22; LM:r007/BetHistoryConfig9756.ts:26-33).
/// </summary>
public enum LocMaNhuYBonus : byte
{
    Empty = 0,
    Scatter = 1,
    Drum = 2,
    Firework = 3,
    BronzeHorse = 4,
    JadeHorse = 5,
}

/// <summary>
/// Lộc Mã Như Ý's grid and what reads it: five reels of three (TABLE_FORMAT [3,3,3,3,3,1,1] less its two bonus cells), the cells by reel
/// — cell = reel × 3 + row, row 0 at the top (convertSlotMatrix, SL:8490-8498) — twenty fixed lines (LM:r006/PaylineConfig9756.ts), the
/// paytable in line bets (IMG 5) and the Horses' multipliers (IMG 1, IMG 2).
/// </summary>
public static class LocMaNhuYSymbols
{
    public const int Columns = 5;
    public const int Rows = 3;
    public const int Cells = Columns * Rows;

    /// <summary>The lines a spin pays on; a total bet is twenty line bets (IMG 7: "TỔNG CƯỢC = 20 x [Mức cược]").</summary>
    public const int LineCount = 20;

    /// <summary>The reel a new Horse comes onto: reel 5, under the right bonus cell.</summary>
    public const int EntryColumn = Columns - 1;

    /// <summary>The Jade Horse's multiplier on the reel it comes onto: ×2 (IMG 1).</summary>
    public const int JadeEntryMultiplier = 2;

    // The rows each line takes, reel 1 to 5 (LM:r006/PaylineConfig9756.ts; LM:r007/BetHistoryConfig9756.ts:34-55; IMG 6).
    private static readonly int[][] LineRows =
    [
        [1, 1, 1, 1, 1], [0, 0, 0, 0, 0], [2, 2, 2, 2, 2], [0, 1, 2, 1, 0], [2, 1, 0, 1, 2],
        [0, 0, 1, 0, 0], [2, 2, 1, 2, 2], [1, 2, 2, 2, 1], [1, 0, 0, 0, 1], [1, 0, 1, 0, 1],
        [1, 2, 1, 2, 1], [0, 1, 0, 1, 0], [2, 1, 2, 1, 2], [1, 1, 0, 1, 1], [1, 1, 2, 1, 1],
        [0, 1, 1, 1, 0], [2, 1, 1, 1, 2], [0, 1, 2, 2, 2], [2, 1, 0, 0, 0], [0, 0, 1, 2, 2],
    ];

    /// <summary>The twenty lines as cells of the grid.</summary>
    public static PayLines Lines { get; } = new([.. LineRows.Select(rows => (IReadOnlyList<int>)[.. rows.Select((row, reel) => (reel * Rows) + row)])], Cells);

    /// <summary>The high-paying symbols a Horse that leaves the grid drops (IMG 1: the gold bag, the coin tree, the jade ring).</summary>
    public static IReadOnlyList<LocMaNhuYSymbol> HighPays { get; } = [LocMaNhuYSymbol.GoldBag, LocMaNhuYSymbol.CoinTree, LocMaNhuYSymbol.JadeRing];

    /// <summary>The client's code of a symbol, as <c>mx</c> carries it.</summary>
    public static string Code(LocMaNhuYSymbol symbol) => symbol switch
    {
        LocMaNhuYSymbol.Queen => "J",
        LocMaNhuYSymbol.BronzeHorse => "K1",
        LocMaNhuYSymbol.JadeHorse => "K2",
        LocMaNhuYSymbol.Wild => "K",
        >= LocMaNhuYSymbol.GoldBag and <= LocMaNhuYSymbol.King => ((int)symbol).ToString(CultureInfo.InvariantCulture),
        _ => throw new ArgumentOutOfRangeException(nameof(symbol), symbol, "Not a symbol of Lộc Mã Như Ý."),
    };

    /// <summary>The symbol of a client's code in <c>mx</c>.</summary>
    public static LocMaNhuYSymbol Of(string code) => code switch
    {
        "2" => LocMaNhuYSymbol.GoldBag,
        "3" => LocMaNhuYSymbol.CoinTree,
        "4" => LocMaNhuYSymbol.JadeRing,
        "5" => LocMaNhuYSymbol.Scroll,
        "6" => LocMaNhuYSymbol.SilverIngot,
        "7" => LocMaNhuYSymbol.Toad,
        "8" => LocMaNhuYSymbol.Ace,
        "9" => LocMaNhuYSymbol.King,
        "J" => LocMaNhuYSymbol.Queen,
        "K1" => LocMaNhuYSymbol.BronzeHorse,
        "K2" => LocMaNhuYSymbol.JadeHorse,
        _ => throw new FormatException($"\"{code}\" is no symbol of Lộc Mã Như Ý."),
    };

    /// <summary>The client's code of a bonus cell, as <c>sSm</c> carries it.</summary>
    public static string Code(LocMaNhuYBonus bonus) => bonus switch
    {
        LocMaNhuYBonus.Empty => "E",
        LocMaNhuYBonus.Scatter => "A",
        LocMaNhuYBonus.Drum => "R1",
        LocMaNhuYBonus.Firework => "R2",
        LocMaNhuYBonus.BronzeHorse => "R3",
        LocMaNhuYBonus.JadeHorse => "R4",
        _ => throw new ArgumentOutOfRangeException(nameof(bonus), bonus, "Not a bonus cell of Lộc Mã Như Ý."),
    };

    /// <summary>The bonus cell of a client's code in <c>sSm</c>.</summary>
    public static LocMaNhuYBonus BonusOf(string code) => code switch
    {
        "E" => LocMaNhuYBonus.Empty,
        "A" => LocMaNhuYBonus.Scatter,
        "R1" => LocMaNhuYBonus.Drum,
        "R2" => LocMaNhuYBonus.Firework,
        "R3" => LocMaNhuYBonus.BronzeHorse,
        "R4" => LocMaNhuYBonus.JadeHorse,
        _ => throw new FormatException($"\"{code}\" is no bonus cell of Lộc Mã Như Ý."),
    };

    public static bool IsHorse(LocMaNhuYSymbol symbol) => symbol is LocMaNhuYSymbol.BronzeHorse or LocMaNhuYSymbol.JadeHorse;

    /// <summary>The Wild a horse of the right bonus cell expands into; null for a cell that brings none.</summary>
    public static LocMaNhuYSymbol? HorseOf(LocMaNhuYBonus bonus) => bonus switch
    {
        LocMaNhuYBonus.BronzeHorse => LocMaNhuYSymbol.BronzeHorse,
        LocMaNhuYBonus.JadeHorse => LocMaNhuYSymbol.JadeHorse,
        _ => null,
    };

    /// <summary>
    /// A Horse's multiplier on a reel (IMG 1, IMG 2): the Bronze Horse 1; the Jade Horse ×2 on reel 5 and one more for every reel it walks
    /// — the Drum's two reels two more, the Firework's stand none — so 6 − its reel, from 0 (TD: ×2 on reel 5, ×4 on 3, ×5 on 2, ×6 on 1).
    /// </summary>
    public static int MultiplierOf(LocMaNhuYSymbol horse, int column) => horse switch
    {
        LocMaNhuYSymbol.BronzeHorse => 1,
        LocMaNhuYSymbol.JadeHorse => JadeEntryMultiplier + EntryColumn - column,
        _ => throw new ArgumentOutOfRangeException(nameof(horse), horse, "Not a Horse."),
    };

    /// <summary>The free spins a Horse that leaves the grid in the free game adds: 2 the Jade Horse, 1 the Bronze (IMG 3).</summary>
    public static int SpinsOf(LocMaNhuYSymbol horse) => horse switch
    {
        LocMaNhuYSymbol.BronzeHorse => 1,
        LocMaNhuYSymbol.JadeHorse => 2,
        _ => throw new ArgumentOutOfRangeException(nameof(horse), horse, "Not a Horse."),
    };

    /// <summary>The Horse on each reel of a grid (a whole reel of it), or null; an empty grid — a level never played — has none.</summary>
    public static LocMaNhuYSymbol?[] HorsesOf(IReadOnlyList<LocMaNhuYSymbol> grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        var horses = new LocMaNhuYSymbol?[Columns];
        if (grid.Count == Cells)
        {
            for (var column = 0; column < Columns; column++)
            {
                horses[column] = IsHorse(grid[column * Rows]) ? grid[column * Rows] : null;
            }
        }

        return horses;
    }

    /// <summary>The multiplier of each reel (<c>mWr</c>): a Horse's, 0 for a reel with none.</summary>
    public static int[] MultipliersOf(IReadOnlyList<LocMaNhuYSymbol> grid) =>
        [.. HorsesOf(grid).Select((horse, column) => horse is { } kind ? MultiplierOf(kind, column) : 0)];

    /// <summary>What a combination of <paramref name="count"/> cells of a symbol pays, in line bets, before any multiplier (IMG 5).</summary>
    public static int PayOf(LocMaNhuYSymbol symbol, int count)
    {
        if (count is < 3 or > Columns)
        {
            return 0;
        }

        var (three, four, five) = symbol switch
        {
            LocMaNhuYSymbol.Wild => (0, 0, 150),
            LocMaNhuYSymbol.GoldBag => (25, 50, 100),
            LocMaNhuYSymbol.CoinTree => (20, 40, 80),
            LocMaNhuYSymbol.JadeRing => (15, 30, 60),
            LocMaNhuYSymbol.Scroll => (10, 20, 40),
            LocMaNhuYSymbol.SilverIngot => (8, 15, 30),
            LocMaNhuYSymbol.Toad => (5, 10, 20),
            LocMaNhuYSymbol.Ace or LocMaNhuYSymbol.King or LocMaNhuYSymbol.Queen => (2, 5, 10),
            _ => (0, 0, 0),
        };
        return count switch { 3 => three, 4 => four, _ => five };
    }

    /// <summary>
    /// The multiplier of a combination (Q1): the product of the Jade Horses' multipliers on the reels its cells take — the Bronze Horse's
    /// 1 changes nothing (TD: a Jade ×4 and a Bronze on one line ⇒ ×4). Of a combination on no Horse, 1.
    /// </summary>
    public static int MultiplierOf(IReadOnlyList<LocMaNhuYSymbol> grid, IReadOnlyList<int> cells)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(cells);
        var multiplier = 1;
        foreach (var cell in cells)
        {
            if (IsHorse(grid[cell]))
            {
                multiplier = checked(multiplier * MultiplierOf(grid[cell], cell / Rows));
            }
        }

        return multiplier;
    }

    /// <summary>
    /// What each line of a grid pays (IMG 7): from reel 1, a Horse's reel standing in for every symbol; each line its best combination, a
    /// run of Wilds (five only: 150) and a run of a symbol that pay the same told as the symbol's; the combination times its multiplier.
    /// <see cref="LinePay.Value"/> is in line bets, its multiplier in.
    /// </summary>
    public static IReadOnlyList<LinePay> LinesOf(IReadOnlyList<LocMaNhuYSymbol> grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        LineCell[] cells = [.. grid.Select(symbol => new LineCell((int)symbol, IsHorse(symbol)))];
        return Lines.Read(
            cells,
            (int)LocMaNhuYSymbol.Wild,
            3,
            (symbol, count, taken) => (long)PayOf((LocMaNhuYSymbol)symbol, count) * MultiplierOf(grid, taken));
    }
}
