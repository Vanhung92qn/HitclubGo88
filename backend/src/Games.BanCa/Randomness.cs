using System.Security.Cryptography;

namespace Games.BanCa;

/// <summary>
/// Where every random choice that decides money comes from — whether a hit catches its fish, and what a ranged fish pays:
/// injected, so the rules hold no randomness of their own and tests can script the draws.
/// </summary>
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

/// <summary>
/// The fish world's generator: SplitMix64 over a desk's seed, so every host draws the same fish from the same seed
/// (docs/THIET-KE-BAN-CA.md §2.4). 🔴 Never for money: it is predictable from the seed by design. It is not an
/// <see cref="IRandomSource"/>, and a test holds that no catch rule can take it.
/// </summary>
public sealed class WorldRandom
{
    private ulong _state;

    /// <summary>A stream of its own for each (seed, stream) — a desk's phase — so that a phase is drawn without the ones before it.</summary>
    public WorldRandom(long seed, long stream)
    {
        _state = unchecked((ulong)seed ^ ((ulong)stream * 0x9E37_79B9_7F4A_7C15UL));
        // Spread the start: a seed and its neighbours must not open with neighbouring draws.
        Next();
        Next();
    }

    /// <summary>A whole number in [0, <paramref name="exclusiveMax"/>). The tiny modulo bias is harmless here: it decides no money.</summary>
    public int Below(int exclusiveMax)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(exclusiveMax);
        return (int)(Next() % (ulong)exclusiveMax);
    }

    /// <summary>A whole number in [<paramref name="lowest"/>, <paramref name="highest"/>].</summary>
    public int Between(int lowest, int highest)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(highest, lowest);
        return lowest + Below(highest - lowest + 1);
    }

    /// <summary>A number in [0, 1).</summary>
    public double Fraction() => (Next() >> 11) * (1.0 / (1UL << 53));

    /// <summary>A number in [<paramref name="lowest"/>, <paramref name="highest"/>).</summary>
    public double Between(double lowest, double highest) => lowest + ((highest - lowest) * Fraction());

    /// <summary>True with probability <paramref name="percent"/> / 100.</summary>
    public bool Chance(int percent) => Below(100) < percent;

    private ulong Next()
    {
        unchecked
        {
            var z = _state += 0x9E37_79B9_7F4A_7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58_476D_1CE4_E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D0_49BB_1331_11EBUL;
            return z ^ (z >> 31);
        }
    }
}
