using System.Globalization;
using Games.Catte;
using Platform.GameHost.Tables;

namespace Platform.GameHost.Tests.Catte;

/// <summary>
/// Cards as a test writes them: a face (A, 2…10, J, Q, K) and a suit letter (s ♠, c ♣, d ♦, h ♥) — "As 2s 3s", "10h Kd". The wire's
/// codes are pinned elsewhere (Games.Catte.Tests); this notation only makes a round readable.
/// </summary>
internal static class CatteCards
{
    public static Card C(string text)
    {
        var suit = "scdh".IndexOf(text[^1], StringComparison.Ordinal);
        var face = text[..^1] switch
        {
            "A" => Card.AceFace,
            "J" => 11,
            "Q" => 12,
            "K" => Card.KingFace,
            var number => int.Parse(number, CultureInfo.InvariantCulture),
        };
        Assert.True(suit >= 0, $"'{text}' is not a card.");
        return Card.Of(face, (Suit)suit);
    }

    public static CardSet S(string text) => CardSet.Of([.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(C)]);

    /// <summary>A deal of chosen hands, <paramref name="firstSeat"/> to lead round 1.</summary>
    public static Deal DealOf(int firstSeat, IReadOnlyList<(int Seat, string Cards)> hands) =>
        new([.. hands.Select(hand => new SeatHand(hand.Seat, S(hand.Cards)))], firstSeat);
}

/// <summary>The frame's source of chance as a test fixes it: the same seed deals the same cards. Never for money.</summary>
internal sealed class SeededRandom(int seed) : IRandomSource
{
    private readonly Random _random = new(seed);

    public int NextBelow(int exclusiveUpperBound) => _random.Next(exclusiveUpperBound);
}

/// <summary>
/// The deals of Catte a test plans, one after the other: each the answers <c>Deal.Shuffle</c> draws to deal the hands it is given to
/// the seats dealt in, ascending — 51 for the deck, then, at a table's first round (no last winner), one for the seat that leads.
/// </summary>
internal sealed class PlannedCatteDeals : IRandomSource
{
    private readonly Queue<int> _draws = new();

    public int Left => _draws.Count;

    /// <param name="leader">Which of the seats dealt in leads round 1, by order; null when the table's last winner does (no draw).</param>
    public void Plan(string[] hands, int? leader = 0)
    {
        // The deck Shuffle must end on: six cards a seat, ascending; every other card after them.
        var deck = new List<Card>();
        foreach (var hand in hands)
        {
            var cards = CatteCards.S(hand);
            Assert.Equal(Deal.HandSize, cards.Count);
            deck.AddRange(cards);
        }

        deck.AddRange(CardSet.FullDeck.Except(CardSet.Of([.. deck])));
        Assert.Equal(Card.DeckSize, deck.Count);

        // Fisher–Yates backwards: from the last place down, the draw is where the card that must end there stands now.
        var shuffled = Enumerable.Range(0, Card.DeckSize).Select(code => new Card(code)).ToList();
        for (var last = Card.DeckSize - 1; last > 0; last--)
        {
            var chosen = shuffled.IndexOf(deck[last]);
            _draws.Enqueue(chosen);
            (shuffled[last], shuffled[chosen]) = (shuffled[chosen], shuffled[last]);
        }

        if (leader is { } first)
        {
            _draws.Enqueue(first);
        }
    }

    public int NextBelow(int exclusiveUpperBound)
    {
        var draw = _draws.Dequeue();
        Assert.InRange(draw, 0, exclusiveUpperBound - 1);
        return draw;
    }
}
