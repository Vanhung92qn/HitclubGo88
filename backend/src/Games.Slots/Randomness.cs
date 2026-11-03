using System.Security.Cryptography;

namespace Games.Slots;

/// <summary>Where every random choice of a spin comes from: injected, so the rules hold no randomness of their own and tests can script the draws.</summary>
public interface IRandomSource
{
    /// <summary>A whole number in [0, <paramref name="exclusiveMax"/>), each equally likely.</summary>
    int NextBelow(int exclusiveMax);
}

/// <summary>
/// The source for money (CLAUDE.md rule 15): the operating system's cryptographic generator. <c>GetInt32</c> draws by
/// rejection, so every value is exactly equally likely.
/// </summary>
public sealed class CryptoRandomSource : IRandomSource
{
    public int NextBelow(int exclusiveMax) => RandomNumberGenerator.GetInt32(exclusiveMax);
}

/// <summary>Symbols with their weights: one reel's table, as data. A symbol's chance is its weight over the total.</summary>
public sealed class WeightedSymbols
{
    private readonly short[] _bag;

    /// <param name="weights">Each symbol with its whole weight; none below 1.</param>
    public WeightedSymbols(params (short Symbol, int Weight)[] weights)
    {
        ArgumentNullException.ThrowIfNull(weights);
        if (weights.Length == 0 || weights.Any(entry => entry.Weight < 1))
        {
            throw new ArgumentException("A reel has at least one symbol, each of weight 1 or more.", nameof(weights));
        }

        Weights = weights;
        _bag = [.. weights.SelectMany(entry => Enumerable.Repeat(entry.Symbol, entry.Weight))];
    }

    public IReadOnlyList<(short Symbol, int Weight)> Weights { get; }

    public int Total => _bag.Length;

    public short Draw(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return _bag[random.NextBelow(_bag.Length)];
    }

    /// <summary>Whether the reel holds the symbol at all.</summary>
    public bool Holds(short symbol) => Array.IndexOf(_bag, symbol) >= 0;
}
