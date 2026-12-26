using Games.NumberGame;

namespace Games.NumberGame.Tests;

/// <summary>
/// A repeatable stand-in for the cryptographic source (SplitMix64). Drawing by rejection, so every value is exactly equally likely — the
/// measuring tests lean on that, and a biased stand-in would hide a biased draw.
/// </summary>
public sealed class NumberGameSeededRandomSource(ulong seed) : INumberGameRandomSource
{
    private ulong _state = seed;

    public int NextBelow(int exclusiveMax)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(exclusiveMax, 1);
        var span = (ulong)exclusiveMax;
        var floor = (ulong.MaxValue - span + 1) % span;
        ulong next;
        do
        {
            next = Next();
        }
        while (next < floor);

        return (int)(next % span);
    }

    private ulong Next()
    {
        _state += 0x9E3779B97F4A7C15UL;
        var z = _state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}

/// <summary>The choices written out in advance, in order: for the tests that need one exact draw. Running past the end throws.</summary>
public sealed class NumberGameScriptedRandomSource(params int[] choices) : INumberGameRandomSource
{
    private int _taken;

    /// <summary>How many choices have been taken.</summary>
    public int Taken => _taken;

    public int NextBelow(int exclusiveMax)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(exclusiveMax, 1);
        if (_taken >= choices.Length)
        {
            throw new InvalidOperationException($"The script holds {choices.Length} choices and they are all taken.");
        }

        var choice = choices[_taken++];
        return choice < exclusiveMax
            ? choice
            : throw new InvalidOperationException($"The script's choice {choice} is not below {exclusiveMax}.");
    }
}
