namespace Games.TienLen.Tests;

/// <summary>
/// Cards as the tests write them: a rank (3…10, J, Q, K, A, 2) and a suit letter (s ♠, c ♣, d ♦, h ♥), separated by
/// spaces — "3s 10h Jd 2c". The wire encoding itself is pinned by <see cref="CardTests"/> against the client's own table
/// of codes; this notation only makes the other tests readable.
/// </summary>
internal static class TestCards
{
    private static readonly string[] Ranks = ["3", "4", "5", "6", "7", "8", "9", "10", "J", "Q", "K", "A", "2"];

    public static Card CardOf(string text)
    {
        var rank = Array.IndexOf(Ranks, text[..^1]);
        var suit = "scdh".IndexOf(text[^1], StringComparison.Ordinal);
        Assert.True(rank >= 0 && suit >= 0, $"'{text}' is not a card.");
        return Card.Of(Card.LowestRank + rank, (Suit)suit);
    }

    public static CardSet Cards(string text) =>
        CardSet.Of([.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(CardOf)]);

    /// <summary>The cards in this notation, the weakest first: what <see cref="Cards"/> reads back.</summary>
    public static string Text(CardSet cards) =>
        string.Join(' ', cards.Select(card => $"{Ranks[card.Rank - Card.LowestRank]}{"scdh"[(int)card.Suit]}"));

    /// <summary>The codes a client would send for these cards, in the order written.</summary>
    public static int[] Codes(string text) =>
        [.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(t => CardOf(t).Code)];

    public static Combination Combo(string text) =>
        Combination.Classify(Cards(text)) ?? throw new Xunit.Sdk.XunitException($"'{text}' is not a combination.");
}
