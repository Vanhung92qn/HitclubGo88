using Games.Slots.Cc30;

namespace Games.Slots.AnKheTraVang;

/// <summary>
/// Ăn Khế Trả Vàng's symbols and what they pay (Sprites/9998_Info_3.png, 9998_Info_4.png of bundle ktek_slot_9998). The client
/// names each one by a short text in the grid it is sent (<c>matrix</c>) and maps it to a sprite by itself; the names a reel may
/// hold are Config9998b.js:21-74 SYMBOL_NAME_LIST — ten paying names "2".."10", "J", the wild "K", the Scatter "A" and the Bonus
/// "R". The names are not in the order of their value: the table below pairs each with the row of 9998_Info_3.png its pays come
/// from, every pair checked against the recorded wins of _frompack/TutorialData9998b.json (frame 10, "10;5376000.00;4;8;168",
/// is the top symbol over four reels at 168).
/// </summary>
public static class AnKheTraVangSymbols
{
    /// <summary>The younger brother, in the red frame ("10"): the top symbol, 388 coins over five reels.</summary>
    public const short Farmer = 1;

    /// <summary>His wife, in purple ("J").</summary>
    public const short Lady = 2;

    /// <summary>The elder brother with a coin ("7").</summary>
    public const short Trader = 3;

    /// <summary>The woman in green ("9").</summary>
    public const short Maiden = 4;

    /// <summary>The star-fruit tree, the tale's own ("3").</summary>
    public const short Starfruit = 5;

    /// <summary>The pouch of gold ("6").</summary>
    public const short Pouch = 6;

    /// <summary>The garden of the island ("5").</summary>
    public const short Garden = 7;

    /// <summary>The hut ("2").</summary>
    public const short Hut = 8;

    /// <summary>The well ("8").</summary>
    public const short Well = 9;

    /// <summary>The bamboo ("4"): the lowest symbol, 8 coins over five reels.</summary>
    public const short Bamboo = 10;

    /// <summary>
    /// The phoenix, the wild ("K"): it stands for every paying symbol, and for nothing else — not the Scatter, not the Bonus
    /// (9998_Info_3.png, "WILD thay thế cho tất cả các biểu tượng ngoại trừ SCATTER và BONUS"). On a free spin one cell of it stands
    /// for as many of a symbol as the free game's multiplier (9998_Info_2.png).
    /// </summary>
    public const short Phoenix = 11;

    /// <summary>
    /// The Scatter ("A"): three of them, one on each of reels 2, 3 and 4, open the free game (9998_Info_2.png, "3 biểu tượng
    /// SCATTER ở cột 2-3-4"). In the free game each one gives one more free spin.
    /// </summary>
    public const short Scatter = 12;

    /// <summary>
    /// The Bonus ("R"): three of them, one on each of reels 2, 3 and 4, open the mini game (9998_Info_1.png, "3 biểu tượng BONUS
    /// ở cột 2, 3, 4").
    /// </summary>
    public const short Bonus = 13;

    /// <summary>Five reels of three: 243 ways (9998_Info_4.png, "5 cột, 3 hàng, 243 cách thắng"; Config9998b.js:119 TABLE_FORMAT).</summary>
    public const int Rows = 3;

    public const int Reels = 5;

    public const int Cells = Reels * Rows;

    /// <summary>How many ways the grid reads: three cells on each of five reels.</summary>
    public const int Ways = 243;

    /// <summary>The paying symbols, from the one worth most.</summary>
    public static readonly IReadOnlyList<short> Paying = [Farmer, Lady, Trader, Maiden, Starfruit, Pouch, Garden, Hut, Well, Bamboo];

    /// <summary>What a run of three, four and five reels pays in coins, symbol by symbol (9998_Info_3.png, the ten rows in order).</summary>
    public static readonly WaysTable Table = new(
    [
        (Farmer, 68, 168, 388),
        (Lady, 40, 80, 188),
        (Trader, 30, 40, 88),
        (Maiden, 16, 32, 60),
        (Starfruit, 12, 24, 50),
        (Pouch, 10, 20, 40),
        (Garden, 8, 16, 32),
        (Hut, 6, 12, 24),
        (Well, 4, 8, 16),
        (Bamboo, 2, 4, 8),
    ]);

    /// <summary>The symbol's name in the client's grid; the grid carries nothing else (Config9998b.js:21-74).</summary>
    public static string NameOf(short symbol) => symbol switch
    {
        Farmer => "10",
        Lady => "J",
        Trader => "7",
        Maiden => "9",
        Starfruit => "3",
        Pouch => "6",
        Garden => "5",
        Hut => "2",
        Well => "8",
        Bamboo => "4",
        Phoenix => "K",
        Scatter => "A",
        Bonus => "R",
        _ => throw new ArgumentOutOfRangeException(nameof(symbol), symbol, "Not a symbol of Ăn Khế Trả Vàng."),
    };

    /// <summary>The symbol a client's name stands for; null for a name no reel holds.</summary>
    public static short? Of(string name) => name switch
    {
        "10" => Farmer,
        "J" => Lady,
        "7" => Trader,
        "9" => Maiden,
        "3" => Starfruit,
        "6" => Pouch,
        "5" => Garden,
        "2" => Hut,
        "8" => Well,
        "4" => Bamboo,
        "K" => Phoenix,
        "A" => Scatter,
        "R" => Bonus,
        _ => null,
    };

    /// <summary>Whether the symbol pays by itself: not the wild, not the Scatter, not the Bonus.</summary>
    public static bool Pays(short symbol) => symbol is >= Farmer and <= Bamboo;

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
