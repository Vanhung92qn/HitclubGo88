using System.Security.Cryptography;

namespace Games.Sicbo;

/// <summary>Three dice, each 1 to 6. An invalid face cannot exist.</summary>
public readonly record struct Dice
{
    public Dice(int first, int second, int third)
    {
        First = Face(first, nameof(first));
        Second = Face(second, nameof(second));
        Third = Face(third, nameof(third));
    }

    public int First { get; }

    public int Second { get; }

    public int Third { get; }

    public int Total => First + Second + Third;

    /// <summary>All three dice show the same face (the rules image calls it "Bão").</summary>
    public bool IsTriple => First == Second && Second == Third;

    /// <summary>How many of the three dice show <paramref name="face"/>: 0 to 3.</summary>
    public int CountOf(int face)
    {
        Face(face, nameof(face));
        return (First == face ? 1 : 0) + (Second == face ? 1 : 0) + (Third == face ? 1 : 0);
    }

    /// <summary>Three faces from <paramref name="source"/>, in order.</summary>
    public static Dice Roll(IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new Dice(source.NextBelow(6) + 1, source.NextBelow(6) + 1, source.NextBelow(6) + 1);
    }

    private static int Face(int value, string name) =>
        value is >= 1 and <= 6 ? value : throw new ArgumentOutOfRangeException(name, value, "A die shows 1 to 6.");
}

/// <summary>Where every random choice of a round comes from: injected, so the rules hold no randomness of their own and tests
/// can script the draws.</summary>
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
