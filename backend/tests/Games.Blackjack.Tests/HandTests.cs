using static Games.Blackjack.Tests.Cards;

namespace Games.Blackjack.Tests;

/// <summary>What cards count, and what the client calls them.</summary>
public sealed class HandTests
{
    [Fact]
    public void Faces_count_their_face_and_ten_valued_cards_ten()
    {
        for (var rank = 2; rank <= 10; rank++)
        {
            Assert.Equal(rank, Hand.Points([C(rank)]));
        }

        Assert.Equal(10, Hand.Points([C(11)]));
        Assert.Equal(10, Hand.Points([C(12)]));
        Assert.Equal(10, Hand.Points([C(13)]));
    }

    [Theory]
    [InlineData(new[] { 1 }, 11)]
    [InlineData(new[] { 1, 1 }, 12)]
    [InlineData(new[] { 1, 13 }, 21)]
    [InlineData(new[] { 1, 6 }, 17)]
    [InlineData(new[] { 1, 6, 13 }, 17)]
    [InlineData(new[] { 1, 1, 9 }, 21)]
    [InlineData(new[] { 1, 1, 1, 9, 13 }, 22)]
    [InlineData(new[] { 13, 12, 2 }, 22)]
    public void An_ace_counts_eleven_until_that_busts_the_hand(int[] ranks, int points) =>
        Assert.Equal(points, Hand.Points(ranks.Select(rank => C(rank))));

    [Fact]
    public void Two_cards_of_21_are_a_blackjack_only_before_a_split()
    {
        Assert.True(Hand.IsBlackjack([C(1), C(13)]));
        Assert.True(Hand.IsBlackjack([C(10), C(1)]));
        Assert.False(Hand.IsBlackjack([C(1), C(13)], split: true));
        Assert.False(Hand.IsBlackjack([C(7), C(7), C(7)]));
    }

    [Fact]
    public void Any_two_ten_valued_cards_split_but_only_one_rank_is_a_pair()
    {
        Assert.True(Hand.CanSplit([C(10), C(13)]));
        Assert.False(Hand.IsPair([C(10), C(13)]));
        Assert.True(Hand.CanSplit([C(13), C(13, 3)]));
        Assert.True(Hand.IsPair([C(13), C(13, 3)]));
        Assert.True(Hand.CanSplit([C(1), C(1, 2)]));
        Assert.True(Hand.IsPair([C(9), C(9, 1)]));
        Assert.False(Hand.CanSplit([C(9), C(10)]));
        Assert.False(Hand.CanSplit([C(1), C(13)]));
        Assert.False(Hand.CanSplit([C(5), C(5), C(5)]));
    }

    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(3, 1, 3)]
    [InlineData(4, 2, 0)]
    [InlineData(36, 10, 0)]
    [InlineData(51, 13, 3)]
    public void A_code_is_what_the_client_decodes(int code, int rank, int suit)
    {
        Assert.Equal(rank, new Card(code).Rank);
        Assert.Equal(new Card(code), Card.Of(rank, suit));
    }

    [Fact]
    public void A_card_outside_the_deck_cannot_exist()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Card(52));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Card(-1));
    }
}
