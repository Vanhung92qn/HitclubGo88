using Games.Slots.Cc30;

namespace Games.Slots.ThoNgo;

/// <summary>
/// What one pay line of Thỏ Ngố won: the family's <see cref="PayLineWin"/> with the multiplier the wild cells of the run carry
/// (the client's <c>pl</c> entry "1;5;48000000.0000;K;20" — line, run, money, symbol, multiplier).
/// </summary>
/// <param name="Line">The line's number, 1-based, as <c>PAY_LINE_MATRIX</c> keys it.</param>
/// <param name="Symbol">The symbol that paid, in this version's codes; for a run of wilds, the FIRST cell's own code.</param>
/// <param name="Run">How many cells the win runs from reel 1, the wilds that stood in counted.</param>
/// <param name="Coins">What the line paid in coins BEFORE the multiplier.</param>
/// <param name="Multiplier">The multiplier of the run: the wild cells' multipliers added, 1 where the run carries none.</param>
public readonly record struct ThoNgoLineWin(int Line, short Symbol, int Run, long Coins, int Multiplier)
{
    /// <summary>What the line really pays, in coins.</summary>
    public long PaidCoins => checked(Coins * Multiplier);
}

/// <summary>
/// Thỏ Ngố's symbols, its twenty-five pay lines and what they pay (Sprites of bundle ktek_slotv3_9697,
/// _autoatlas/trang_197cfd098/9697_Info_5.png and _Info_7.png). The client names each cell by a short text in the grid it is
/// sent (<c>mx</c>) and maps it to a sprite itself: the eight paying symbols are "2".."9" in this order of value, the Scatter
/// "A", the WILD column "K", and the four mooncake wilds "K1".."K4"
/// (scripts/T470/GameConfig9697.ts:17 ALL_SYMBOL_CODE, :19-21 SUB_WILDS, EXPAND_WILDS).
/// </summary>
/// <remarks>
/// 🔴 The four cheapest are drawn as the playing cards A, K, Q and J, but the client's codes for them are "6", "7", "8" and "9"
/// in that order (9697_Info_5.png, read 2026-12-27): the picture's letter is not the code's letter, the same trap as Nhịp Điệu
/// Sân Cỏ's. The names here follow the CODE, which is what the wire and the pay table carry.
///
/// 🔴 A cell of the grid may carry a multiplier after its code — "K-3" for a WILD column of ×3, "K3-2" for a Matcha mooncake,
/// which is always ×2. The code alone is what is kept here; a cell's multiplier is read from the columns standing on the grid
/// (<see cref="MultiplierAt"/>).
/// </remarks>
public static class ThoNgoSymbols
{
    /// <summary>"2": the lion dance head, the top symbol.</summary>
    public const short Lion = 1;

    /// <summary>"3": the lantern.</summary>
    public const short Lantern = 2;

    /// <summary>"4": the drum.</summary>
    public const short Drum = 3;

    /// <summary>"5": the teapot.</summary>
    public const short Teapot = 4;

    /// <summary>"6": drawn as an A, and the dearest of the four letters.</summary>
    public const short Ace = 5;

    /// <summary>"7": drawn as a K.</summary>
    public const short King = 6;

    /// <summary>"8": drawn as a Q.</summary>
    public const short Queen = 7;

    /// <summary>"9": drawn as a J, the cheapest symbol.</summary>
    public const short Jack = 8;

    /// <summary>The Scatter ("A"), the mooncake moulds: three of them open the free game, and it never shows inside one (Info_3.png).</summary>
    public const short Scatter = 9;

    /// <summary>The WILD column ("K"), which a full gift box turns a whole reel into; its multiplier rides on the cell's name ("K-3").</summary>
    public const short Column = 10;

    /// <summary>Bánh Thập Cẩm ("K1"), the orange mooncake: a wild that pays a hot bonus of half a total bet (Info_1.png).</summary>
    public const short Mixed = 11;

    /// <summary>Bánh Khoai Môn ("K2"), the taro mooncake: a wild that stays on the grid one more spin (Info_1.png).</summary>
    public const short Taro = 12;

    /// <summary>Bánh Matcha ("K3"), the green mooncake: a wild worth ×2 on every winning line it stands on (Info_1.png).</summary>
    public const short Matcha = 13;

    /// <summary>Bánh Tuyết ("K4"), the snowskin mooncake: a plain wild (Info_1.png).</summary>
    public const short Snow = 14;

    /// <summary>Five reels of four, twenty-five lines (GameConfig9697.ts:14-15 TABLE_FORMAT, LINE_NUMBER).</summary>
    public const int Rows = 4;

    public const int Reels = 5;

    public const int Cells = Reels * Rows;

    /// <summary>One coin a line, so a spin costs twenty-five (Info_7.png, "Tổng cược = 25 x Mức cược").</summary>
    public const int CoinsASpin = 25;

    /// <summary>What a Matcha mooncake is worth on a line, always (every recorded cell of it reads "K3-2").</summary>
    public const int MatchaMultiplier = 2;

    /// <summary>The paying symbols, from the one worth most.</summary>
    public static readonly IReadOnlyList<short> Paying = [Lion, Lantern, Drum, Teapot, Ace, King, Queen, Jack];

    /// <summary>The four mooncake wilds the rabbit throws, in the order of their codes.</summary>
    public static readonly IReadOnlyList<short> Cakes = [Mixed, Taro, Matcha, Snow];

    /// <summary>
    /// The twenty-five lines, line 1 first, each the row it takes on reel 1 … reel 5
    /// (scripts/T477/PaylineConfig9697.ts:18-44 PAY_LINE_MATRIX).
    /// </summary>
    public static readonly IReadOnlyList<IReadOnlyList<int>> LineRows =
    [
        [0, 0, 0, 0, 0], [1, 1, 1, 1, 1], [2, 2, 2, 2, 2], [3, 3, 3, 3, 3], [0, 1, 0, 1, 0],
        [1, 2, 1, 2, 1], [2, 3, 2, 3, 2], [1, 0, 1, 0, 1], [2, 1, 2, 1, 2], [3, 2, 3, 2, 3],
        [0, 0, 1, 0, 0], [1, 1, 2, 1, 1], [1, 1, 0, 1, 1], [2, 2, 1, 2, 2], [3, 3, 2, 3, 3],
        [0, 1, 1, 1, 0], [1, 2, 2, 2, 1], [2, 3, 3, 3, 2], [1, 0, 0, 0, 1], [2, 1, 1, 1, 2],
        [3, 2, 2, 2, 3], [0, 1, 2, 1, 0], [1, 2, 3, 2, 1], [2, 1, 0, 1, 2], [3, 2, 1, 2, 3],
    ];

    /// <summary>
    /// What a run of three, four and five pays in coins (Info_5.png). Every wild reads as one code (<see cref="Fold"/>): a line
    /// of wilds alone pays 600, which is the WILD column's own row of the table. Proved to the coin against all nine recorded
    /// frames of _frompack/9697_TutorialData_VND.json (ThoNgoRecordedSessionTests).
    /// </summary>
    public static readonly LinePays Pays = new(
        Column,
        jackpot: null,
        new Dictionary<short, int[]>
        {
            [Lion] = [0, 0, 0, 20, 80, 300],
            [Lantern] = [0, 0, 0, 15, 60, 200],
            [Drum] = [0, 0, 0, 12, 40, 120],
            [Teapot] = [0, 0, 0, 10, 30, 80],
            [Ace] = [0, 0, 0, 8, 20, 60],
            [King] = [0, 0, 0, 6, 15, 40],
            [Queen] = [0, 0, 0, 4, 10, 25],
            [Jack] = [0, 0, 0, 2, 5, 10],
            [Column] = [0, 0, 0, 30, 150, 600],
        },
        Paying);

    /// <summary>The twenty-five lines and their pays, read from reel 1 rightwards (docs/THIET-KE-SLOT-LON.md §3).</summary>
    public static readonly LineTable Lines = new(Pays, Reels, Rows, LineRows);

    /// <summary>Whether the symbol is a wild of any kind: the WILD column, or one of the four mooncakes.</summary>
    public static bool IsWild(short symbol) => symbol is Column or Mixed or Taro or Matcha or Snow;

    /// <summary>Whether the symbol is one of the four mooncakes the rabbit throws.</summary>
    public static bool IsCake(short symbol) => symbol is Mixed or Taro or Matcha or Snow;

    /// <summary>Whether the symbol pays by itself: not the Scatter and not a wild.</summary>
    public static bool PaysAlone(short symbol) => symbol is >= Lion and <= Jack;

    /// <summary>The reel a cell sits on.</summary>
    public static int ReelOf(int cell) => cell / Rows;

    /// <summary>The row a cell sits on, 0 at the top.</summary>
    public static int RowOf(int cell) => cell % Rows;

    /// <summary>The cell of a reel and a row.</summary>
    public static int CellAt(int reel, int row) => (reel * Rows) + row;

    /// <summary>The top cell of a reel: where a WILD column's own numbers are told (the client's instant-cash and sticky lists).</summary>
    public static int TopOf(int reel) => reel * Rows;

    /// <summary>
    /// What a cell is worth as a multiplier: a Matcha mooncake is always ×2, a WILD column cell carries the multiplier of the
    /// column standing on its reel, and every other cell carries none (0).
    /// </summary>
    /// <param name="columnMultipliers">Each reel's standing WILD column multiplier, 0 for a reel with none.</param>
    public static int MultiplierAt(short symbol, int reel, IReadOnlyList<int> columnMultipliers)
    {
        ArgumentNullException.ThrowIfNull(columnMultipliers);
        return symbol switch
        {
            Matcha => MatchaMultiplier,
            Column => columnMultipliers[reel],
            _ => 0,
        };
    }

    /// <summary>
    /// The grid with every wild read as the one code <see cref="Pays"/> knows: the WILD column and the four mooncakes all stand
    /// for the same symbols and run on the same row of the table, so the line reader sees one wild
    /// (PaylineConfig9697.ts:17 WILD_CODE_CONFIG lists exactly those five).
    /// </summary>
    public static short[] Fold(IReadOnlyList<short> matrix)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        var folded = new short[matrix.Count];
        for (var at = 0; at < matrix.Count; at++)
        {
            folded[at] = IsWild(matrix[at]) ? Column : matrix[at];
        }

        return folded;
    }

    /// <summary>
    /// What these cells win, line by line: the line reader on the folded grid, each win multiplied by the wild cells its run
    /// covers — the multipliers ADD, and a run carrying none pays ×1 (recorded frame 9, line 1 over K-3, K-3, K3-2, K-10, K-2
    /// reads "20"). A line of wilds is told under the code its FIRST cell really shows ("K1" where a Thập Cẩm opens it).
    /// </summary>
    /// <param name="matrix">The grid the client is sent, by reel, row 0 at the top.</param>
    /// <param name="columnMultipliers">Each reel's standing WILD column multiplier, 0 for a reel with none.</param>
    public static IReadOnlyList<ThoNgoLineWin> ReadLines(IReadOnlyList<short> matrix, IReadOnlyList<int> columnMultipliers)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(columnMultipliers);
        if (matrix.Count != Cells)
        {
            throw new ArgumentException("Five reels of four.", nameof(matrix));
        }

        if (columnMultipliers.Count != Reels)
        {
            throw new ArgumentException("One multiplier a reel.", nameof(columnMultipliers));
        }

        var read = Lines.Read(Fold(matrix));
        var told = new ThoNgoLineWin[read.Count];
        for (var at = 0; at < read.Count; at++)
        {
            var win = read[at];
            var rows = Lines.Of(win.Line);
            var multiplier = 0;
            for (var reel = 0; reel < win.Run; reel++)
            {
                multiplier += MultiplierAt(matrix[CellAt(reel, rows[reel])], reel, columnMultipliers);
            }

            var symbol = win.Symbol == Column ? matrix[CellAt(0, rows[0])] : win.Symbol;
            told[at] = new ThoNgoLineWin(win.Line, symbol, win.Run, win.Coins, Math.Max(1, multiplier));
        }

        return told;
    }

    /// <summary>The cells these wins cover between them, ascending, each once: what <c>Cc30SlotGrid.Lit</c> is told.</summary>
    public static IReadOnlyList<int> Lit(IEnumerable<ThoNgoLineWin> wins)
    {
        ArgumentNullException.ThrowIfNull(wins);
        return Lines.Lit(wins.Select(win => new PayLineWin(win.Line, win.Symbol, win.Run, win.Coins)));
    }

    /// <summary>How many of the symbol the grid shows.</summary>
    public static int Count(IReadOnlyList<short> cells, short symbol)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var count = 0;
        foreach (var cell in cells)
        {
            if (cell == symbol)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// The cells of the grid in the order the client's instant-cash list carries them: by ROW first, then by reel — the recorded
    /// frame 6 tells cells 0, 8 and 5 in that order, which is row 0 of reels 1 and 3, then row 1 of reel 2.
    /// </summary>
    public static int CompareRowMajor(int left, int right)
    {
        var byRow = RowOf(left).CompareTo(RowOf(right));
        return byRow != 0 ? byRow : ReelOf(left).CompareTo(ReelOf(right));
    }

    /// <summary>The symbol's name in the client's grid, without the multiplier a cell may carry after it.</summary>
    public static string NameOf(short symbol) => symbol switch
    {
        Lion => "2",
        Lantern => "3",
        Drum => "4",
        Teapot => "5",
        Ace => "6",
        King => "7",
        Queen => "8",
        Jack => "9",
        Scatter => "A",
        Column => "K",
        Mixed => "K1",
        Taro => "K2",
        Matcha => "K3",
        Snow => "K4",
        _ => throw new ArgumentOutOfRangeException(nameof(symbol), symbol, "Not a symbol of Thỏ Ngố."),
    };

    /// <summary>The symbol a name of the client's grid stands for, the multiplier after it cut off; null for a name no symbol of this version carries.</summary>
    public static short? Of(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var dash = name.IndexOf('-', StringComparison.Ordinal);
        return (dash < 0 ? name : name[..dash]) switch
        {
            "2" => Lion,
            "3" => Lantern,
            "4" => Drum,
            "5" => Teapot,
            "6" => Ace,
            "7" => King,
            "8" => Queen,
            "9" => Jack,
            "A" => Scatter,
            "K" => Column,
            "K1" => Mixed,
            "K2" => Taro,
            "K3" => Matcha,
            "K4" => Snow,
            _ => null,
        };
    }
}
