using Games.Slots.Cc30;

namespace Games.Slots.TayDu;

/// <summary>
/// Tây Du's symbols by the codes its frames carry (docs/HOP-DONG-SLOT-CC30-WAYS.md §3.3; TDIMG 3, 5): four weapons that pay most and
/// four letters; Kim Đan, which is both the Scatter that opens rows and the Wild; the Bonus Hồ Lô. The free game draws the same codes
/// and the client paints <c>2</c>…<c>5</c> as its weapons and <c>K</c> as Ngộ Không (SlotSymbol9947.ts:73-92).
/// </summary>
public static class TayDuSymbols
{
    /// <summary>"2": Kim Cang Trát (free game: Tam Tiêm Đao).</summary>
    public const short Vajra = 2;

    /// <summary>"3": Quạt Ba Tiêu (free game: Phong Hỏa Luân).</summary>
    public const short Fan = 3;

    /// <summary>"4": Ngọc Tịnh Bình (free game: Lung Linh Bảo Tháp).</summary>
    public const short Vase = 4;

    /// <summary>"5": Thừng Hoàng Kim (free game: Cửu Xỉ Đinh Ba).</summary>
    public const short Rope = 5;

    /// <summary>"6": A.</summary>
    public const short Ace = 6;

    /// <summary>"7": K, the letter (not the Wild <c>K</c>).</summary>
    public const short King = 7;

    /// <summary>"J".</summary>
    public const short Jack = 11;

    /// <summary>"Q".</summary>
    public const short Queen = 12;

    /// <summary>"K": Kim Đan — the Scatter that opens a row and the Wild (TDIMG 4); Ngộ Không's Wild in the free game.</summary>
    public const short Wild = 100;

    /// <summary>"R": the Bonus Hồ Lô, on reels 1, 3 and 5 of a paid spin only.</summary>
    public const short Bonus = 101;

    /// <summary>The symbols a reel draws apart from Kim Đan and the Bonus, in the paytable's order.</summary>
    public static IReadOnlyList<short> Plain { get; } = [Vajra, Fan, Vase, Rope, Ace, King, Queen, Jack];

    /// <summary>The four weapons: a run of five of one of them raises the free game's multiplier (TDIMG 5).</summary>
    public static IReadOnlyList<short> Weapons { get; } = [Vajra, Fan, Vase, Rope];

    /// <summary>
    /// The coins of a run of 3, 4 and 5 reels, a way (TDIMG 3; every one of TutorialData9947.json's 28 <c>pl</c> lines). Kim Đan stands
    /// for every one of them, never for the Bonus; neither pays.
    /// </summary>
    public static readonly WaysTable Pays = new(
    [
        (Vajra, 100, 120, 150),
        (Fan, 50, 90, 120),
        (Vase, 40, 60, 100),
        (Rope, 25, 50, 80),
        (Ace, 20, 25, 55),
        (King, 10, 15, 50),
        (Queen, 8, 10, 30),
        (Jack, 6, 8, 20),
    ]);

    /// <summary>A symbol as its frames write it.</summary>
    public static string Name(short symbol) => symbol switch
    {
        >= Vajra and <= King => ((char)('0' + symbol)).ToString(),
        Jack => "J",
        Queen => "Q",
        Wild => "K",
        Bonus => "R",
        _ => throw new ArgumentOutOfRangeException(nameof(symbol), symbol, "Not a symbol of Tây Du."),
    };

    /// <summary>A symbol as its frames write it, read back.</summary>
    public static short Parse(string name) => name switch
    {
        "2" => Vajra,
        "3" => Fan,
        "4" => Vase,
        "5" => Rope,
        "6" => Ace,
        "7" => King,
        "J" => Jack,
        "Q" => Queen,
        "K" => Wild,
        "R" => Bonus,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Not a symbol of Tây Du."),
    };
}
