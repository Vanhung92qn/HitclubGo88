using System.Security.Cryptography;

namespace Games.Aviator;

/// <summary>A source of randomness, injected so the rules stay pure and the tests exact.</summary>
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
/// Where the bird dies (docs/THIET-KE-AVIATOR.md §3.2, the owner's Q1: 3 % to the house): for every target m up to the cap,
/// P(crash ≥ m) = (1 − edge) / m, so every way of cashing out returns 1 − edge and no target beats another. Computed in whole
/// numbers from a draw of 52 bits, under the cap of the version's curve (<see cref="RateCurve.Cap"/>): every draw is told its cap.
/// </summary>
public static class CrashPoint
{
    /// <summary>
    /// The owner's edge, in parts of ten thousand (Q1, 2026-11-01): a value a version's options name, never taken for granted — every
    /// draw is told its edge.
    /// </summary>
    public const int DefaultEdgeBp = 300;

    private const int HalfBits = 26;

    /// <summary>How many values a draw has: 2^52.</summary>
    public const long Draws = 1L << (2 * HalfBits);

    /// <summary>
    /// One crash point from <paramref name="source"/>, under an edge of <paramref name="edgeBp"/> parts of ten thousand, held at
    /// <paramref name="cap"/>, the version's curve's.
    /// </summary>
    public static int Draw(IRandomSource source, int edgeBp, int cap)
    {
        ArgumentNullException.ThrowIfNull(source);
        var high = (long)source.NextBelow(1 << HalfBits);
        var low = (long)source.NextBelow(1 << HalfBits);
        return FromDraw((high << HalfBits) | low, edgeBp, cap);
    }

    /// <summary>The crash point of one draw in [0, <see cref="Draws"/>): floor(100 (1 − edge) / (1 − U)), within [1.00, <paramref name="cap"/>].</summary>
    public static int FromDraw(long draw, int edgeBp, int cap)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(draw);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(draw, Draws);
        ArgumentOutOfRangeException.ThrowIfNegative(edgeBp);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(edgeBp, 10_000);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(cap, RateCurve.Least);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(cap, RateCurve.Ceiling);

        var numerator = (Int128)RateCurve.Least * (10_000 - edgeBp) * Draws;
        var denominator = (Int128)10_000 * (Draws - draw);
        var rate = numerator / denominator;
        return rate >= cap ? cap : rate <= RateCurve.Least ? RateCurve.Least : (int)rate;
    }
}
