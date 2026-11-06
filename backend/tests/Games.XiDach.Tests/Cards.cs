namespace Games.XiDach.Tests;

/// <summary>Cards by their wire codes, and random sources for tests.</summary>
internal static class Cards
{
    /// <summary>The cards <paramref name="codes"/> name, e.g. <c>H("AC", "KR")</c>.</summary>
    public static Card[] H(params string[] codes) => codes.Select(Card.Parse).ToArray();

    public static Hand Hand(params string[] codes) => Games.XiDach.Hand.Of(H(codes));
}

/// <summary>A seeded source: the same draws on every run (tests only — money draws with <see cref="CryptoRandomSource"/>, rule 15).</summary>
internal sealed class SeededRandom(int seed) : IRandomSource
{
    private readonly Random _random = new(seed);

    public int NextBelow(int exclusiveMax) => _random.Next(exclusiveMax);
}

/// <summary>A source that answers the picks it is given, in order.</summary>
internal sealed class ScriptedRandom(params int[] picks) : IRandomSource
{
    private readonly Queue<int> _picks = new(picks);

    public int NextBelow(int exclusiveMax) => _picks.Dequeue();
}
