namespace Games.TienLen.Tests;

/// <summary>A deterministic shuffle source for tests: the same seed deals the same cards, so a failure replays. Never for money.</summary>
internal sealed class SeededShuffleSource(int seed) : IShuffleSource
{
    private readonly Random _random = new(seed);

    public int NextBelow(int exclusiveUpperBound) => _random.Next(exclusiveUpperBound);
}

/// <summary>A shuffle source that answers what the test tells it to, and remembers every bound it was asked for.</summary>
internal sealed class ScriptedShuffleSource(Func<int, int> answer) : IShuffleSource
{
    public List<int> Bounds { get; } = [];

    public int NextBelow(int exclusiveUpperBound)
    {
        Bounds.Add(exclusiveUpperBound);
        return answer(exclusiveUpperBound);
    }
}
