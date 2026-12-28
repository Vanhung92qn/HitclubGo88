using Games.Slots.Cc30;

namespace Games.Slots.GuardianLions;

/// <summary>
/// Sư Tử Hộ Vệ's symbols, its hundred pay lines and what they pay (Sprites/9775_Info_9.png of bundle ktek_slotv3_9775, read
/// against the recorded frames of _frompack/TutorialData9775_VND.json). The client names each cell by a short text in the grid it
/// is sent (<c>mx</c>) and maps it to a sprite itself: the eight paying symbols are "2".."9" in this order of value, the Scatter
/// is "A" and the Wild is "K" (subgames/ktek_slotv3_9775/scripts/T489/TableModuleConfig9775.ts RANDOM_SYMBOLS_CODE).
/// </summary>
/// <remarks>
/// 🔴 The client's own SYMBOL_CONFIG (scripts/T481/GameConfig9775.ts) names "6" <c>highPay_4</c> and "2" <c>BlueFire</c>: those
/// names are a template's leftovers and say nothing about the pay — that list orders the symbols for the animation only. "6" is
/// one of the cheap suits (2 coins for a run of three) and "2" is the top symbol (25), as the recorded <c>pl</c> of both
/// currencies spells out. The pays below come from the recordings, cross-read against Info_9.png.
/// </remarks>
public static class GuardianLionsSymbols
{
    /// <summary>"K": the Wild. It never lands on a reel — the lion on the right turns drawn symbols into it (Info_2.png).</summary>
    public const short Wild = 1;

    /// <summary>"A": the Scatter, which the lion on the left collects. It is never stood for.</summary>
    public const short Scatter = 2;

    /// <summary>"2": the red guardian lion, the top symbol.</summary>
    public const short RedLion = 3;

    /// <summary>"3": the purple guardian lion.</summary>
    public const short PurpleLion = 4;

    /// <summary>"4": the jade guardian lion.</summary>
    public const short JadeLion = 5;

    /// <summary>"5": the pale guardian lion, the cheapest of the four.</summary>
    public const short PaleLion = 6;

    /// <summary>"6": the heart.</summary>
    public const short Heart = 7;

    /// <summary>"7": the diamond, worth the same as the heart.</summary>
    public const short Diamond = 8;

    /// <summary>"8": the club.</summary>
    public const short Club = 9;

    /// <summary>"9": the spade, worth the same as the club, and the cheapest symbol.</summary>
    public const short Spade = 10;

    /// <summary>Six reels (GameConfig9775.ts:116 TOTAL_COLUMNS).</summary>
    public const int Reels = 6;

    /// <summary>
    /// Eight rows, which is what the wire always carries: 48 cells, whatever the board SHOWS
    /// (GameConfig9775.ts:115 TOTAL_ROWS, :114 TABLE_FORMAT [8,8,8,8,8,8]).
    /// </summary>
    public const int Rows = 8;

    public const int Cells = Reels * Rows;

    /// <summary>
    /// How many of the bottom rows the player sees. A paid spin shows four; every respin adds one; a free spin shows all eight
    /// (SlotSymbolModule9775.ts:401 <c>isVisionSymbol</c>: a cell is seen when its row is at least <c>8 − rowSize</c>).
    /// </summary>
    public const int ShortBoard = 4;

    public const int TallBoard = Rows;

    /// <summary>Forty lines on the short board (GameConfig9775.ts:112 LINE_NUMBER), and fifteen more for each row that grows on.</summary>
    public const int LinesOnShortBoard = 40;

    public const int LinesARow = 15;

    /// <summary>One coin a line of the short board, so a spin costs forty whatever the board grows to (GameConfig9775.ts:113 TOTAL_BET_CREDIT).</summary>
    public const int CoinsASpin = 40;

    /// <summary>The eight paying symbols, from the one worth most.</summary>
    public static readonly IReadOnlyList<short> Paying = [RedLion, PurpleLion, JadeLion, PaleLion, Heart, Diamond, Club, Spade];

    /// <summary>
    /// The hundred lines, line 1 first, each the row it takes on reel 1 … reel 6 (GameConfig9775.ts:11-110 PAY_LINE_MATRIX,
    /// copied here as it stands). 🔴 Their order is the board's: lines 1-40 keep to rows 4-7, 41-55 to rows 3-7, 56-70 to rows
    /// 2-7, 71-85 to rows 1-7, 86-100 to rows 0-7 — so the lines a board of any height plays are its first
    /// <see cref="LineCount"/>, and no line of a taller board ever reaches a row the player cannot see
    /// (<c>GuardianLionsSymbolsTests</c> holds the client to that).
    /// </summary>
    public static readonly IReadOnlyList<IReadOnlyList<int>> LineRows =
    [
        [4, 4, 4, 4, 4, 4], [5, 5, 5, 5, 5, 5], [6, 6, 6, 6, 6, 6], [7, 7, 7, 7, 7, 7],
        [5, 4, 5, 4, 5, 4], [4, 5, 4, 5, 4, 5], [4, 5, 6, 5, 4, 4], [4, 4, 5, 6, 5, 4],
        [7, 6, 5, 6, 7, 7], [7, 7, 6, 5, 6, 7], [6, 7, 7, 7, 7, 6], [7, 6, 6, 6, 6, 7],
        [6, 7, 6, 7, 6, 7], [7, 6, 7, 6, 7, 6], [5, 6, 6, 6, 6, 5], [6, 5, 5, 5, 5, 6],
        [5, 6, 5, 6, 5, 6], [6, 5, 6, 5, 6, 5], [7, 6, 5, 4, 5, 4], [7, 6, 7, 6, 5, 4],
        [5, 6, 7, 7, 6, 5], [7, 6, 5, 5, 6, 7], [6, 5, 6, 7, 6, 5], [5, 6, 7, 6, 5, 6],
        [6, 7, 6, 5, 6, 7], [7, 6, 5, 6, 7, 5], [4, 5, 6, 7, 6, 7], [4, 5, 4, 5, 6, 7],
        [4, 4, 4, 5, 6, 7], [7, 7, 7, 6, 5, 4], [5, 6, 7, 6, 5, 4], [4, 5, 6, 7, 6, 5],
        [7, 6, 5, 4, 5, 6], [6, 5, 4, 5, 6, 7], [5, 4, 5, 6, 7, 6], [6, 7, 6, 5, 4, 5],
        [4, 4, 5, 6, 7, 7], [7, 7, 6, 5, 4, 4], [4, 5, 6, 5, 6, 7], [4, 5, 5, 6, 6, 7],
        [3, 3, 3, 3, 3, 3], [3, 4, 4, 4, 4, 3], [4, 3, 3, 3, 3, 4], [3, 4, 3, 4, 3, 4],
        [4, 3, 4, 3, 4, 3], [3, 4, 5, 5, 4, 3], [5, 4, 3, 3, 4, 5], [4, 3, 4, 5, 4, 3],
        [3, 4, 5, 4, 3, 4], [4, 5, 4, 3, 4, 5], [5, 4, 3, 4, 5, 4], [4, 5, 6, 5, 4, 3],
        [3, 4, 5, 6, 5, 4], [6, 5, 4, 3, 4, 5], [5, 4, 3, 4, 5, 6], [2, 2, 2, 2, 2, 2],
        [2, 3, 3, 3, 3, 2], [3, 2, 2, 2, 2, 3], [2, 3, 2, 3, 2, 3], [3, 2, 3, 2, 3, 2],
        [2, 3, 4, 4, 3, 2], [4, 3, 2, 2, 3, 4], [3, 2, 3, 4, 3, 2], [2, 3, 4, 3, 2, 3],
        [3, 4, 3, 2, 3, 4], [4, 3, 2, 3, 4, 3], [3, 4, 5, 4, 3, 2], [2, 3, 4, 5, 4, 3],
        [5, 4, 3, 2, 3, 4], [4, 3, 2, 3, 4, 5], [1, 1, 1, 1, 1, 1], [1, 2, 2, 2, 2, 1],
        [2, 1, 1, 1, 1, 2], [1, 2, 1, 2, 1, 2], [2, 1, 2, 1, 2, 1], [1, 2, 3, 3, 2, 1],
        [3, 2, 1, 1, 2, 3], [2, 1, 2, 3, 2, 1], [1, 2, 3, 2, 1, 2], [2, 3, 2, 1, 2, 3],
        [3, 2, 1, 2, 3, 2], [2, 3, 4, 3, 2, 1], [1, 2, 3, 4, 3, 2], [4, 3, 2, 1, 2, 3],
        [3, 2, 1, 2, 3, 4], [0, 0, 0, 0, 0, 0], [0, 1, 1, 1, 1, 0], [1, 0, 0, 0, 0, 1],
        [0, 1, 0, 1, 0, 1], [1, 0, 1, 0, 1, 0], [0, 1, 2, 2, 1, 0], [2, 1, 0, 0, 1, 2],
        [1, 0, 1, 2, 1, 0], [0, 1, 2, 1, 0, 1], [1, 2, 1, 0, 1, 2], [2, 1, 0, 1, 2, 1],
        [1, 2, 3, 2, 1, 0], [0, 1, 2, 3, 2, 1], [3, 2, 1, 0, 1, 2], [2, 1, 0, 1, 2, 3],
    ];

    /// <summary>
    /// What a run of three, four, five and six pays in coins (Info_9.png, read against the <c>pl</c> of both recorded
    /// currencies). The Wild pays only on a full line of six, 200 coins: the recorded frame of a board turned entirely Wild
    /// pays 25,000,000 at a coin of 125, which is exactly 100 lines × 200 coins × ×10 (_frompack/TutorialData9775_VND.json,
    /// frame 15).
    /// </summary>
    public static readonly LinePays Pays = new(
        Wild,
        jackpot: null,
        new Dictionary<short, int[]>
        {
            [RedLion] = [0, 0, 0, 25, 50, 100, 150],
            [PurpleLion] = [0, 0, 0, 20, 30, 50, 100],
            [JadeLion] = [0, 0, 0, 10, 15, 25, 50],
            [PaleLion] = [0, 0, 0, 5, 8, 10, 15],
            [Heart] = [0, 0, 0, 2, 3, 5, 8],
            [Diamond] = [0, 0, 0, 2, 3, 5, 8],
            [Club] = [0, 0, 0, 1, 2, 3, 5],
            [Spade] = [0, 0, 0, 1, 2, 3, 5],
            [Wild] = [0, 0, 0, 0, 0, 0, 200],
        },
        Paying);

    /// <summary>The five boards' line tables, by how many rows the board shows: <c>Tables[rowSize]</c> for 4 … 8.</summary>
    private static readonly LineTable?[] Tables = Built();

    /// <summary>How many lines a board of this height plays: 40 on the short board, fifteen more for every row it grows.</summary>
    public static int LineCount(int rowSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rowSize, ShortBoard);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rowSize, TallBoard);
        return LinesOnShortBoard + ((rowSize - ShortBoard) * LinesARow);
    }

    /// <summary>
    /// The lines a board of this height plays, read from reel 1 rightwards (docs/THIET-KE-SLOT-LON.md §3). Every table reads the
    /// whole 48-cell grid: a short board's lines simply never name a row above the window.
    /// </summary>
    public static LineTable LinesOf(int rowSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rowSize, ShortBoard);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rowSize, TallBoard);
        return Tables[rowSize] ?? throw new InvalidOperationException("A board of no line table.");
    }

    /// <summary>The first row a board of this height shows: the window is the bottom <paramref name="rowSize"/> rows.</summary>
    public static int FirstSeenRow(int rowSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rowSize, ShortBoard);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rowSize, TallBoard);
        return Rows - rowSize;
    }

    /// <summary>Whether the player sees this cell on a board of this height.</summary>
    public static bool IsSeen(int cell, int rowSize) => (cell % Rows) >= FirstSeenRow(rowSize);

    /// <summary>How many Scatters the player sees on a board of this height; the ones above the window are not counted.</summary>
    public static int SeenScatters(IReadOnlyList<short> cells, int rowSize)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var seen = 0;
        for (var at = 0; at < cells.Count; at++)
        {
            if (cells[at] == Scatter && IsSeen(at, rowSize))
            {
                seen++;
            }
        }

        return seen;
    }

    /// <summary>Whether the symbol pays by itself: not the Scatter and not the Wild.</summary>
    public static bool PaysAlone(short symbol) => symbol is >= RedLion and <= Spade;

    /// <summary>The symbol's name in the client's grid; the grid carries nothing else.</summary>
    public static string NameOf(short symbol) => symbol switch
    {
        Wild => "K",
        Scatter => "A",
        RedLion => "2",
        PurpleLion => "3",
        JadeLion => "4",
        PaleLion => "5",
        Heart => "6",
        Diamond => "7",
        Club => "8",
        Spade => "9",
        _ => throw new ArgumentOutOfRangeException(nameof(symbol), symbol, "Not a symbol of Sư Tử Hộ Vệ."),
    };

    /// <summary>The symbol a name of the client's grid stands for; null for a name no symbol of this version carries.</summary>
    public static short? Of(string name) => name switch
    {
        "K" => Wild,
        "A" => Scatter,
        "2" => RedLion,
        "3" => PurpleLion,
        "4" => JadeLion,
        "5" => PaleLion,
        "6" => Heart,
        "7" => Diamond,
        "8" => Club,
        "9" => Spade,
        _ => null,
    };

    private static LineTable?[] Built()
    {
        var tables = new LineTable?[TallBoard + 1];
        for (var rowSize = ShortBoard; rowSize <= TallBoard; rowSize++)
        {
            tables[rowSize] = new LineTable(Pays, Reels, Rows, LineRows.Take(LineCount(rowSize)));
        }

        return tables;
    }
}
