using Games.Slots.Cc30;

namespace Games.Slots.TuLinh;

/// <summary>
/// Kho Báu Tứ Linh's symbols and what they pay (Sprites/page_1.png of bundle ktek_slot_9991; the five beasts also in
/// Config9991.js:157-176 PAY_TABLE, which the two agree on). The client names each cell by a short text and finds the sprite
/// itself; the names a reel may hold are Config9991.js:21-70 — nine on the paid reels of column 1 and 5, those plus the wild on
/// columns 2 to 4, and six on a free reel. The four beasts come in two spellings, plain and GOLD, and which one a reel holds is
/// what the extra bet buys (<see cref="TuLinhGold.Of"/>).
/// </summary>
public static class TuLinhSymbols
{
    /// <summary>The golden carp ("2"), the only beast that is gold at every extra level: 10, 15, 50.</summary>
    public const short Fish = 1;

    /// <summary>The turtle, plain ("6"): 5, 10, 20.</summary>
    public const short Turtle = 2;

    /// <summary>The turtle in gold ("66"): 10, 30, 100.</summary>
    public const short GoldTurtle = 3;

    /// <summary>The tiger, plain ("5").</summary>
    public const short Tiger = 4;

    /// <summary>The tiger in gold ("55"): 15, 35, 150.</summary>
    public const short GoldTiger = 5;

    /// <summary>The phoenix, plain ("4").</summary>
    public const short Phoenix = 6;

    /// <summary>The phoenix in gold ("44"): 15, 50, 200.</summary>
    public const short GoldPhoenix = 7;

    /// <summary>The dragon, plain ("3").</summary>
    public const short Dragon = 8;

    /// <summary>The dragon in gold ("33"): the top symbol, 35, 65, 250.</summary>
    public const short GoldDragon = 9;

    /// <summary>The letter A ("7"): 5, 9, 12, as page_1.png's second box gives all three letters.</summary>
    public const short CardA = 10;

    /// <summary>The letter K ("8").</summary>
    public const short CardK = 11;

    /// <summary>The letter Q ("9").</summary>
    public const short CardQ = 12;

    /// <summary>The orb of fire ("K"), the WILD: it stands for every paying symbol and never for the Scatter.</summary>
    public const short Wild = 13;

    /// <summary>
    /// The blue orb ("A"), the SCATTER: it pays no line of its own, it carries a value in coins, and six of them anywhere open
    /// the choice of free games (page_0.png INTRO_GAME_PLAY, and the recorded sessions 3 and 4, which opened on six).
    /// </summary>
    public const short Scatter = 14;

    /// <summary>
    /// The green gem ("A1"): in FREE GAME it is both the wild and a payer, worth the trigger's whole Scatter credit; in TOP UP it
    /// is the green gem whose value is the sum of the blue ones.
    /// </summary>
    public const short Gem = 15;

    /// <summary>The gold gem ("A2") of TOP UP: it takes the board's whole total as its value.</summary>
    public const short GoldGem = 16;

    /// <summary>"J" of TOP UP: one more free spin, and the cell stays empty.</summary>
    public const short Plus = 17;

    /// <summary>"10" of TOP UP: an empty cell.</summary>
    public const short Blank = 18;

    /// <summary>Five reels of three: 243 ways (page_0.png; Config9991.js:103 TABLE_FORMAT).</summary>
    public const int Rows = 3;

    public const int Reels = 5;

    public const int Cells = Reels * Rows;

    /// <summary>How many ways the grid reads.</summary>
    public const int Ways = 243;

    /// <summary>Six Scatters anywhere open the choice (page_0.png, "6 [A] trúng vòng quay miễn phí").</summary>
    public const int ScattersForFreeGame = 6;

    /// <summary>The five beasts in their plain spelling, told in the order the client's pay lines come in.</summary>
    public static readonly IReadOnlyList<short> Beasts = [Fish, Turtle, Tiger, Phoenix, Dragon];

    /// <summary>
    /// What a run of three, four and five reels pays in coins, every spelling of every symbol in the order the recorded pay lines
    /// come in (TutorialData9991.json session 4 frame 7: "55;…" before "33;…"). Plain and gold never share a board, so one table
    /// reads every extra level.
    /// </summary>
    public static readonly WaysTable Table = new(
    [
        (Fish, 10, 15, 50),
        (Turtle, 5, 10, 20),
        (GoldTurtle, 10, 30, 100),
        (Tiger, 5, 10, 20),
        (GoldTiger, 15, 35, 150),
        (Phoenix, 5, 10, 20),
        (GoldPhoenix, 15, 50, 200),
        (Dragon, 5, 10, 20),
        (GoldDragon, 35, 65, 250),
        (CardA, 5, 9, 12),
        (CardK, 5, 9, 12),
        (CardQ, 5, 9, 12),
    ]);

    /// <summary>The symbol's name in the client's grid (Config9991.js:21-70); the grid carries nothing else.</summary>
    public static string NameOf(short symbol) => symbol switch
    {
        Fish => "2",
        Turtle => "6",
        GoldTurtle => "66",
        Tiger => "5",
        GoldTiger => "55",
        Phoenix => "4",
        GoldPhoenix => "44",
        Dragon => "3",
        GoldDragon => "33",
        CardA => "7",
        CardK => "8",
        CardQ => "9",
        Wild => "K",
        Scatter => "A",
        Gem => "A1",
        GoldGem => "A2",
        Plus => "J",
        Blank => "10",
        _ => throw new ArgumentOutOfRangeException(nameof(symbol), symbol, "Not a symbol of Kho Báu Tứ Linh."),
    };

    /// <summary>The symbol a client's name stands for; null for a name no reel holds.</summary>
    public static short? Of(string name) => name switch
    {
        "2" => Fish,
        "6" => Turtle,
        "66" => GoldTurtle,
        "5" => Tiger,
        "55" => GoldTiger,
        "4" => Phoenix,
        "44" => GoldPhoenix,
        "3" => Dragon,
        "33" => GoldDragon,
        "7" => CardA,
        "8" => CardK,
        "9" => CardQ,
        "K" => Wild,
        "A" => Scatter,
        "A1" => Gem,
        "A2" => GoldGem,
        "J" => Plus,
        "10" => Blank,
        _ => null,
    };

    /// <summary>Whether the symbol pays a run of its own.</summary>
    public static bool Pays(short symbol) => symbol is >= Fish and <= CardQ;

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

/// <summary>
/// What the extra bet buys: how many of the four beasts a reel shows in GOLD (Config9991.js:52-57
/// EXTRA_BET_WITH_SYMBOL_VALUE, and T561/ExtraBetDetailDialog9991.js, whose symbolIndex ["2","6","5","4","3"] golds symbols 0…t−1
/// at extra level t). The carp is gold at every level; the turtle joins at 2, the tiger at 3, the phoenix at 4, the dragon at 5.
/// </summary>
public static class TuLinhGold
{
    /// <summary>The spelling of a beast at this extra level: the plain symbol, or its gold twin.</summary>
    public static short Of(short beast, int extraLevel) => beast switch
    {
        TuLinhSymbols.Fish => TuLinhSymbols.Fish,
        TuLinhSymbols.Turtle => extraLevel >= 2 ? TuLinhSymbols.GoldTurtle : TuLinhSymbols.Turtle,
        TuLinhSymbols.Tiger => extraLevel >= 3 ? TuLinhSymbols.GoldTiger : TuLinhSymbols.Tiger,
        TuLinhSymbols.Phoenix => extraLevel >= 4 ? TuLinhSymbols.GoldPhoenix : TuLinhSymbols.Phoenix,
        TuLinhSymbols.Dragon => extraLevel >= 5 ? TuLinhSymbols.GoldDragon : TuLinhSymbols.Dragon,
        _ => throw new ArgumentOutOfRangeException(nameof(beast), beast, "Not one of the five beasts."),
    };
}
