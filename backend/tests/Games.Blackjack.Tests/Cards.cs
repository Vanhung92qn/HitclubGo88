namespace Games.Blackjack.Tests;

/// <summary>Cards by name, and a source that deals exactly them.</summary>
internal static class Cards
{
    public const long Alice = 1;
    public const long Bob = 2;
    public const long Carol = 3;

    /// <summary>A card of a rank (1 ace … 13 king), of suit 0 unless said.</summary>
    public static Card C(int rank, int suit = 0) => Card.Of(rank, suit);

    public static SeatBet Bet(int seat, long player, long bet = 1_000) => new(seat, player, bet);

    /// <summary>
    /// A deal stacked for one seat and the dealer: the seat's two cards and the dealer's, in the rules' deal order, then what the
    /// round draws next.
    /// </summary>
    public static Stacked Deal(Card first, Card second, Card up, Card hole, params Card[] then) =>
        new([first, up, second, hole, .. then]);
}

/// <summary>A source that makes the shoe deal the given cards, in order, as long as every draw of the round goes through it. Anything more fails the test.</summary>
internal sealed class Stacked(IReadOnlyList<Card> cards) : IRandomSource
{
    private readonly List<Card> _dealt = [];
    private int _next;

    public int Drawn => _next;

    public int NextBelow(int exclusiveMax)
    {
        if (_next >= cards.Count)
        {
            throw new InvalidOperationException("The round drew a card the test did not stack.");
        }

        var wanted = cards[_next++];
        var left = new int[Card.Count];
        Array.Fill(left, Shoe.Decks);
        foreach (var card in _dealt)
        {
            left[card.Code]--;
        }

        _dealt.Add(wanted);
        var pick = 0;
        for (var code = 0; code < wanted.Code; code++)
        {
            pick += left[code];
        }

        Assert.True(pick < exclusiveMax);
        return pick;
    }
}

/// <summary>A seeded source for the long runs: reproducible, never for money.</summary>
internal sealed class Seeded(int seed) : IRandomSource
{
    private readonly Random _random = new(seed);

    public int NextBelow(int exclusiveMax) => _random.Next(exclusiveMax);
}
