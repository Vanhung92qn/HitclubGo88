using static Games.TienLen.Tests.TestCards;

namespace Games.TienLen.Tests;

/// <summary>A set of cards is an immutable value that hands its cards out weakest first.</summary>
public sealed class CardSetTests
{
    [Fact]
    public void Cards_come_out_weakest_first_whatever_order_they_went_in()
    {
        var set = Cards("2h 3c Ks 3s As 10d");

        Assert.Equal([CardOf("3s"), CardOf("3c"), CardOf("10d"), CardOf("Ks"), CardOf("As"), CardOf("2h")], set.ToList());
        Assert.Equal(6, set.Count);
        Assert.Equal(CardOf("3s"), set.Lowest);
        Assert.Equal(CardOf("2h"), set.Highest);
        Assert.Equal(3, set.LowestRank);
        Assert.Equal(15, set.HighestRank);
        Assert.Equal((10, 14), (Cards("10d Ks As").LowestRank, Cards("10d Ks As").HighestRank));
        Assert.Equal("3♠ 3♣ 10♦ K♠ A♠ 2♥", set.ToString());
    }

    [Fact]
    public void Two_sets_of_the_same_cards_are_equal()
    {
        Assert.Equal(Cards("3s 4s 5s"), Cards("5s 3s 4s"));
        Assert.NotEqual(Cards("3s 4s 5s"), Cards("3s 4s 5c"));
        Assert.Equal(CardSet.Empty, Cards(string.Empty));
        Assert.True(CardSet.Empty.IsEmpty);
        Assert.False(Cards("3s").IsEmpty);
    }

    [Fact]
    public void The_same_card_twice_is_refused() =>
        Assert.Throws<ArgumentException>(() => CardSet.Of(CardOf("7d"), CardOf("7d")));

    [Fact]
    public void An_empty_set_has_no_lowest_and_no_highest_card()
    {
        Assert.Throws<InvalidOperationException>(() => CardSet.Empty.Lowest);
        Assert.Throws<InvalidOperationException>(() => CardSet.Empty.Highest);
        Assert.Throws<InvalidOperationException>(() => CardSet.Empty.LowestRank);
        Assert.Throws<InvalidOperationException>(() => CardSet.Empty.HighestRank);
    }

    [Fact]
    public void Union_intersection_and_difference_give_new_sets_and_leave_the_old_ones()
    {
        var hand = Cards("3s 4s 5s 6s");
        var play = Cards("4s 5s");

        Assert.Equal(Cards("3s 6s"), hand.Except(play));
        Assert.Equal(Cards("3s 4s 5s 6s 7s"), hand.Union(Cards("6s 7s")));
        Assert.Equal(Cards("6s"), hand.Intersect(Cards("6s 7s")));
        Assert.Equal(Cards("3s 4s 5s 6s"), hand);
        Assert.True(hand.ContainsAll(play));
        Assert.False(play.ContainsAll(hand));
        Assert.True(hand.ContainsAll(CardSet.Empty));
        Assert.True(hand.Contains(CardOf("6s")));
        Assert.False(hand.Contains(CardOf("6c")));
        Assert.True(hand.Overlaps(Cards("6s 7s")));
        Assert.False(hand.Overlaps(Cards("7s 8s")));
    }

    [Fact]
    public void A_rank_is_counted_and_taken_whole()
    {
        var hand = Cards("3s 3h 9c 2s 2c 2d 2h");

        Assert.Equal(2, hand.CountOfRank(3));
        Assert.Equal(0, hand.CountOfRank(4));
        Assert.Equal(1, hand.CountOfRank(9));
        Assert.Equal(4, hand.CountOfRank(15));
        Assert.Equal(Cards("Ks Kc Kd Kh"), CardSet.AllOfRank(13));
        Assert.Throws<ArgumentOutOfRangeException>(() => hand.CountOfRank(2));
        Assert.Throws<ArgumentOutOfRangeException>(() => CardSet.AllOfRank(16));
    }

    [Fact]
    public void The_full_deck_is_the_52_cards()
    {
        Assert.Equal(52, CardSet.FullDeck.Count);
        Assert.Equal(Enumerable.Range(0, 52), CardSet.FullDeck.Select(c => c.Code).Order());
        Assert.Equal(CardSet.Empty, CardSet.FullDeck.Except(CardSet.FullDeck));
    }
}
