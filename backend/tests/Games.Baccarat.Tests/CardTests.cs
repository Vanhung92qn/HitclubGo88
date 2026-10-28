namespace Games.Baccarat.Tests;

/// <summary>Card numbers as the Kim Tài client draws them (docs/HOP-DONG-BACCARAT.md §6), and what each card counts.</summary>
public sealed class CardTests
{
    [Theory]
    // The client's spine skins (3971_anim_nanbai.json): card_00 heart_a, card_12 heart_k, card_13 diamond_a, card_26 club_a,
    // card_39 spade_a, card_51 spade_k.
    [InlineData(0, 1, Suit.Heart)]
    [InlineData(12, 13, Suit.Heart)]
    [InlineData(13, 1, Suit.Diamond)]
    [InlineData(26, 1, Suit.Club)]
    [InlineData(39, 1, Suit.Spade)]
    [InlineData(51, 13, Suit.Spade)]
    public void A_cards_number_is_its_suit_times_13_plus_its_rank_less_one(int code, int rank, Suit suit)
    {
        var card = new Card(code);
        Assert.Equal(rank, card.Rank);
        Assert.Equal(suit, card.Suit);
        Assert.Equal(card, Card.Of(rank, suit));
    }

    [Fact]
    public void Every_number_is_one_card_and_the_back_is_none()
    {
        var all = Enumerable.Range(0, Card.Count).Select(code => new Card(code)).ToList();
        Assert.Equal(52, all.Select(card => (card.Rank, card.Suit)).Distinct().Count());
        Assert.Equal(Card.Count, Card.Back);
        Assert.Throws<ArgumentOutOfRangeException>(() => new Card(Card.Back));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Card(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Card.Of(0, Suit.Heart));
        Assert.Throws<ArgumentOutOfRangeException>(() => Card.Of(14, Suit.Heart));
        Assert.Throws<ArgumentOutOfRangeException>(() => Card.Of(1, (Suit)4));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(9, 9)]
    [InlineData(10, 0)]
    [InlineData(11, 0)]
    [InlineData(12, 0)]
    [InlineData(13, 0)]
    public void An_ace_counts_one_a_ten_or_face_card_nothing(int rank, int points)
    {
        Assert.All(Enum.GetValues<Suit>(), suit => Assert.Equal(points, Card.Of(rank, suit).Points));
    }

    [Fact]
    public void A_hand_drops_its_tens_as_the_rules_image_shows()
    {
        // The image's example: K + 3 + 6 = 19 → 9 points.
        Assert.Equal(9, ThirdCardRule.PointsOf([Card.Of(13, Suit.Club), Card.Of(3, Suit.Spade), Card.Of(6, Suit.Diamond)]));
        Assert.Equal(0, ThirdCardRule.PointsOf([Card.Of(5, Suit.Club), Card.Of(5, Suit.Spade)]));
    }
}
