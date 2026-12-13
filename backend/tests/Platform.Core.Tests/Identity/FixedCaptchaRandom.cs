using Platform.Core.Identity;

namespace Platform.Core.Tests.Identity;

/// <summary>SplitMix64 from a seed: the same sequence on every machine and runtime, so a captcha image comes out the same pixels.</summary>
internal sealed class FixedCaptchaRandom(ulong seed) : ICaptchaRandom
{
    private ulong _state = seed;

    public int NextBelow(int maxExclusive) => (int)(NextBits() % (ulong)maxExclusive);

    public double NextUnit() => (NextBits() >> 11) * (1.0 / (1UL << 53));

    private ulong NextBits()
    {
        unchecked
        {
            var z = _state += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }
}

/// <summary>Always the same draw: <see cref="NextBelow"/> gives <c>value % max</c>, <see cref="NextUnit"/> one half.</summary>
internal sealed class ConstantCaptchaRandom(int value) : ICaptchaRandom
{
    public int NextBelow(int maxExclusive) => value % maxExclusive;

    public double NextUnit() => 0.5;
}
