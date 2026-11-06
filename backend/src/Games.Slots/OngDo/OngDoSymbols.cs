using System.Globalization;
using Games.Slots.Cc30;

namespace Games.Slots.OngDo;

/// <summary>
/// Ông Đồ's symbols (docs/HOP-DONG-SLOT-CC30.md §18.2). The numbers are the client's own names (data/UI/StaticSymbols/&lt;name&gt;.png);
/// "B" and "C", the Scatter "A" and the Wild "K" carry codes of ours.
/// </summary>
public static class OngDoSymbols
{
    /// <summary>The dragon seal ("2").</summary>
    public const short Seal = 2;

    /// <summary>The inkstone and brush ("3").</summary>
    public const short Inkstone = 3;

    /// <summary>The red envelope ("4").</summary>
    public const short RedEnvelope = 4;

    /// <summary>The fan ("5").</summary>
    public const short Fan = 5;

    /// <summary>The apricot blossom ("6").</summary>
    public const short Apricot = 6;

    /// <summary>The chrysanthemum ("7").</summary>
    public const short Chrysanthemum = 7;

    /// <summary>A, K, Q and J: the client names them "8", "9", "B" and "C".</summary>
    public const short Ace = 8;
    public const short King = 9;
    public const short Queen = 11;
    public const short Jack = 12;

    /// <summary>Ông Đồ, the Scatter ("A"): it pays nothing over the ways; it takes the ribbon's cell over its reel (§18.4).</summary>
    public const short Scatter = 100;

    /// <summary>The Wild ("K"), on reels 2 to 4 only: it stands for every paying symbol (IMG 5).</summary>
    public const short Wild = 101;

    /// <summary>The coins of a run of 3, 4 and 5 reels (IMG 5; every pay line of TutorialData9932.json agrees). Wins are told in this order.</summary>
    public static readonly WaysTable Pays = new(
    [
        (Seal, 50, 100, 150),
        (Inkstone, 40, 80, 120),
        (RedEnvelope, 30, 60, 90),
        (Fan, 20, 40, 60),
        (Apricot, 15, 30, 45),
        (Chrysanthemum, 15, 30, 45),
        (Ace, 10, 20, 30),
        (King, 10, 20, 30),
        (Queen, 8, 16, 24),
        (Jack, 8, 16, 24),
    ]);

    /// <summary>The client's name of a symbol, as <c>mx</c> and <c>pl</c> carry it.</summary>
    public static string NameOf(short symbol) => symbol switch
    {
        Scatter => "A",
        Wild => "K",
        Queen => "B",
        Jack => "C",
        _ => symbol.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>The symbol the client names so; null for a name that is not one of Ông Đồ's.</summary>
    public static short? Parse(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name switch
        {
            "A" => Scatter,
            "K" => Wild,
            "B" => Queen,
            "C" => Jack,
            _ when name.Length == 1 && short.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && Pays.PayOf(number, 5) > 0 => number,
            _ => null,
        };
    }
}
