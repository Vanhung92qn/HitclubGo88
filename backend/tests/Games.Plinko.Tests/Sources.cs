using Games.Plinko;

namespace Games.Plinko.Tests;

/// <summary>A source that answers the draws it was given, in order, and fails a test that asks for more or out of range.</summary>
internal sealed class ScriptedSource(params int[] values) : IRandomSource
{
    private readonly Queue<int> values = new(values);

    public int Asked { get; private set; }

    public int NextBelow(int exclusiveMax)
    {
        Asked++;
        var value = values.Dequeue();
        Assert.InRange(value, 0, exclusiveMax - 1);
        return value;
    }
}

/// <summary>A source that always answers the same number, held inside the bound it is asked for.</summary>
internal sealed class FixedRandom(int value) : IRandomSource
{
    public int NextBelow(int exclusiveMax) => Math.Min(value, exclusiveMax - 1);
}

/// <summary>A seeded, reproducible source for many spins — tests only: the rules never see <see cref="Random"/>.</summary>
internal sealed class SeededSource(int seed) : IRandomSource
{
    private readonly Random random = new(seed);

    public int NextBelow(int exclusiveMax) => random.Next(exclusiveMax);
}
