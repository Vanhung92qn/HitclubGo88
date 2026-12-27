using Games.Slots.Cc30;

namespace Games.Slots.PitchRhythm;

/// <summary>
/// Nhịp Điệu Sân Cỏ's symbols, its twenty pay lines and what they pay (Sprites/_2/9710_Info_6.png, _Info_7.png of bundle
/// ktek_slotv3_9710). The client names each cell by a short text in the grid it is sent (<c>mx</c>) and maps it to a sprite
/// itself: the ten paying symbols are "2".."9", "J" and "Q" in this order of value, the Scatter "A", the sub wild "K", and the
/// three Mascot Wilds "K1", "K2" and "K3", each on its own reel
/// (scripts/T501/TableModuleConfig9710.ts:12 RANDOM_SYMBOLS_CODE, :21-27).
/// </summary>
/// <remarks>
/// 🔴 The three cheapest are drawn as the cards K, Q and J, but the client's codes for them are "9", "J" and "Q" in that order:
/// the picture's letter is not the code's letter. The names here follow the CODE, which is what the wire and the pay table
/// carry; which picture belongs to which code is the operator page's business, and is read there from the bundle's own sprites.
/// All three pay the same, so nothing of the money rests on it.
/// </remarks>
public static class PitchRhythmSymbols
{
    /// <summary>"2": the red shirt, the top symbol.</summary>
    public const short Shirt = 1;

    /// <summary>"3": the keeper's gloves.</summary>
    public const short Gloves = 2;

    /// <summary>"4": the boots.</summary>
    public const short Boots = 3;

    /// <summary>"5": the red card.</summary>
    public const short Card = 4;

    /// <summary>"6": the water bottle.</summary>
    public const short Bottle = 5;

    /// <summary>"7": the whistle.</summary>
    public const short Whistle = 6;

    /// <summary>"8": the corner flag.</summary>
    public const short Flag = 7;

    /// <summary>"9": drawn as a K.</summary>
    public const short Nine = 8;

    /// <summary>"J": drawn as a Q.</summary>
    public const short Jack = 9;

    /// <summary>"Q": drawn as a J, the cheapest symbol.</summary>
    public const short Queen = 10;

    /// <summary>The Scatter ("A"), the flaming ball: it lands on reels 2 and 4 only (TableModuleConfig9710.ts:12).</summary>
    public const short Scatter = 11;

    /// <summary>The sub wild ("K"), the one Clutch scatters over the grid; it stands for every paying symbol and runs on its own.</summary>
    public const short SubWild = 12;

    /// <summary>Maple the deer ("K1"), the Mascot Wild of reel 1: the win multiplier (Info_1.png).</summary>
    public const short Maple = 13;

    /// <summary>Zayu the jaguar ("K2"), the Mascot Wild of reel 3: the hot bonus paid in total bets (Info_1.png).</summary>
    public const short Zayu = 14;

    /// <summary>Clutch the eagle ("K3"), the Mascot Wild of reel 5: the sub wilds it makes (Info_1.png).</summary>
    public const short Clutch = 15;

    /// <summary>Five reels of four, twenty lines (GameConfig9710.ts:14-15 TABLE_FORMAT, LINE_NUMBER).</summary>
    public const int Rows = 4;

    public const int Reels = 5;

    public const int Cells = Reels * Rows;

    /// <summary>One coin a line, so a spin costs twenty (GameConfig9710.ts:15).</summary>
    public const int CoinsASpin = 20;

    /// <summary>The paying symbols, from the one worth most.</summary>
    public static readonly IReadOnlyList<short> Paying = [Shirt, Gloves, Boots, Card, Bottle, Whistle, Flag, Nine, Jack, Queen];

    /// <summary>The three Mascot Wilds, each with the reel it fills (GameConfig9710.ts:22-26 EXPAND_WILD_COLS).</summary>
    public static readonly IReadOnlyList<(short Mascot, int Reel)> Mascots = [(Maple, 0), (Zayu, 2), (Clutch, 4)];

    /// <summary>The reels a Scatter may land on, one at most on each: two Scatters is all a spin can show.</summary>
    public static readonly IReadOnlyList<int> ScatterReels = [1, 3];

    /// <summary>
    /// The twenty lines, line 1 first, each the row it takes on reel 1 … reel 5
    /// (scripts/T499/PaylineConfig9710.ts PAY_LINE_MATRIX, copied again in T500/BetHistoryConfig9710.ts).
    /// </summary>
    public static readonly IReadOnlyList<IReadOnlyList<int>> LineRows =
    [
        [0, 0, 0, 0, 0], [1, 1, 1, 1, 1], [2, 2, 2, 2, 2], [3, 3, 3, 3, 3],
        [0, 1, 2, 1, 0], [1, 2, 3, 2, 1], [2, 1, 0, 1, 2], [3, 2, 1, 2, 3],
        [0, 0, 1, 2, 2], [1, 1, 2, 3, 3], [2, 2, 1, 0, 0], [3, 3, 2, 1, 1],
        [1, 0, 0, 0, 1], [2, 3, 3, 3, 2], [2, 1, 1, 1, 2], [1, 2, 2, 2, 1],
        [1, 2, 1, 0, 1], [2, 3, 2, 1, 2], [2, 1, 2, 3, 2], [1, 0, 1, 2, 1],
    ];

    /// <summary>
    /// What a run of three, four and five pays in coins (Info_6.png). Every wild reads as one code
    /// (<see cref="Fold"/>): a line of five wilds pays 100, which is the Mascot Wild's own row of the table.
    /// </summary>
    public static readonly LinePays Pays = new(
        SubWild,
        jackpot: null,
        new Dictionary<short, int[]>
        {
            [Shirt] = [0, 0, 0, 20, 40, 80],
            [Gloves] = [0, 0, 0, 15, 30, 50],
            [Boots] = [0, 0, 0, 8, 15, 30],
            [Card] = [0, 0, 0, 5, 8, 15],
            [Bottle] = [0, 0, 0, 3, 6, 12],
            [Whistle] = [0, 0, 0, 2, 5, 8],
            [Flag] = [0, 0, 0, 2, 5, 8],
            [Nine] = [0, 0, 0, 1, 2, 5],
            [Jack] = [0, 0, 0, 1, 2, 5],
            [Queen] = [0, 0, 0, 1, 2, 5],
            [SubWild] = [0, 0, 0, 0, 0, 100],
        },
        Paying);

    /// <summary>The twenty lines and their pays, read from reel 1 rightwards (docs/THIET-KE-SLOT-LON.md §3).</summary>
    public static readonly LineTable Lines = new(Pays, Reels, Rows, LineRows);

    /// <summary>Whether the symbol is a wild of any kind: a Mascot Wild, or one of Clutch's sub wilds.</summary>
    public static bool IsWild(short symbol) => symbol is SubWild or Maple or Zayu or Clutch;

    /// <summary>Whether the symbol pays by itself: not the Scatter and not a wild.</summary>
    public static bool PaysAlone(short symbol) => symbol is >= Shirt and <= Queen;

    /// <summary>The reel a Mascot Wild fills; −1 for a symbol that is not one.</summary>
    public static int ReelOf(short mascot) => mascot switch { Maple => 0, Zayu => 2, Clutch => 4, _ => -1 };

    /// <summary>
    /// The grid with every wild read as the one code <see cref="Pays"/> knows: the three Mascot Wilds and the sub wild all stand
    /// for the same symbols and run on the same row of the table, so the line reader sees one wild
    /// (Info_6.png, "Mascot Wilds thay thế các biểu tượng trả thưởng trên ma trận").
    /// </summary>
    public static short[] Fold(IReadOnlyList<short> matrix)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        var folded = new short[matrix.Count];
        for (var at = 0; at < matrix.Count; at++)
        {
            folded[at] = IsWild(matrix[at]) ? SubWild : matrix[at];
        }

        return folded;
    }

    /// <summary>
    /// What these cells win, line by line: the line reader on the folded grid, with a line of wilds told under the code its
    /// first cell really shows — the recorded frames spell such a line "2;5;3500000.0000;K1;7.0" (_frompack/9710-Tutorials-VND.json).
    /// </summary>
    public static IReadOnlyList<PayLineWin> ReadLines(IReadOnlyList<short> matrix)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        if (matrix.Count != Cells)
        {
            throw new ArgumentException("Five reels of four.", nameof(matrix));
        }

        var wins = Lines.Read(Fold(matrix));
        var told = new PayLineWin[wins.Count];
        for (var at = 0; at < wins.Count; at++)
        {
            var win = wins[at];
            told[at] = win.Symbol == SubWild ? win with { Symbol = matrix[Lines.Of(win.Line)[0]] } : win;
        }

        return told;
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

    /// <summary>The symbol's name in the client's grid; the grid carries nothing else.</summary>
    public static string NameOf(short symbol) => symbol switch
    {
        Shirt => "2",
        Gloves => "3",
        Boots => "4",
        Card => "5",
        Bottle => "6",
        Whistle => "7",
        Flag => "8",
        Nine => "9",
        Jack => "J",
        Queen => "Q",
        Scatter => "A",
        SubWild => "K",
        Maple => "K1",
        Zayu => "K2",
        Clutch => "K3",
        _ => throw new ArgumentOutOfRangeException(nameof(symbol), symbol, "Not a symbol of Nhịp Điệu Sân Cỏ."),
    };

    /// <summary>The symbol a name of the client's grid stands for; null for a name no symbol of this version carries.</summary>
    public static short? Of(string name) => name switch
    {
        "2" => Shirt,
        "3" => Gloves,
        "4" => Boots,
        "5" => Card,
        "6" => Bottle,
        "7" => Whistle,
        "8" => Flag,
        "9" => Nine,
        "J" => Jack,
        "Q" => Queen,
        "A" => Scatter,
        "K" => SubWild,
        "K1" => Maple,
        "K2" => Zayu,
        "K3" => Clutch,
        _ => null,
    };
}
