using System.Security.Cryptography;

namespace Games.BauCua;

/// <summary>Three dice, each showing one of the six <see cref="Animal"/>s. An undefined animal cannot exist.</summary>
public readonly record struct Dice
{
    public Dice(Animal first, Animal second, Animal third)
    {
        First = Valid(first, nameof(first));
        Second = Valid(second, nameof(second));
        Third = Valid(third, nameof(third));
    }

    public Animal First { get; }

    public Animal Second { get; }

    public Animal Third { get; }

    /// <summary>All three dice show the same animal.</summary>
    public bool IsTriple => First == Second && Second == Third;

    /// <summary>How many of the three dice show <paramref name="animal"/>: 0 to 3.</summary>
    public int CountOf(Animal animal)
    {
        Valid(animal, nameof(animal));
        return (First == animal ? 1 : 0) + (Second == animal ? 1 : 0) + (Third == animal ? 1 : 0);
    }

    /// <summary>Three animals from <paramref name="source"/>, in order.</summary>
    public static Dice Roll(IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new Dice((Animal)source.NextBelow(Gates.Count), (Animal)source.NextBelow(Gates.Count), (Animal)source.NextBelow(Gates.Count));
    }

    private static Animal Valid(Animal animal, string name) =>
        Enum.IsDefined(animal) ? animal : throw new ArgumentOutOfRangeException(name, animal, "A die shows one of the six animals (0 to 5).");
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
