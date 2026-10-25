using static Games.SamLoc.Tests.TestCards;
using static Games.SamLoc.Tests.TestRounds;

namespace Games.SamLoc.Tests;

public sealed class DealTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void A_shuffle_deals_ten_cards_to_each_seat_none_twice_and_asks_the_source_52_times(int players)
    {
        var source = new ScriptedShuffleSource(bound => bound / 2);
        int[] seats = [.. Enumerable.Range(0, players).Select(seat => seat * 2 + 1)];
        var deal = Deal.Shuffle(seats, source, previousWinner: null);

        Assert.Equal(seats, deal.Hands.Select(h => h.Seat));
        Assert.All(deal.Hands, hand => Assert.Equal(Deal.HandSize, hand.Hand.Count));
        Assert.Equal(players * Deal.HandSize, deal.Hands.Aggregate(CardSet.Empty, (all, h) => all.Union(h.Hand)).Count);

        // 51 for the cards (bounds 52 down to 2), then one for the seat that leads.
        Assert.Equal([.. Enumerable.Range(2, 51).Reverse(), players], source.Bounds);
        Assert.Equal(seats[players / 2], deal.FirstSeat);
    }

    [Fact]
    public void The_previous_winner_leads_when_it_is_dealt_in_and_the_draw_is_asked_for_all_the_same()
    {
        var source = new ScriptedShuffleSource(_ => 0);
        var deal = Deal.Shuffle([0, 2, 4], source, previousWinner: 4);
        Assert.Equal(4, deal.FirstSeat);
        Assert.Equal(52, source.Bounds.Count);

        // A winner that left the table: the draw decides.
        var again = Deal.Shuffle([0, 2, 4], new ScriptedShuffleSource(bound => bound == 3 ? 1 : 0), previousWinner: 3);
        Assert.Equal(2, again.FirstSeat);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(52)]
    public void A_source_that_answers_outside_its_bound_deals_nothing(int answer) =>
        Assert.Throws<InvalidOperationException>(() => Deal.Shuffle([0, 1], new ScriptedShuffleSource(_ => answer), previousWinner: null));

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    public void Two_to_five_seats_are_dealt(int players) =>
        Assert.Throws<ArgumentException>(() => Deal.Shuffle([.. Enumerable.Range(0, players)], new SeededShuffleSource(1), previousWinner: null));

    [Fact]
    public void A_deal_takes_ten_distinct_cards_a_seat_and_a_first_seat_of_its_own()
    {
        var hand = "3s 4s 5s 6s 7s 8s 9s 10s Js Qs";
        var other = "3h 4h 5h 6h 7h 8h 9h 10h Jh Qh";
        Assert.Throws<ArgumentException>(() => DealOf(0, hand, hand));
        Assert.Throws<ArgumentException>(() => DealOf(0, hand, "3h 4h"));
        Assert.Throws<ArgumentException>(() => DealOf(2, hand, other));
        Assert.Equal(1, DealOf(1, hand, other).FirstSeat);
        Assert.Equal(Cards(hand), DealOf(1, hand, other).Hands[0].Hand);
    }
}
