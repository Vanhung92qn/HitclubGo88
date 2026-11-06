using Games.Poker;
using Platform.Protocol.Poker.Aof;

namespace Platform.GameHost.Tests.Poker;

/// <summary>
/// The card code and the strength the client draws (docs/HOP-DONG-POKER-AOF.md §2): its index is suit × 13 + (face − 1) with ♥ 0 · ♦ 1 ·
/// ♣ 2 · ♠ 3 (its images card/0.png … card/51.png), not the family's (face − 1) × 4 + suit.
/// </summary>
public sealed class PokerAofWireTests
{
    [Theory]
    [InlineData(1, Suit.Hearts, 0)]
    [InlineData(2, Suit.Hearts, 1)]
    [InlineData(13, Suit.Hearts, 12)]
    [InlineData(1, Suit.Diamonds, 13)]
    [InlineData(13, Suit.Diamonds, 25)]
    [InlineData(1, Suit.Clubs, 26)]
    [InlineData(13, Suit.Clubs, 38)]
    [InlineData(1, Suit.Spades, 39)]
    [InlineData(13, Suit.Spades, 51)]
    public void A_card_is_the_index_of_its_image(int face, Suit suit, int image)
    {
        Assert.Equal(image, PokerAofWire.WireCard(Card.Of(face, suit).Code));
        Assert.Equal(Card.Of(face, suit).Code, PokerAofWire.FamilyCard(image));
    }

    [Fact]
    public void Every_card_goes_to_one_image_and_back()
    {
        var images = Enumerable.Range(0, Card.DeckSize).Select(PokerAofWire.WireCard).ToArray();

        Assert.Equal(Enumerable.Range(0, Card.DeckSize), images.Order());
        Assert.All(Enumerable.Range(0, Card.DeckSize), code => Assert.Equal(code, PokerAofWire.FamilyCard(PokerAofWire.WireCard(code))));
    }

    [Theory]
    [InlineData(HandCategory.HighCard, 2)]
    [InlineData(HandCategory.Pair, 3)]
    [InlineData(HandCategory.TwoPair, 4)]
    [InlineData(HandCategory.Triple, 5)]
    [InlineData(HandCategory.Straight, 6)]
    [InlineData(HandCategory.Flush, 7)]
    [InlineData(HandCategory.FullHouse, 8)]
    [InlineData(HandCategory.FourOfAKind, 9)]
    [InlineData(HandCategory.StraightFlush, 10)]
    [InlineData(HandCategory.RoyalFlush, 11)]
    public void A_hand_category_is_the_clients_strength(HandCategory category, int strength) =>
        Assert.Equal(strength, PokerAofWire.Strength((int)category));

    [Fact]
    public void Ids_and_groups_read_back()
    {
        Assert.Equal("7985000012", PokerAofWire.TableId(12));
        Assert.True(PokerAofWire.TryParseTableId("7985000012", out var table));
        Assert.Equal(12, table);
        Assert.False(PokerAofWire.TryParseTableId("3966000012", out _));
        Assert.True(PokerAofWire.TryParseGroupId("48", out var capacity, out var level));
        Assert.Equal((4, 8), (capacity, level));
        Assert.False(PokerAofWire.TryParseGroupId("38", out _, out _));
    }
}
