using System.Globalization;

namespace Games.Phom.Tests;

/// <summary>
/// Cards written the short way: a face (A, 2…10, J, Q, K) and a suit letter (s ♠, c ♣, d ♦, h ♥) — "As 2s 3s", "10h Kd".
/// </summary>
internal static class TestCards
{
    public static Card C(string text)
    {
        var suit = char.ToLowerInvariant(text[^1]) switch
        {
            's' => Suit.Spades,
            'c' => Suit.Clubs,
            'd' => Suit.Diamonds,
            'h' => Suit.Hearts,
            _ => throw new ArgumentException($"No suit in \"{text}\".", nameof(text)),
        };
        var face = text[..^1].ToUpperInvariant() switch
        {
            "A" => Card.AceFace,
            "J" => 11,
            "Q" => 12,
            "K" => Card.KingFace,
            var number => int.Parse(number, CultureInfo.InvariantCulture),
        };
        return Card.Of(face, suit);
    }

    public static CardSet S(string text) =>
        CardSet.Of([.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(C)]);

    /// <summary>
    /// A deal of chosen hands and the first cards of the stock; the rest of the stock is filled with cards nobody holds,
    /// lowest code first — so a test says only the cards it is about.
    /// </summary>
    public static Deal DealOf(int firstSeat, IReadOnlyDictionary<int, string> hands, string stockStart = "")
    {
        var seatHands = hands.Select(h => new SeatHand(h.Key, S(h.Value))).ToList();
        var used = seatHands.Aggregate(CardSet.Empty, (all, h) => all.Union(h.Hand));
        var stock = stockStart.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(C).ToList();
        used = stock.Aggregate(used, (all, card) => all.With(card));
        foreach (var filler in CardSet.FullDeck.Except(used))
        {
            if (stock.Count == Deal.StockSize(hands.Count))
            {
                break;
            }

            stock.Add(filler);
        }

        return new Deal(seatHands, firstSeat, stock);
    }

    /// <summary>Applies a move that must be taken, and gives the state after it.</summary>
    public static RoundState Do(this RoundState state, int seat, Move move)
    {
        var result = Round.Apply(state, seat, move);
        Assert.True(result.Accepted, $"seat {seat} {move} refused: {result.Refusal}");
        return result.State;
    }

    /// <summary>Applies a move that must be refused for this reason, and checks that nothing changed.</summary>
    public static void Refuses(this RoundState state, int seat, Move move, MoveRefusal why)
    {
        var result = Round.Apply(state, seat, move);
        Assert.Equal(why, result.Refusal);
        Assert.Same(state, result.State);
        Assert.Empty(result.Events);
    }
}
