using Games.Slots.Cc30;

namespace Games.Slots.LinhChau;

/// <summary>
/// Linh Châu Ất Tỵ's symbols, its twenty pay lines and what they pay (the bundle's rule pages,
/// _autoatlas/trang_1504e4175/9848_Info_5.png for the table and 9848_Info_6.png for the lines). A code here is the client's own
/// index in <c>SYMBOL_NAME_LIST</c> plus one (T565/Config9848.js:96-109), so the codes descend with the pays, which the
/// recorded session confirms at four points (_frompack/TutorialDataVND_9848.json, called TDATA below): "2" × 3 paid 20, "6" × 3
/// paid 5, "7" × 4 paid 10 and "9" × 4 and × 5 paid 5 and 8. Which picture is which code is read off the symbol prefab
/// (_frompack/SlotSymbol9848.prefab, the <c>symbols</c> array, whose uuids resolve to 9848_2.png … 9848_JP.png).
/// </summary>
public static class LinhChauSymbols
{
    /// <summary>Thỏi vàng ("2"), the gold ingots: the top symbol.</summary>
    public const short Ingot = 1;

    /// <summary>Như ý ("3"), the jade sceptre.</summary>
    public const short Sceptre = 2;

    /// <summary>Rắn ngọc ("4"), the jade snake charm.</summary>
    public const short Charm = 3;

    /// <summary>Pháo xuân ("5"), the blue firecrackers.</summary>
    public const short Firecracker = 4;

    /// <summary>Bao lì xì ("6"), the red envelopes.</summary>
    public const short Envelope = 5;

    /// <summary>Nút thắt hồng ("7"), the red flower knot: it pays exactly what the envelopes pay.</summary>
    public const short Knot = 6;

    /// <summary>Dưa hấu ("8"), the watermelon.</summary>
    public const short Melon = 7;

    /// <summary>Quả quýt ("9"), the tangerine: it pays exactly what the watermelon pays.</summary>
    public const short Tangerine = 8;

    /// <summary>
    /// The Wild ("K"), the snake of the year: it stands for every paying symbol but the Jackpot tree
    /// (9848_Info_5.png "thay thế tất cả biểu tượng khác, trừ JACKPOT"), and five of it on one line pay 150 coins of their own.
    /// </summary>
    public const short Wild = 9;

    /// <summary>
    /// Cây Phát Tài ("JP"), the money tree: it falls on reels 2, 3 and 4 of a FREE spin alone, pays nothing on a line, and three
    /// of it anywhere pop the jackpot (9848_Info_4.png; T565/Config9848.js:103-109 puts "JP" in the free bags of those three
    /// reels only).
    /// </summary>
    public const short Jackpot = 10;

    /// <summary>Five reels of three, read on twenty fixed lines (Config9848.js:124, :171, :176 PAY_LINE_ALLWAYS false).</summary>
    public const int Rows = 3;

    public const int Reels = 5;

    public const int Cells = Reels * Rows;

    public const int Lines = 20;

    /// <summary>What one spin stakes, in coins: one on each line (Config9848.js:125 TOTAL_BET_CREDIT 20, and 9848_Info_7.png "Tổng cược = [Giá trị cược 1 dòng] × [Tổng số dòng]").</summary>
    public const int SpinCoins = 20;

    /// <summary>The paying symbols, from the one worth most. The Wild and the Jackpot tree are not among them.</summary>
    public static readonly IReadOnlyList<short> Paying = [Ingot, Sceptre, Charm, Firecracker, Envelope, Knot, Melon, Tangerine];

    /// <summary>
    /// What a run of 3, 4 and 5 cells pays, in coins, symbol by symbol (9848_Info_5.png, the eight boxes in the order of their
    /// codes: 80/40/20 · 60/30/15 · 40/20/10 · 30/15/8 · 20/10/5 · 20/10/5 · 8/5/2 · 8/5/2, and the Wild's lone "5 ×150").
    /// Nothing pays on a run of one or two.
    /// </summary>
    public static readonly IReadOnlyDictionary<short, int[]> Multiples = new Dictionary<short, int[]>
    {
        // index = the run's length, from the first reel.
        [Ingot] = [0, 0, 0, 20, 40, 80],
        [Sceptre] = [0, 0, 0, 15, 30, 60],
        [Charm] = [0, 0, 0, 10, 20, 40],
        [Firecracker] = [0, 0, 0, 8, 15, 30],
        [Envelope] = [0, 0, 0, 5, 10, 20],
        [Knot] = [0, 0, 0, 5, 10, 20],
        [Melon] = [0, 0, 0, 2, 5, 8],
        [Tangerine] = [0, 0, 0, 2, 5, 8],
        // The Wild pays on a full line alone; three or four of it pay only as whatever they stand in for.
        [Wild] = [0, 0, 0, 0, 0, 150],
        // The tree never pays a line: it is read off the whole grid instead (LinhChauSpin.PopsJackpot).
        [Jackpot] = [0, 0, 0, 0, 0, 0],
    };

    /// <summary>
    /// The twenty lines, line 1 first, each the row it takes on reel 1 to reel 5, row 0 at the top: the client's own
    /// <c>PAY_LINE_MATRIX</c> (T565/Config9848.js:179-200), drawn in 9848_Info_6.png.
    /// </summary>
    public static readonly IReadOnlyList<IReadOnlyList<int>> LineRows =
    [
        [0, 0, 0, 0, 0],
        [1, 1, 1, 1, 1],
        [2, 2, 2, 2, 2],
        [0, 1, 2, 1, 0],
        [2, 1, 0, 1, 2],
        [0, 0, 1, 2, 2],
        [2, 2, 1, 0, 0],
        [0, 0, 1, 0, 0],
        [1, 1, 0, 1, 1],
        [1, 1, 2, 1, 1],
        [2, 2, 1, 2, 2],
        [0, 1, 1, 1, 0],
        [1, 0, 0, 0, 1],
        [1, 2, 2, 2, 1],
        [2, 1, 1, 1, 2],
        [0, 1, 0, 1, 0],
        [1, 0, 1, 0, 1],
        [1, 2, 1, 2, 1],
        [2, 1, 2, 1, 2],
        [0, 2, 0, 2, 0],
    ];

    /// <summary>
    /// The pay table as the one line reader takes it: the Wild stands for the eight paying symbols and no further, and no symbol
    /// pops a line — the tree pops off the whole grid, never off a line.
    /// </summary>
    public static readonly LinePays Pays = new(Wild, jackpot: null, Multiples, Paying);

    /// <summary>The twenty lines of the grid, read through <see cref="Pays"/>: one coin a line.</summary>
    public static readonly LineTable Table = new(Pays, Reels, Rows, LineRows);

    /// <summary>The symbol's name in the client's grid (<c>mx</c>); the grid carries nothing else.</summary>
    public static string NameOf(short symbol) => symbol switch
    {
        Ingot => "2",
        Sceptre => "3",
        Charm => "4",
        Firecracker => "5",
        Envelope => "6",
        Knot => "7",
        Melon => "8",
        Tangerine => "9",
        Wild => "K",
        Jackpot => "JP",
        _ => throw new ArgumentOutOfRangeException(nameof(symbol), symbol, "Not a symbol of Linh Châu Ất Tỵ."),
    };

    /// <summary>The symbol a name of the client's grid stands for; used by the tests that replay the recorded frames.</summary>
    public static short Of(string name) => name switch
    {
        "2" => Ingot,
        "3" => Sceptre,
        "4" => Charm,
        "5" => Firecracker,
        "6" => Envelope,
        "7" => Knot,
        "8" => Melon,
        "9" => Tangerine,
        "K" => Wild,
        "JP" => Jackpot,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Not a symbol of Linh Châu Ất Tỵ."),
    };

    /// <summary>Whether the symbol pays by itself on a line: the eight, not the Wild and not the tree.</summary>
    public static bool Pay(short symbol) => symbol is >= Ingot and <= Tangerine;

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
}
