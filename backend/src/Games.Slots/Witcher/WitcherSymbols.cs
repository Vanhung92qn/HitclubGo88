using Games.Slots.Cc30;

namespace Games.Slots.Witcher;

/// <summary>
/// The Witcher's symbols and what they pay (Sprites/Info_1.png, Info_2.png of bundle ktek_slot_9985). The client names each one
/// by a short text in the grid it is sent (<c>matrix</c>), which it maps to a sprite by itself: the eleven paying symbols are
/// "2".."10", "J" and "Q" (Sprites/symbol_small_*.png, in this order of value), the Scatter "A", Geralt's wild "K" and the
/// multiplying wild of Triss and Yennefer "K1" (SlotGameWriter9985.js:866, 884 reads "K1" on reels 1 and 5).
/// </summary>
public static class WitcherSymbols
{
    /// <summary>Ciri, the top symbol.</summary>
    public const short Ciri = 1;

    public const short Renfri = 2;

    public const short Sabrina = 3;

    public const short Jaskier = 4;

    public const short Gem = 5;

    public const short Pouch = 6;

    public const short Scroll = 7;

    public const short Book = 8;

    public const short Wolf = 9;

    public const short Claw = 10;

    public const short Caltrop = 11;

    /// <summary>The Scatter ("A"): three of them, one on each of reels 2, 3 and 4, open the free game (Info_3.png).</summary>
    public const short Scatter = 12;

    /// <summary>
    /// Geralt's wild ("K"), which fills a whole reel: reel 1 in the paid game (SlotReel9985.js:106 shows it on col 0 outside the
    /// free game), reel 3 of every free spin (Info_3.png, "Luôn xuất hiện ở cột 3 trong suốt 8 lần quay").
    /// </summary>
    public const short Geralt = 13;

    /// <summary>
    /// The wild of Triss and Yennefer ("K1"), on reels 1 and 5 of a free spin only (Info_3.png): one cell of it stands for as
    /// many of a symbol as the magic bar's multiplier.
    /// </summary>
    public const short Magic = 14;

    /// <summary>Five reels of three: 243 ways (Info_1.png, "Game 243").</summary>
    public const int Rows = 3;

    public const int Reels = 5;

    public const int Cells = Reels * Rows;

    /// <summary>The paying symbols, from the one worth most.</summary>
    public static readonly IReadOnlyList<short> Paying = [Ciri, Renfri, Sabrina, Jaskier, Gem, Pouch, Scroll, Book, Wolf, Claw, Caltrop];

    /// <summary>What a run of three, four and five reels pays in coins, symbol by symbol (Info_2.png).</summary>
    public static readonly WaysTable Table = new(
    [
        (Ciri, 88, 218, 688),
        (Renfri, 68, 168, 388),
        (Sabrina, 38, 80, 188),
        (Jaskier, 30, 40, 88),
        (Gem, 16, 32, 60),
        (Pouch, 12, 24, 50),
        (Scroll, 10, 20, 40),
        (Book, 8, 16, 32),
        (Wolf, 6, 12, 24),
        (Claw, 4, 8, 16),
        (Caltrop, 2, 4, 8),
    ]);

    /// <summary>The symbol's name in the client's grid; the grid carries nothing else.</summary>
    public static string NameOf(short symbol) => symbol switch
    {
        Ciri => "2",
        Renfri => "3",
        Sabrina => "4",
        Jaskier => "5",
        Gem => "6",
        Pouch => "7",
        Scroll => "8",
        Book => "9",
        Wolf => "10",
        Claw => "J",
        Caltrop => "Q",
        Scatter => "A",
        Geralt => "K",
        Magic => "K1",
        _ => throw new ArgumentOutOfRangeException(nameof(symbol), symbol, "Not a symbol of the Witcher."),
    };

    /// <summary>Whether the symbol pays by itself: not a Scatter and not a wild.</summary>
    public static bool Pays(short symbol) => symbol is >= Ciri and <= Caltrop;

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
