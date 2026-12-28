using Games.Slots.Cc30;

namespace Games.Slots.CungHyPhatTai;

/// <summary>
/// Cung Hỷ Phát Tài's symbols, its fifty pay lines and what they pay (Sprites/_3/Info_2.png and Sprites/Info_5.png of bundle
/// ktek_slot_9968). A code here is this version's own; the name the wire carries is the client's, which is the frame name of the
/// sprite the client draws (_frompack/SlotSymbol9968.prefab names the eleven frames of _atlas/Symbols_Winline.plist "2".."9",
/// "L", "Q", "K"). The order of the codes is the prefab's and not the order of the pays.
/// <para>
/// Every pay here was read off Sprites/_3/Info_2.png and then checked against the twenty-nine recorded <c>pLines</c> of
/// _frompack/TutorialData9968.json, which were staked at bet level 4 (coin 2,000) and bet level 5 (coin 10,000): "5" × 3 =
/// 20,000 at level 4 = 10 coins; "Q" × 5 = 250,000 at level 5 = 25 coins; "4" × 4 = 350,000 = 35 coins; "5" × 5 = 1,000,000 =
/// 100 coins; "6" × 3 = 50,000 = 5 coins.
/// </para>
/// </summary>
public static class CungHyPhatTaiSymbols
{
    /// <summary>Trâu vàng ("2"), the golden buffalo: the top paying symbol.</summary>
    public const short Buffalo = 1;

    /// <summary>Cá vàng ("3"), the golden carp.</summary>
    public const short Carp = 2;

    /// <summary>Cóc ngọc ("4"), the jade toad.</summary>
    public const short Toad = 3;

    /// <summary>Ngọc Như Ý ("5"), the ruyi sceptre.</summary>
    public const short Sceptre = 4;

    /// <summary>Bao lì xì ("6"), the red envelope.</summary>
    public const short Envelope = 5;

    /// <summary>Câu đối ("7"), the new year couplet.</summary>
    public const short Couplet = 6;

    /// <summary>The letter A ("8").</summary>
    public const short Ace = 7;

    /// <summary>The letter K ("9").</summary>
    public const short King = 8;

    /// <summary>
    /// Chiêng ("L"), the gong. It stands in on a pay line exactly as the Wild does, and on top of that it collects the cell of
    /// the bonus bar above its own reel (<see cref="CungHyPhatTaiBar"/>) — which is what pays the credits, opens the free round
    /// and reaches the jackpot. It never lands alone: it rides a whole reel of Wilds (<see cref="CungHyPhatTaiReels"/>).
    /// </summary>
    public const short Gong = 9;

    /// <summary>The letter Q ("Q").</summary>
    public const short Queen = 10;

    /// <summary>
    /// The Wild ("K"), the gold coin. It stands for every paying symbol, and five of it on one line pay 1,000 coins of their
    /// own (Sprites/_3/Info_2.png). It lands as a whole reel of three, never as one cell.
    /// </summary>
    public const short Wild = 11;

    /// <summary>Five reels of three, read on fifty fixed lines (Config9968.js:35-36 TABLE_FORMAT, PAY_LINE_LENGTH 50).</summary>
    public const int Rows = 3;

    public const int Reels = 5;

    public const int Cells = Reels * Rows;

    public const int Lines = 50;

    /// <summary>The paying symbols, from the one worth most. Neither the Wild nor the Gong is among them.</summary>
    public static readonly IReadOnlyList<short> Paying = [Buffalo, Carp, Toad, Sceptre, Envelope, Couplet, Ace, King, Queen];

    /// <summary>
    /// What a run of 3, 4 and 5 cells pays, in coins, symbol by symbol (Sprites/_3/Info_2.png). A run of two never pays. The
    /// Wild pays only a full line of five; the Gong is not here at all, because a line reads it as a Wild.
    /// </summary>
    public static readonly IReadOnlyDictionary<short, int[]> Multiples = new Dictionary<short, int[]>
    {
        // index = the run's length, from the first reel.
        [Buffalo] = [0, 0, 0, 15, 75, 500],
        [Carp] = [0, 0, 0, 15, 75, 250],
        [Toad] = [0, 0, 0, 10, 35, 150],
        [Sceptre] = [0, 0, 0, 10, 35, 100],
        [Envelope] = [0, 0, 0, 5, 15, 35],
        [Couplet] = [0, 0, 0, 5, 15, 35],
        [Ace] = [0, 0, 0, 5, 10, 25],
        [King] = [0, 0, 0, 5, 10, 25],
        [Queen] = [0, 0, 0, 5, 10, 25],
        [Wild] = [0, 0, 0, 0, 0, 1_000],
    };

    /// <summary>
    /// The fifty lines, line 1 first, each the row it takes on reel 1 to reel 5, row 0 at the top: the client's own
    /// <c>PAY_LINE_MATRIX</c> (T531/Config9968.js:37-88), drawn in Sprites/Info_5.png. Checked against the recorded frames: line
    /// 5 is [2, 1, 0, 1, 2], and the recorded free spin whose reels read K K L | 2 Q 5 | Q 6 8 | 4 Q 7 | K K K told "5;5;…;Q",
    /// a run of five Queens, which only that row of that line gives.
    /// </summary>
    public static readonly IReadOnlyList<IReadOnlyList<int>> LineRows =
    [
        [1, 1, 1, 1, 1], [0, 0, 0, 0, 0], [2, 2, 2, 2, 2], [0, 1, 2, 1, 0], [2, 1, 0, 1, 2],
        [0, 0, 1, 0, 0], [2, 2, 1, 2, 2], [1, 2, 2, 2, 1], [1, 0, 0, 0, 1], [0, 1, 1, 1, 0],
        [2, 1, 1, 1, 2], [0, 1, 0, 1, 0], [2, 1, 2, 1, 2], [1, 0, 1, 0, 1], [1, 2, 1, 2, 1],
        [1, 1, 0, 1, 1], [1, 1, 2, 1, 1], [0, 2, 0, 2, 0], [2, 0, 2, 0, 2], [1, 0, 2, 0, 1],
        [1, 2, 0, 2, 1], [0, 0, 2, 0, 0], [2, 2, 0, 2, 2], [0, 2, 2, 2, 0], [2, 0, 0, 0, 2],
        [0, 2, 1, 2, 0], [2, 0, 1, 0, 2], [0, 0, 1, 2, 2], [2, 2, 1, 0, 0], [1, 0, 1, 2, 1],
        [1, 2, 1, 0, 1], [0, 2, 1, 0, 2], [2, 0, 1, 2, 0], [1, 0, 2, 1, 0], [1, 2, 0, 1, 2],
        [0, 1, 2, 0, 1], [2, 1, 0, 2, 1], [0, 0, 0, 1, 2], [2, 2, 2, 1, 0], [1, 1, 1, 0, 2],
        [1, 1, 1, 2, 0], [0, 2, 0, 1, 0], [2, 0, 2, 1, 2], [0, 1, 0, 2, 0], [2, 1, 2, 0, 2],
        [0, 0, 2, 1, 2], [2, 2, 0, 1, 0], [0, 1, 1, 1, 2], [2, 1, 1, 1, 0], [1, 0, 0, 1, 2],
    ];

    /// <summary>
    /// The pay table as the one line reader takes it: the Wild stands for every paying symbol, and no symbol pops — this version
    /// reaches its jackpots through the bonus bar, never through a line.
    /// </summary>
    public static readonly LinePays Pays = new(Wild, jackpot: null, Multiples, Paying);

    /// <summary>The fifty lines of the grid, read through <see cref="Pays"/>: one coin a line.</summary>
    public static readonly LineTable Table = new(Pays, Reels, Rows, LineRows);

    /// <summary>The symbol's name in the client's grid; the grid carries nothing else.</summary>
    public static string NameOf(short symbol) => symbol switch
    {
        Buffalo => "2",
        Carp => "3",
        Toad => "4",
        Sceptre => "5",
        Envelope => "6",
        Couplet => "7",
        Ace => "8",
        King => "9",
        Gong => "L",
        Queen => "Q",
        Wild => "K",
        _ => throw new ArgumentOutOfRangeException(nameof(symbol), symbol, "Not a symbol of Cung Hỷ Phát Tài."),
    };

    /// <summary>The symbol a name of the client's grid stands for; used by the tests that replay the recorded frames.</summary>
    public static short Of(string name) => name switch
    {
        "2" => Buffalo,
        "3" => Carp,
        "4" => Toad,
        "5" => Sceptre,
        "6" => Envelope,
        "7" => Couplet,
        "8" => Ace,
        "9" => King,
        "L" => Gong,
        "Q" => Queen,
        "K" => Wild,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Not a symbol of Cung Hỷ Phát Tài."),
    };

    /// <summary>Whether the symbol pays by itself: not the Wild and not the Gong.</summary>
    public static bool Pay(short symbol) => symbol is >= Buffalo and <= King or Queen;

    /// <summary>
    /// The cells with the Gong folded into the Wild: what a line is read on. The Gong stands in exactly as the Wild does, and the
    /// one line reader knows one Wild (<see cref="LinePays"/>), so a version with a second Wild cell folds before it reads and
    /// tells its own codes back in its frames.
    /// </summary>
    public static short[] Folded(IReadOnlyList<short> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var folded = new short[cells.Count];
        for (var at = 0; at < cells.Count; at++)
        {
            folded[at] = cells[at] == Gong ? Wild : cells[at];
        }

        return folded;
    }
}
