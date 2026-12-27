namespace Games.Baccarat.Tests;

/// <summary>A source that answers the draws it was given, in order, and fails a test that asks for more or out of range.</summary>
internal sealed class ScriptedSource(params int[] values) : IRandomSource
{
    private readonly Queue<int> values = new(values);

    public int Remaining => values.Count;

    public int NextBelow(int exclusiveMax)
    {
        var value = values.Dequeue();
        Assert.InRange(value, 0, exclusiveMax - 1);
        return value;
    }
}

/// <summary>A seeded, reproducible source for many rounds — tests only: the rules never see <see cref="Random"/>.</summary>
internal sealed class SeededSource(int seed) : IRandomSource
{
    private readonly Random random = new(seed);

    public int NextBelow(int exclusiveMax) => random.Next(exclusiveMax);
}

internal static class Deals
{
    /// <summary>The decks the tests deal from unless they say otherwise: Kim Tài's eight (BaccaratVariants.DecksOf).</summary>
    public const int Decks = 8;

    /// <summary>
    /// The draws that make a fresh shoe deal <paramref name="cards"/> in that order: each the position of the first copy of
    /// the wanted card among the cards still in the shoe, by number (<see cref="Shoe.Draw"/>).
    /// </summary>
    public static int[] DrawsFor(params Card[] cards) => DrawsFromDecks(Decks, cards);

    /// <summary>The draws that make a fresh shoe of <paramref name="decks"/> decks deal <paramref name="cards"/> in order.</summary>
    public static int[] DrawsFromDecks(int decks, params Card[] cards)
    {
        var left = Enumerable.Repeat(decks, Card.Count).ToArray();
        var draws = new int[cards.Length];
        for (var i = 0; i < cards.Length; i++)
        {
            draws[i] = left.Take(cards[i].Code).Sum();
            left[cards[i].Code]--;
        }

        return draws;
    }

    /// <summary>A card of <paramref name="rank"/> (suit hearts unless told).</summary>
    public static Card C(int rank, Suit suit = Suit.Heart) => Card.Of(rank, suit);

    public static Coup Coup(int[] player, int[] banker) =>
        new([.. player.Select(rank => C(rank))], [.. banker.Select(rank => C(rank))]);
}
