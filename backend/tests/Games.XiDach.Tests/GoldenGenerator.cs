namespace Games.XiDach.Tests;

/// <summary>
/// mulberry32, as the Mậu Binh golden tests draw (tests/Games.MauBinh.Tests/TestGenerator.cs): a generator of our own, so that a golden
/// record never depends on how a runtime's seeded <see cref="Random"/> draws. Tests only — money draws with <see cref="CryptoRandomSource"/>
/// (CLAUDE.md rule 15).
/// </summary>
internal sealed class GoldenGenerator(int seed) : IRandomSource
{
    private uint _state = unchecked((uint)seed);

    public uint Next()
    {
        _state = unchecked(_state + 0x6D2B79F5u);
        var t = unchecked((_state ^ (_state >> 15)) * (1u | _state));
        t = unchecked((t + ((t ^ (t >> 7)) * (61u | t))) ^ t);
        return t ^ (t >> 14);
    }

    /// <summary><c>next() % bound</c>: a slight bias, the same on every run.</summary>
    public int NextBelow(int exclusiveMax) => (int)(Next() % (uint)exclusiveMax);
}
