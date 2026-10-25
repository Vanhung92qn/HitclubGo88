using System.Globalization;

namespace Games.MauBinh.Tests;

/// <summary>Cards written the way a person reads them: "As", "Td", "7c", "2h" (T = ten), rows split by "|".</summary>
internal static class TestCards
{
    public static Card C(string text)
    {
        var rank = text[..^1] switch
        {
            "A" => 14,
            "K" => 13,
            "Q" => 12,
            "J" => 11,
            "T" => 10,
            var digits => int.Parse(digits, CultureInfo.InvariantCulture),
        };
        var suit = text[^1] switch
        {
            's' => Suit.Spades,
            'c' => Suit.Clubs,
            'd' => Suit.Diamonds,
            'h' => Suit.Hearts,
            _ => throw new ArgumentException($"Unknown suit in {text}."),
        };
        return Card.Of(rank, suit);
    }

    public static Card[] Row(string text) => [.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(C)];

    /// <summary>"back five | middle five | three", in wire order.</summary>
    public static Arrangement Hand(string text)
    {
        var rows = text.Split('|');
        if (rows.Length != 3)
        {
            throw new ArgumentException("A hand is three rows: back | middle | front.");
        }

        return Arrangement.Of([.. Row(rows[0]), .. Row(rows[1]), .. Row(rows[2])]);
    }

    public static SeatPlay Play(int seat, string hand, NaturalKind? natural = null) => new(seat, Hand(hand), natural);
}
