using System.Numerics;

namespace Games.Slots.Tests;

/// <summary>
/// A seeded generator good enough for long statistical runs (xoshiro256**, seeded by splitmix64): the same draws each run,
/// so a test of the odds is never flaky. Tests only: money draws crypto. The family's <see cref="SeededRandom"/> wraps a
/// seeded <see cref="Random"/>, whose old subtractive generator drew Na Tra's lines 2–5 deviations low at every extra level
/// over 20 million spins, where this one and the crypto source both scatter around the exact figure (NHAT-KY 2026-11-06).
/// </summary>
internal sealed class Xoshiro : IRandomSource
{
    private ulong _s0;
    private ulong _s1;
    private ulong _s2;
    private ulong _s3;

    public Xoshiro(ulong seed)
    {
        var mixer = seed;
        _s0 = SplitMix(ref mixer);
        _s1 = SplitMix(ref mixer);
        _s2 = SplitMix(ref mixer);
        _s3 = SplitMix(ref mixer);
    }

    /// <summary>A whole number in [0, <paramref name="exclusiveMax"/>), each equally likely: draws past the last whole multiple are drawn again.</summary>
    public int NextBelow(int exclusiveMax)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(exclusiveMax);
        var range = (ulong)exclusiveMax;
        var limit = ulong.MaxValue - (ulong.MaxValue % range);
        while (true)
        {
            var draw = Next();
            if (draw < limit)
            {
                return (int)(draw % range);
            }
        }
    }

    private ulong Next()
    {
        var result = BitOperations.RotateLeft(_s1 * 5, 7) * 9;
        var shifted = _s1 << 17;
        _s2 ^= _s0;
        _s3 ^= _s1;
        _s1 ^= _s2;
        _s0 ^= _s3;
        _s2 ^= shifted;
        _s3 = BitOperations.RotateLeft(_s3, 45);
        return result;
    }

    private static ulong SplitMix(ref ulong state)
    {
        state += 0x9E3779B97F4A7C15;
        var mixed = state;
        mixed = (mixed ^ (mixed >> 30)) * 0xBF58476D1CE4E5B9;
        mixed = (mixed ^ (mixed >> 27)) * 0x94D049BB133111EB;
        return mixed ^ (mixed >> 31);
    }
}
