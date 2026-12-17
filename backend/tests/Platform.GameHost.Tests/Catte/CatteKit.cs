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
