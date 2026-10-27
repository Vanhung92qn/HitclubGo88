namespace Games.MauBinh.Tests;

/// <summary>
/// mulberry32, word for word the generator of tools/maubinh-diff/maubinh-diff.mjs (<c>generator</c>): the client's verdicts
/// on its streams are frozen there, and these tests rebuild the same streams to judge the C# rules on them.
/// </summary>
internal sealed class TestGenerator(int seed) : IRandomSource
{
    private uint _state = unchecked((uint)seed);

    public uint Next()
    {
        _state = unchecked(_state + 0x6D2B79F5u);
        var t = unchecked((_state ^ (_state >> 15)) * (1u | _state));
        t = unchecked((t + ((t ^ (t >> 7)) * (61u | t))) ^ t);
        return t ^ (t >> 14);
    }

    /// <summary><c>next() % bound</c>, as the tool draws.</summary>
    public int NextBelow(int exclusiveUpperBound) => (int)(Next() % (uint)exclusiveUpperBound);

    /// <summary>Fisher–Yates from the top over codes 0 … 51: bounds 52 down to 2.</summary>
    public int[] Deck()
    {
        var deck = Enumerable.Range(0, Card.DeckSize).ToArray();
        for (var last = deck.Length - 1; last > 0; last--)
        {
            var j = NextBelow(last + 1);
            (deck[last], deck[j]) = (deck[j], deck[last]);
        }

        return deck;
    }
}
