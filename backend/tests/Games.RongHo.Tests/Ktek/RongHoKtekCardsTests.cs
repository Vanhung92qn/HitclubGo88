using Games.RongHo.Ktek;

namespace Games.RongHo.Tests.Ktek;

/// <summary>
/// The bundle numbers its cards suit-major with Cơ first: Config3919.js MAP_SKIN_CARD has 0 "Co_A", 13 "Ro_A", 26 "Ch_A",
/// 39 "Bi_A". Sending the family's rank-major number instead would draw the wrong card and say nothing about it, so the four
/// anchors are pinned here, and the whole map is pinned as a bijection.
/// </summary>
public sealed class RongHoKtekCardsTests
{
    [Theory]
    [InlineData(0, 1, Suit.Hearts)]
    [InlineData(12, 13, Suit.Hearts)]
    [InlineData(13, 1, Suit.Diamonds)]
    [InlineData(26, 1, Suit.Clubs)]
    [InlineData(39, 1, Suit.Spades)]
    [InlineData(51, 13, Suit.Spades)]
    public void The_bundles_card_numbers_are_the_ones_its_sprite_map_names(int code, int rank, Suit suit)
    {
        var card = new Card(rank, suit);
        Assert.Equal(code, RongHoKtekCards.Code(card));
        Assert.Equal(card, RongHoKtekCards.Of(code));
    }

    [Fact]
    public void Every_card_has_its_own_number_and_comes_back_the_same_card()
    {
        var codes = new HashSet<int>();
        for (var kind = 0; kind < Card.Kinds; kind++)
        {
            var card = Card.OfKind(kind);
            var code = RongHoKtekCards.Code(card);
            Assert.InRange(code, 0, Card.Kinds - 1);
            Assert.True(codes.Add(code));
            Assert.Equal(card, RongHoKtekCards.Of(code));
        }

        Assert.Equal(Card.Kinds, codes.Count);
    }

    /// <summary>🔴 It is NOT the family's number: not one of the 52 cards has the same number in both.</summary>
    [Fact]
    public void It_is_not_the_family_card_number()
    {
        var differing = Enumerable.Range(0, Card.Kinds).Count(kind => RongHoKtekCards.Code(Card.OfKind(kind)) != kind);
        Assert.Equal(Card.Kinds, differing);
    }

    [Fact]
    public void A_number_outside_the_deck_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RongHoKtekCards.Of(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => RongHoKtekCards.Of(Card.Kinds));
        Assert.Throws<ArgumentOutOfRangeException>(() => RongHoKtekCards.SuitIndex((Suit)4));
    }
}
