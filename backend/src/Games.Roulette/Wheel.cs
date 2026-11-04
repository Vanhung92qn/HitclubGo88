using System.Security.Cryptography;

namespace Games.Roulette;

/// <summary>Where every random choice of a round comes from: injected, so the rules hold no randomness of their own.</summary>
public interface IRandomSource
{
    /// <summary>A whole number in [0, <paramref name="exclusiveMax"/>), each equally likely.</summary>
    int NextBelow(int exclusiveMax);
}

/// <summary>
/// The source for money (CLAUDE.md rule 15): the operating system's cryptographic generator. <c>GetInt32</c> draws by
/// rejection, so every value is exactly equally likely — no modulo bias.
/// </summary>
public sealed class CryptoRandomSource : IRandomSource
{
    public int NextBelow(int exclusiveMax) => RandomNumberGenerator.GetInt32(exclusiveMax);
}

/// <summary>A pocket's colour, numbered as the client numbers it (GameDefine3959.ts COLOR_TYPE).</summary>
public enum PocketColor
{
    Green = 0,
    Red = 1,
    Black = 2,
}

/// <summary>
/// The wheel: 37 pockets, one zero (GameDefine3959.ts WHEEL_NUMBER, NUMBER_LIST; TableManager3959.ts R = 360 / 37; the rules
/// image "37 SỐ"). A number is what the wire calls <c>dr</c>, <c>lhr</c>, a <c>type</c> in the statistics.
/// </summary>
public static class Wheel
{
    public const int Pockets = 37;

    private static readonly int[] Reds = [1, 3, 5, 7, 9, 12, 14, 16, 18, 19, 21, 23, 25, 27, 30, 32, 34, 36];

    /// <summary>The pockets in their order on the wheel (GameDefine3959.ts:26).</summary>
    public static IReadOnlyList<int> Order { get; } =
        [5, 24, 16, 33, 1, 20, 14, 31, 9, 22, 18, 29, 7, 28, 12, 35, 3, 26, 0, 32, 15, 19, 4, 21, 2, 25, 17, 34, 6, 27, 13, 36, 11, 30, 8, 23, 10];

    public static bool IsNumber(int number) => number is >= 0 and < Pockets;

    public static PocketColor ColorOf(int number)
    {
        if (!IsNumber(number))
        {
            throw new ArgumentOutOfRangeException(nameof(number), number, "A number is 0 to 36.");
        }

        return number == 0 ? PocketColor.Green : Array.IndexOf(Reds, number) >= 0 ? PocketColor.Red : PocketColor.Black;
    }

    /// <summary>A fair spin: what the ball lands on, every pocket exactly equally likely.</summary>
    public static int Spin(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return random.NextBelow(Pockets);
    }
}
