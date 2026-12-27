using Games.Slots.Cc30;

namespace Games.Slots.SonTinhThuyTinh;

/// <summary>
/// Sơn Tinh Thuỷ Tinh's symbols, its twenty pay lines and what they pay (Sprites/info2.png, info6.png of bundle
/// ktek_slot_9999). A code here is the client's own index in <c>SYMBOL_NAME_LIST</c> plus one (T537/Config9999b.js:70-76),
/// so the order of the codes is the client's and not the order of the pays: code 7 is the bánh chưng, which pays less than
/// code 8, the tray of rice. The grid the wire carries names each cell by a short text, which the client maps to a sprite
/// (T537/DataStore9999b.js:32-37 turns the one "K" into KST on reel 2, KTT on reel 4 and KMN elsewhere).
/// </summary>
public static class SonTinhThuyTinhSymbols
{
    /// <summary>Vua Hùng ("2"), the top symbol, and the only one a run of two pays for.</summary>
    public const short King = 1;

    /// <summary>Voi, the elephant ("3").</summary>
    public const short Elephant = 2;

    /// <summary>Ngựa, the horse ("4").</summary>
    public const short Horse = 3;

    /// <summary>Gà, the rooster ("5").</summary>
    public const short Rooster = 4;

    /// <summary>Hổ, the tiger ("6").</summary>
    public const short Tiger = 5;

    /// <summary>Gấu, the bear ("7").</summary>
    public const short Bear = 6;

    /// <summary>Bánh chưng ("8"), the green cake: the client's code 7, and the LOWER pay of the two offerings.</summary>
    public const short Chung = 7;

    /// <summary>Mâm xôi ("9"), the tray of rice: the client's code 8, and the HIGHER pay of the two offerings.</summary>
    public const short Rice = 8;

    /// <summary>Cá, the fish ("10").</summary>
    public const short Fish = 9;

    /// <summary>Cua, the crab ("J").</summary>
    public const short Crab = 10;

    /// <summary>
    /// The Wild ("K"). It stands for every paying symbol and pays nothing of its own, so a line of Wilds alone pays nothing
    /// (TDATA, where the free spin that popped the jackpot had lines 2, 8 and 16 all Wild and told none of them in
    /// <c>payLines</c>). Five of it on one pay line pops the jackpot (<see cref="SonTinhThuyTinhSpin.PopsJackpot"/>).
    /// </summary>
    public const short Wild = 11;

    /// <summary>The Scatter ("A"): three or more anywhere pay, and open the free game (Sprites/info4.png).</summary>
    public const short Scatter = 12;

    /// <summary>The Bonus ("R"): three or more anywhere open the mini game (Sprites/info5.png).</summary>
    public const short Bonus = 13;

    /// <summary>Five reels of three, read on twenty fixed lines (Config9999b.js:101-102 TABLE_FORMAT, PAY_LINE_LENGTH).</summary>
    public const int Rows = 3;

    public const int Reels = 5;

    public const int Cells = Reels * Rows;

    public const int Lines = 20;

    /// <summary>The paying symbols, from the one worth most. The Wild, the Scatter and the Bonus are not among them.</summary>
    public static readonly IReadOnlyList<short> Paying = [King, Elephant, Horse, Rooster, Tiger, Bear, Rice, Chung, Fish, Crab];

    /// <summary>
    /// What a run of 2, 3, 4 and 5 cells pays, in coins, symbol by symbol (Sprites/info2.png). Checked against the recorded
    /// frames: "3" × 3 = 40 (TDATA group 1), "6" × 3 = 20 and × 5 = 140, "5" × 4 = 80, "3" × 4 = 100, "9" × 4 = 35,
    /// "8" × 5 = 40, "7" × 3 = 15 (TDATA group 3).
    /// </summary>
    public static readonly IReadOnlyDictionary<short, int[]> Multiples = new Dictionary<short, int[]>
    {
        // index = the run's length, from the first reel; a run of one never pays.
        [King] = [0, 0, 2, 60, 200, 1_000],
        [Elephant] = [0, 0, 0, 40, 100, 300],
        [Horse] = [0, 0, 0, 40, 100, 300],
        [Rooster] = [0, 0, 0, 30, 80, 200],
        [Tiger] = [0, 0, 0, 20, 60, 140],
        [Bear] = [0, 0, 0, 15, 40, 120],
        [Chung] = [0, 0, 0, 10, 20, 40],
        [Rice] = [0, 0, 0, 12, 35, 80],
        [Fish] = [0, 0, 0, 5, 10, 20],
        [Crab] = [0, 0, 0, 5, 10, 20],
        // The Wild pays nothing of its own: a line of Wilds alone is worth nothing, and pops instead.
        [Wild] = [0, 0, 0, 0, 0, 0],
    };

    /// <summary>
    /// The twenty lines, line 1 first, each the row it takes on reel 1 to reel 5, row 0 at the top: the client's own
    /// <c>PAY_LINE_MATRIX</c> (T537/Config9999b.js:103-124), drawn in Sprites/info6.png. Every one of them takes the same row
    /// on reel 1 and on reel 5, which is what makes the jackpot's reading what it is (<see cref="SonTinhThuyTinhSpin"/>).
    /// </summary>
    public static readonly IReadOnlyList<IReadOnlyList<int>> LineRows =
    [
        [1, 1, 1, 1, 1],
        [0, 0, 0, 0, 0],
        [2, 2, 2, 2, 2],
        [0, 1, 2, 1, 0],
        [2, 1, 0, 1, 2],
        [1, 0, 1, 0, 1],
        [1, 2, 1, 2, 1],
        [0, 1, 0, 1, 0],
        [2, 1, 2, 1, 2],
        [1, 0, 0, 0, 1],
        [1, 2, 2, 2, 1],
        [2, 2, 1, 2, 2],
        [0, 0, 1, 0, 0],
        [2, 1, 1, 1, 2],
        [0, 1, 1, 1, 0],
        [0, 2, 0, 2, 0],
        [2, 0, 2, 0, 2],
        [1, 1, 0, 1, 1],
        [1, 1, 2, 1, 1],
        [2, 2, 0, 2, 2],
    ];

    /// <summary>
    /// The pay table as the one line reader takes it: the Wild stands for every paying symbol, and no symbol pops a line — the
    /// version reads its own pop, because five Wilds pop and the Wild has no full-line pay of its own.
    /// </summary>
    public static readonly LinePays Pays = new(Wild, jackpot: null, Multiples, Paying);

    /// <summary>The twenty lines of the grid, read through <see cref="Pays"/>: one coin a line.</summary>
    public static readonly LineTable Table = new(Pays, Reels, Rows, LineRows);

    /// <summary>What three, four and five Scatters pay, in coins (Sprites/info4.png: × 40, × 100, × 200).</summary>
    public static int ScatterPay(int scatters) => scatters switch
    {
        3 => 40,
        4 => 100,
        >= 5 => 200,
        _ => 0,
    };

    /// <summary>
    /// How many free spins three, four and five Scatters open (Sprites/info4.png: 05, 10, 20 lượt quay free — three Scatters
    /// give five, as the recorded round shows, where three of them set <c>freeSpinCount</c> to 5).
    /// </summary>
    public static int ScatterFreeSpins(int scatters) => scatters switch
    {
        3 => 5,
        4 => 10,
        >= 5 => 20,
        _ => 0,
    };

    /// <summary>The symbol's name in the client's grid; the grid carries nothing else.</summary>
    public static string NameOf(short symbol) => symbol switch
    {
        King => "2",
        Elephant => "3",
        Horse => "4",
        Rooster => "5",
        Tiger => "6",
        Bear => "7",
        Chung => "8",
        Rice => "9",
        Fish => "10",
        Crab => "J",
        Wild => "K",
        Scatter => "A",
        Bonus => "R",
        _ => throw new ArgumentOutOfRangeException(nameof(symbol), symbol, "Not a symbol of Sơn Tinh Thuỷ Tinh."),
    };

    /// <summary>The symbol a name of the client's grid stands for; used by the tests that replay the recorded frames.</summary>
    public static short Of(string name) => name switch
    {
        "2" => King,
        "3" => Elephant,
        "4" => Horse,
        "5" => Rooster,
        "6" => Tiger,
        "7" => Bear,
        "8" => Chung,
        "9" => Rice,
        "10" => Fish,
        "J" => Crab,
        "K" => Wild,
        "A" => Scatter,
        "R" => Bonus,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Not a symbol of Sơn Tinh Thuỷ Tinh."),
    };

    /// <summary>Whether the symbol pays by itself: not the Wild, the Scatter or the Bonus.</summary>
    public static bool Pay(short symbol) => symbol is >= King and <= Crab;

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
