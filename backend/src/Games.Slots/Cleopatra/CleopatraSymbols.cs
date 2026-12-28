using Games.Slots.Cc30;

namespace Games.Slots.Cleopatra;

/// <summary>
/// Bí Mật Cleopatra's symbols and what they pay (Sprites/Info_Page2.png of bundle ktek_slot_9988). The client names each one by
/// a short text in the grid it is sent (<c>matrix</c>) and maps it to a sprite itself: the ten paying symbols are "2".."10" and
/// "J", the Scatter "A", the scarab "R", the wild "K" and the god Ra "R1" (T513/CustomType9988.ts:9-21 SYMBOLS, BONUS_SYMBOL
/// "R", WILD_SYMBOL "K", SCATTER_SYMBOL "A"; T511/Config9988.js:60-73 lists them reel by reel).
/// <para>
/// 🔴 The codes "J" and "10" are NOT in the order T511/Config9988.js:74 SYMBOL_SMALL_NAME_LIST writes them: that list is the
/// order of the small sprites, and Info_Page2.png pays the card ranks A &gt; K &gt; Q &gt; J &gt; 10, so "J" (12/8/6) is worth
/// more than "10" (8/6/3). The recorded frames agree — "J;300000.00;3;1;6;10" pays 6 coins for a run of three, "9" (the Queen)
/// pays 8.
/// </para>
/// </summary>
public static class CleopatraSymbols
{
    /// <summary>
    /// The pharaoh ("2"), the top symbol: a gold face under a blue and gold nemes with the uraeus. Not Cleopatra, who is
    /// the wild.
    /// </summary>
    public const short Pharaoh = 1;

    /// <summary>Horus ("3").</summary>
    public const short Horus = 2;

    /// <summary>Anubis ("4").</summary>
    public const short Anubis = 3;

    /// <summary>The pyramids ("5").</summary>
    public const short Pyramid = 4;

    /// <summary>The ankh ("6").</summary>
    public const short Ankh = 5;

    /// <summary>The card A ("7"), the highest of the five card ranks — not the Scatter, which the client names "A".</summary>
    public const short AceCard = 6;

    /// <summary>The card K ("8") — not the wild, which the client names "K".</summary>
    public const short KingCard = 7;

    /// <summary>The card Q ("9").</summary>
    public const short QueenCard = 8;

    /// <summary>The card J ("J").</summary>
    public const short JackCard = 9;

    /// <summary>The card 10 ("10"), the lowest symbol.</summary>
    public const short TenCard = 10;

    /// <summary>
    /// The Scatter ("A"), the golden mask: three of them, one on each of reels 2, 3 and 4, open ten free spins
    /// (_frompack/infoPage2Left.csv: "3 [Scatter] trigger Free Game with 10 Free Spins").
    /// </summary>
    public const short Scatter = 11;

    /// <summary>
    /// The scarab ("R"), which pays nothing by itself: five of them anywhere on a paid spin open the bonus game, where each
    /// carries a value in coins (T513/CustomType9988.ts:3 BONUS_VALUES).
    /// </summary>
    public const short Scarab = 12;

    /// <summary>
    /// The wild ("K"), Cleopatra's cartouche: only in the free game, and it stands for every symbol but the scarab
    /// (_frompack/infoPage2Right.csv). On all five reels of one free spin it pops the jackpot.
    /// </summary>
    public const short Wild = 13;

    /// <summary>
    /// Ra ("R1"), on the bonus board only: when it lands it collects every scarab then on the board and holds their sum
    /// (T519/InterlacedTable9988.js, and the recorded bonus where two of them each held 424 = the eight scarabs' values).
    /// </summary>
    public const short Ra = 14;

    /// <summary>
    /// An empty cell of the bonus board, which the client names "J" (T513/CustomType9988.ts:10 SYMBOLS.EMPTY) — the same text
    /// as the card J, which never appears on a bonus board, so the two never meet.
    /// </summary>
    public const short Empty = 15;

    /// <summary>Five reels of three: 243 ways (Sprites/_2/Info_Page1.png, "Game 243").</summary>
    public const int Rows = 3;

    public const int Reels = 5;

    public const int Cells = Reels * Rows;

    /// <summary>The paying symbols, from the one worth most.</summary>
    public static readonly IReadOnlyList<short> Paying =
        [Pharaoh, Horus, Anubis, Pyramid, Ankh, AceCard, KingCard, QueenCard, JackCard, TenCard];

    /// <summary>What a run of three, four and five reels pays in coins, symbol by symbol (Sprites/Info_Page2.png).</summary>
    public static readonly WaysTable Table = new(
    [
        (Pharaoh, 88, 188, 388),
        (Horus, 48, 80, 188),
        (Anubis, 30, 40, 88),
        (Pyramid, 18, 32, 68),
        (Ankh, 14, 24, 50),
        (AceCard, 12, 20, 40),
        (KingCard, 10, 16, 32),
        (QueenCard, 8, 14, 24),
        (JackCard, 6, 8, 12),
        (TenCard, 3, 6, 8),
    ]);

    /// <summary>The symbol's name in the client's grid; the grid carries nothing else.</summary>
    public static string NameOf(short symbol) => symbol switch
    {
        Pharaoh => "2",
        Horus => "3",
        Anubis => "4",
        Pyramid => "5",
        Ankh => "6",
        AceCard => "7",
        KingCard => "8",
        QueenCard => "9",
        JackCard => "J",
        TenCard => "10",
        Scatter => "A",
        Scarab => "R",
        Wild => "K",
        Ra => "R1",
        Empty => "J",
        _ => throw new ArgumentOutOfRangeException(nameof(symbol), symbol, "Not a symbol of Bí Mật Cleopatra."),
    };

    /// <summary>Whether the symbol pays by itself: not the Scatter, not the scarab, not the wild.</summary>
    public static bool Pays(short symbol) => symbol is >= Pharaoh and <= TenCard;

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

    /// <summary>How many of the five reels show the symbol at least once.</summary>
    public static int ReelsShowing(IReadOnlyList<short> cells, short symbol)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var reels = 0;
        for (var reel = 0; reel < Reels; reel++)
        {
            for (var row = 0; row < Rows; row++)
            {
                if (cells[(reel * Rows) + row] == symbol)
                {
                    reels++;
                    break;
                }
            }
        }

        return reels;
    }
}
