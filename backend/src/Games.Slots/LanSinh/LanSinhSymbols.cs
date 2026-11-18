using Games.Slots.Cc30;

namespace Games.Slots.LanSinh;

/// <summary>
/// Lân Sinh Phú Quý's symbols (docs/HOP-DONG-SLOT-CC30-WAYS.md §2.3-§2.4; sprites cc30-lan-sinhphu-quy-9738/data/sprite/9738_StaticSymbols,
/// pays LSIMG 4). A symbol is its wire code where that is a digit; the cards J, 10 and 9 are "Q", "B" and "C" on the wire.
/// </summary>
public static class LanSinhSymbols
{
    /// <summary>The golden horse: the only symbol besides the pouch that pays a run of two.</summary>
    public const short Horse = 2;

    /// <summary>The purple pouch.</summary>
    public const short Pouch = 3;

    public const short Orange = 4;

    /// <summary>The silver ingot.</summary>
    public const short Ingot = 5;

    public const short Firecracker = 6;

    /// <summary>The card A ("7").</summary>
    public const short Ace = 7;

    /// <summary>The card K ("8").</summary>
    public const short King = 8;

    /// <summary>The card Q ("9").</summary>
    public const short Queen = 9;

    /// <summary>The card J (wire "Q").</summary>
    public const short Jack = 10;

    /// <summary>The card 10 (wire "B").</summary>
    public const short Ten = 11;

    /// <summary>The card 9 (wire "C").</summary>
    public const short Nine = 12;

    /// <summary>The red envelopes (wire "A"): pays by ways like any symbol, and three reels of it open the free game.</summary>
    public const short Scatter = 100;

    /// <summary>The red-green Wild (wire "K"), reels 2 to 4: stands for every symbol, the Scatter too, and may turn (LSIMG 1).</summary>
    public const short Wild = 101;

    /// <summary>The purple Wild (wire "K1") a turned <see cref="Wild"/> becomes: stands for every symbol, the Scatter too, and fills its reel with gold.</summary>
    public const short PurpleWild = 102;

    /// <summary>The gold Wild (wire "KS"): stands for every symbol but the Scatter.</summary>
    public const short GoldWild = 103;

    private static readonly short[] Wilds = [Wild, PurpleWild, GoldWild];

    private static readonly short[] ScatterWilds = [Wild, PurpleWild];

    /// <summary>Whether a cell is one of the three Wilds — each shoots a coin into the Lân (DataStore9738.ts:197-208).</summary>
    public static bool IsWild(short symbol) => symbol is Wild or PurpleWild or GoldWild;

    /// <summary>
    /// The pays in coins for a run of 2, 3, 4 and 5 reels (LSIMG 4) and the wilds of each: <see cref="GoldWild"/> never stands for the
    /// Scatter (LSIMG 1). Every line of TutorialData9738.json reads as this table pays.
    /// </summary>
    public static readonly WaysTable Pays = new(
    [
        new WaysPay(Horse, 5, 10, 15, 30, Wilds),
        new WaysPay(Pouch, 3, 8, 10, 20, Wilds),
        new WaysPay(Orange, 0, 5, 8, 15, Wilds),
        new WaysPay(Ingot, 0, 3, 5, 8, Wilds),
        new WaysPay(Firecracker, 0, 3, 5, 8, Wilds),
        new WaysPay(Ace, 0, 2, 3, 5, Wilds),
        new WaysPay(King, 0, 2, 3, 5, Wilds),
        new WaysPay(Queen, 0, 2, 3, 5, Wilds),
        new WaysPay(Jack, 0, 1, 2, 3, Wilds),
        new WaysPay(Ten, 0, 1, 2, 3, Wilds),
        new WaysPay(Nine, 0, 1, 2, 3, Wilds),
        new WaysPay(Scatter, 0, 2, 5, 10, ScatterWilds),
    ]);

    /// <summary>A symbol as the frames write it.</summary>
    public static string Name(short symbol) => symbol switch
    {
        >= Horse and <= Queen => ((char)('0' + symbol)).ToString(),
        Jack => "Q",
        Ten => "B",
        Nine => "C",
        Scatter => "A",
        Wild => "K",
        PurpleWild => "K1",
        GoldWild => "KS",
        _ => throw new ArgumentOutOfRangeException(nameof(symbol), symbol, "Not a symbol of Lân Sinh."),
    };

    /// <summary>A symbol from its wire name; null for a name that is none of Lân Sinh's.</summary>
    public static short? Parse(string name) => name switch
    {
        "2" => Horse,
        "3" => Pouch,
        "4" => Orange,
        "5" => Ingot,
        "6" => Firecracker,
        "7" => Ace,
        "8" => King,
        "9" => Queen,
        "Q" => Jack,
        "B" => Ten,
        "C" => Nine,
        "A" => Scatter,
        "K" => Wild,
        "K1" => PurpleWild,
        "KS" => GoldWild,
        _ => null,
    };
}
