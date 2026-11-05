namespace Games.SunRong;

/// <summary>
/// The seven gem colours: the betting gates, and the colours of the wheel's segments and of the jackpot slot's gems. The value
/// is the colour's code in the database, in the order of the client's paytable (superdragonball/data/sprites/big/hd_sdb.png,
/// "TRẢ THƯỞNG": Vàng, Hồng, Đỏ, Tím, Lam, Lục, Trắng). On the wire a colour travels as its name, never its code
/// (Platform.Protocol's SunRongWire; docs/THIET-KE-SUN-RONG.md §3.1).
/// </summary>
public enum Gem
{
    /// <summary>Vàng: 1 segment of 38, pays 1:36.</summary>
    Yellow = 1,

    /// <summary>Hồng: 1 segment of 38, pays 1:36.</summary>
    Pink = 2,

    /// <summary>Đỏ: 2 segments of 38, pays 1:18.</summary>
    Red = 3,

    /// <summary>Tím: 3 segments of 38, pays 1:12.</summary>
    Purple = 4,

    /// <summary>Lam: 4 segments of 38, pays 1:9.</summary>
    Blue = 5,

    /// <summary>Lục: 9 segments of 38, pays 1:4.</summary>
    Green = 6,

    /// <summary>Trắng: 18 segments of 38, pays 1:2.</summary>
    White = 7,
}

/// <summary>The seven colours, by code (1..7).</summary>
public static class Gems
{
    public const int Count = 7;

    /// <summary>Every colour, by ascending code.</summary>
    public static IReadOnlyList<Gem> All { get; } = [Gem.Yellow, Gem.Pink, Gem.Red, Gem.Purple, Gem.Blue, Gem.Green, Gem.White];

    public static bool IsValid(int code) => code is >= 1 and <= Count;

    public static Gem Of(int code) =>
        IsValid(code) ? (Gem)code : throw new ArgumentOutOfRangeException(nameof(code), code, "A gem code is 1 to 7.");
}
