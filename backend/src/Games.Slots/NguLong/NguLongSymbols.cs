using Games.Slots.Cc30;

namespace Games.Slots.NguLong;

/// <summary>
/// Ngũ Long's symbols and what they pay (Sprites/Info_page1.png, Sprites/_2/Info_page2.png of bundle ktek_slot_9987). The client
/// names each one by a short text in the grid it is sent (<c>normalGameMatrix</c>, <c>freeGameMatrix</c>) and maps it to a sprite
/// itself (Config9987.js SYMBOL_NAME_LIST): the eleven paying symbols are "2".."10", "J" and "Q", from the one worth most, the
/// Scatter is "A" and the wild "K". The recorded frames of the old Ktek server spell every one of them
/// (ktek_slot_9987/_frompack/TutorialData9987.json).
/// </summary>
public static class NguLongSymbols
{
    /// <summary>Phượng Hoàng, the top symbol ("2").</summary>
    public const short Phoenix = 1;

    /// <summary>Kỳ Lân ("3").</summary>
    public const short Qilin = 2;

    /// <summary>Cá chép ("4").</summary>
    public const short Fish = 3;

    /// <summary>Rùa ("5").</summary>
    public const short Turtle = 4;

    /// <summary>Bao lì xì ("6").</summary>
    public const short Envelope = 5;

    public const short CardA = 6;

    public const short CardK = 7;

    public const short CardQ = 8;

    public const short CardJ = 9;

    public const short Card10 = 10;

    public const short Card9 = 11;

    /// <summary>
    /// The Scatter, the gold coin ("A"): three or more of it running from reel 1 open the free game, and pay a share of the whole
    /// bet (Info_page4.png).
    /// </summary>
    public const short Scatter = 12;

    /// <summary>
    /// The wild ("K"), which stands for every symbol but the Scatter and carries the spin's multiplier. It lands on reels 2, 3 and 4
    /// only, in the paid game and the free game alike (Info_page3.png).
    /// </summary>
    public const short Wild = 13;

    /// <summary>Five reels. A paid spin shows three rows on each: 243 ways (Info_page1.png, "243 cách").</summary>
    public const int Reels = 5;

    public const int Rows = 3;

    public const int Cells = Reels * Rows;

    /// <summary>
    /// The rows a free spin shows, reel by reel (Config9987.js TABLE_FORMAT_FREE, and the recorded <c>freeGameTableFormat</c>):
    /// the three middle reels grow by one, which is 768 ways.
    /// </summary>
    public static readonly IReadOnlyList<int> FreeReelRows = [3, 4, 4, 4, 3];

    /// <summary>
    /// The rows a free spin's grid is read and kept with: the tallest reel's, the family's rule for a grid of unequal reels
    /// (<c>Cc30SlotGrid</c>). The grid stays a rectangle; reel 1 and reel 5 leave their last cell empty.
    /// </summary>
    public const int FreeRows = 4;

    public const int FreeCells = Reels * FreeRows;

    /// <summary>The reels a wild lands on, counted from 0 (Info_page3.png: reels 2, 3 and 4).</summary>
    public static readonly IReadOnlyList<int> WildReels = [1, 2, 3];

    /// <summary>The paying symbols, from the one worth most.</summary>
    public static readonly IReadOnlyList<short> Paying =
        [Phoenix, Qilin, Fish, Turtle, Envelope, CardA, CardK, CardQ, CardJ, Card10, Card9];

    /// <summary>
    /// What a run of three, four and five reels pays in coins, symbol by symbol, once per way (Info_page2.png). The recorded
    /// frames pay by this table to the coin: "2" 50 for three, "3" and "2" 100 for four, "10" 15 for four, "5" 20 for three,
    /// "6" 15 for three, "Q" 10 for four.
    /// </summary>
    public static readonly WaysTable Table = new(
    [
        (Phoenix, 50, 100, 1_000),
        (Qilin, 35, 100, 800),
        (Fish, 30, 100, 800),
        (Turtle, 20, 50, 300),
        (Envelope, 15, 35, 300),
        (CardA, 10, 30, 200),
        (CardK, 10, 20, 200),
        (CardQ, 10, 15, 100),
        (CardJ, 10, 15, 100),
        (Card10, 5, 15, 100),
        (Card9, 5, 10, 100),
    ]);

    /// <summary>
    /// What a run of Scatters from reel 1 pays, in whole bets (Info_page4.png: "x2", "x5", "x20" của TỔNG CƯỢC). A run of two pays
    /// nothing, and so does one that does not start on reel 1.
    /// </summary>
    public static int ScatterBets(int scatters) => scatters switch
    {
        3 => 2,
        4 => 5,
        5 => 20,
        _ => 0,
    };

    /// <summary>The symbol's name in the client's grid; the grid carries nothing else.</summary>
    public static string NameOf(short symbol) => symbol switch
    {
        Phoenix => "2",
        Qilin => "3",
        Fish => "4",
        Turtle => "5",
        Envelope => "6",
        CardA => "7",
        CardK => "8",
        CardQ => "9",
        CardJ => "10",
        Card10 => "J",
        Card9 => "Q",
        Scatter => "A",
        Wild => "K",
        _ => throw new ArgumentOutOfRangeException(nameof(symbol), symbol, "Not a symbol of Ngũ Long."),
    };

    /// <summary>Whether the symbol pays by itself: not a Scatter and not the wild.</summary>
    public static bool Pays(short symbol) => symbol is >= Phoenix and <= Card9;

    /// <summary>
    /// How many reels from reel 1 show the Scatter, each in turn: what opens the free game and what the Scatter pays for
    /// (Info_page4.png, "từ trái qua phải liên tiếp"). A reel shows it at most once.
    /// </summary>
    /// <param name="cells">The grid by reel, <paramref name="rows"/> cells a reel.</param>
    public static int ScatterRun(IReadOnlyList<short> cells, int rows)
    {
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentOutOfRangeException.ThrowIfLessThan(rows, 1);
        var run = 0;
        for (var reel = 0; reel < Reels; reel++)
        {
            var shows = false;
            for (var row = 0; row < rows; row++)
            {
                shows |= cells[(reel * rows) + row] == Scatter;
            }

            if (!shows)
            {
                break;
            }

            run++;
        }

        return run;
    }
}
