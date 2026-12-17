using System.Collections.Immutable;
using System.Globalization;
using Games.CaoRua;
using Platform.GameHost.Tables;

namespace Platform.GameHost.Tests.CaoRua;

/// <summary>
/// Cards as a test writes them: a face (A, 2…10, J, Q, K) and a suit letter (s ♠, c ♣, d ♦, h ♥) — "As 2s 3s", "10h Kd". The wire's
/// codes are pinned elsewhere (Games.CaoRua.Tests); this notation only makes a round readable.
/// </summary>
internal static class CaoRuaCards
{
    public static Card C(string text)
    {
        var suit = "scdh".IndexOf(text[^1], StringComparison.Ordinal);
        var face = text[..^1] switch
        {
            "A" => Card.AceFace,
            "J" => Card.JackFace,
            "Q" => Card.QueenFace,
            "K" => Card.KingFace,
            var number => int.Parse(number, CultureInfo.InvariantCulture),
        };
        Assert.True(suit >= 0, $"'{text}' is not a card.");
        return Card.Of(face, (Suit)suit);
    }

    public static ImmutableArray<Card> H(string text) => [.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(C)];

    public static int[] Codes(string text) => [.. H(text).Select(card => card.Code)];

    /// <summary>
    /// A deal of chosen hands, by ascending seat; the stock starts with <paramref name="stockFirst"/>, in that order — the cards a tie
    /// draws first — and goes on with every other card by ascending code.
    /// </summary>
    public static Deal DealOf(IReadOnlyList<(int Seat, string Cards)> hands, string stockFirst = "")
    {
        var seats = hands.Select(hand => new SeatHand(hand.Seat, H(hand.Cards))).ToArray();
        var first = H(stockFirst);
        var used = seats.SelectMany(seat => seat.Cards).Concat(first).Select(card => card.Code).ToHashSet();
        return new Deal(seats, first.Concat(Enumerable.Range(0, Card.DeckSize).Where(code => !used.Contains(code)).Select(code => new Card(code))));
    }
}

/// <summary>
/// The deals of Cào Rùa a test plans, drawn by the host's own code: the draws <c>Deal.Shuffle</c> asks for a deal of chosen hands
/// (<see cref="Plan"/>, 51), or those <c>Deal.Around</c> asks for when the admin's J♥ Q♥ K♥ is built for its seat
/// (<see cref="PlanAround"/>, 2 + 48). A number nobody planned throws.
/// </summary>
internal sealed class PlannedCaoRuaDeals : IRandomSource
{
    private readonly Queue<int> _draws = new();

    public int Left => _draws.Count;

    /// <summary>A deal of these hands, by ascending seat; the stock starts with <paramref name="stockFirst"/>, the rest by ascending code.</summary>
    public void Plan(string[] hands, string stockFirst = "") =>
        Enqueue([.. Enumerable.Range(0, Card.DeckSize)], [.. hands.SelectMany(Hand), .. CaoRuaCards.Codes(stockFirst)]);

    /// <summary>
    /// The deal the frame BUILDS for a set J♥ Q♥ K♥ (<c>CaoRuaGame.DrawHolding</c>): the three cards in the order
    /// <paramref name="chosen"/> writes them; then the hands of the other seats by ascending seat, the stock starting with
    /// <paramref name="stockFirst"/>, the rest by ascending code.
    /// </summary>
    public void PlanAround(string chosen, string[] others, string stockFirst = "")
    {
        var own = CaoRuaCards.Codes(chosen);
        Enqueue([.. RoundOutcome.JqkHeartsCodes], own);
        Enqueue([.. Enumerable.Range(0, Card.DeckSize).Except(own)], [.. others.SelectMany(Hand), .. CaoRuaCards.Codes(stockFirst)]);
    }

    public int NextBelow(int exclusiveUpperBound)
    {
        var draw = _draws.Dequeue();
        Assert.InRange(draw, 0, exclusiveUpperBound - 1);
        return draw;
    }

    private static int[] Hand(string hand)
    {
        var codes = CaoRuaCards.Codes(hand);
        Assert.Equal(Deal.HandSize, codes.Length);
        return codes;
    }

    // Fisher–Yates backwards, as Deal.Mix draws: from the last place down, the draw is where the card that must end there stands
    // now. The cards are those of the mix, in the order it starts from; what the plan leaves out follows by ascending code.
    private void Enqueue(List<int> cards, int[] first)
    {
        var target = first.Concat(cards.Order().Except(first)).ToList();
        Assert.Equal(cards.Order(), target.Order());
        for (var last = cards.Count - 1; last > 0; last--)
        {
            var chosen = cards.IndexOf(target[last]);
            _draws.Enqueue(chosen);
            (cards[last], cards[chosen]) = (cards[chosen], cards[last]);
        }
    }
}
