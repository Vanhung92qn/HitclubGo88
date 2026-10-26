using System.Globalization;
using Games.Phom;
using Platform.GameHost.Tables;

namespace Platform.GameHost.Tests.Phom;

/// <summary>
/// Cards as a test writes them: a face (A, 2…10, J, Q, K) and a suit letter (s ♠, c ♣, d ♦, h ♥) — "As 2s 3s", "10h Kd".
/// The wire's codes are pinned elsewhere (Games.Phom.Tests.MeldTests); this notation only makes a round readable.
/// </summary>
internal static class PhomCards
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

    /// <summary>
    /// A deal of chosen hands and the first cards of the stock; the rest of the stock is filled with cards nobody holds,
    /// lowest code first.
    /// </summary>
    public static Deal DealOf(int firstSeat, IReadOnlyList<(int Seat, string Cards)> hands, string stockStart = "")
    {
        var seatHands = hands.Select(hand => new SeatHand(hand.Seat, S(hand.Cards))).ToList();
        var used = seatHands.Aggregate(CardSet.Empty, (all, hand) => all.Union(hand.Hand));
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
}

/// <summary>The frame's source of chance as a test fixes it: the same seed deals the same cards. Never for money.</summary>
internal sealed class SeededRandom(int seed) : IRandomSource
{
    private readonly Random _random = new(seed);

    public int NextBelow(int exclusiveUpperBound) => _random.Next(exclusiveUpperBound);
}
