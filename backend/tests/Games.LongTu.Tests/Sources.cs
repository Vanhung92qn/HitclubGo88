namespace Games.LongTu.Tests;

/// <summary>A source that answers the draws it was given, in order, and fails a test that asks for more or out of range.</summary>
internal sealed class ScriptedSource(params int[] values) : IRandomSource
{
    private readonly Queue<int> values = new(values);

    public int Asked { get; private set; }

    public List<int> Bounds { get; } = [];

    public int NextBelow(int exclusiveMax)
    {
        Asked++;
        Bounds.Add(exclusiveMax);
        var value = values.Dequeue();
        Assert.InRange(value, 0, exclusiveMax - 1);
        return value;
    }
}

/// <summary>
/// The two shown-card lists of a turn, compared one by one: a tuple of arrays compares by reference, so <c>Assert.Equal</c> on the tuple
/// would pass on anything.
/// </summary>
internal static class ShownCards
{
    public static void Same(
        (IReadOnlyList<int> Blue, IReadOnlyList<int> Red) one, (IReadOnlyList<int> Blue, IReadOnlyList<int> Red) other)
    {
        Assert.Equal(one.Blue, other.Blue);
        Assert.Equal(one.Red, other.Red);
    }
}

/// <summary>A seeded, reproducible source for many rounds — tests only: the rules never see <see cref="Random"/>.</summary>
internal sealed class SeededSource(int seed) : IRandomSource
{
    private readonly Random random = new(seed);

    public int NextBelow(int exclusiveMax) => random.Next(exclusiveMax);
}
