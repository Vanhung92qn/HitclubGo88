using System.Collections.Immutable;
using System.Globalization;
using Games.CaoRua;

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
