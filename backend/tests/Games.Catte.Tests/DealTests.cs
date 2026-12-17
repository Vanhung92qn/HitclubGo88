using static Games.Catte.Tests.TestCards;

namespace Games.Catte.Tests;

public sealed class DealTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(6)]
    public void A_shuffle_deals_six_distinct_cards_to_every_seat(int players)
    {
        for (var seed = 0; seed < 200; seed++)
        {
            var deal = RandomRounds.Dealt(players, seed);
            Assert.Equal(players, deal.Hands.Length);
            Assert.All(deal.Hands, hand => Assert.Equal(Deal.HandSize, hand.Hand.Count));
            Assert.Equal(players * Deal.HandSize, deal.Hands.Aggregate(CardSet.Empty, (all, hand) => all.Union(hand.Hand)).Count);
            Assert.Contains(deal.Hands, hand => hand.Seat == deal.FirstSeat);
        }
    }

    [Fact]
    public void The_last_winner_leads_when_it_is_dealt_in_and_a_seat_is_drawn_otherwise()
    {
        var source = new ScriptedShuffleSource(_ => 0);
        var deal = Deal.Shuffle([1, 3, 5], firstSeat: 3, source);
        Assert.Equal(3, deal.FirstSeat);
        Assert.Equal(51, source.Bounds.Count);

        source = new ScriptedShuffleSource(bound => bound == 3 ? 2 : 0);
        deal = Deal.Shuffle([1, 3, 5], firstSeat: 4, source);
        Assert.Equal(5, deal.FirstSeat);
        Assert.Equal(52, source.Bounds.Count);
        Assert.Equal(3, source.Bounds[^1]);
    }

    [Fact]
    public void A_source_that_answers_out_of_its_bound_deals_nothing()
    {
        Assert.Throws<InvalidOperationException>(() => Deal.Shuffle([0, 1], null, new ScriptedShuffleSource(bound => bound)));
        Assert.Throws<InvalidOperationException>(() => Deal.Shuffle([0, 1], null, new ScriptedShuffleSource(_ => -1)));
    }

    [Fact]
    public void A_deal_is_two_to_six_seats_of_six_cards_none_twice()
    {
        Assert.Throws<ArgumentException>(() => DealOf(0, new Dictionary<int, string> { [0] = "As 7s 9h 4d 8c 2c" }));
        Assert.Throws<ArgumentException>(() => DealOf(0, new Dictionary<int, string> { [0] = "As 7s 9h 4d 8c 2c", [1] = "As Ks Qs Js 10s 9s" }));
        Assert.Throws<ArgumentException>(() => DealOf(0, new Dictionary<int, string> { [0] = "As 7s 9h 4d 8c", [1] = "Ks Qs Js 10s 9s 8s" }));
        Assert.Throws<ArgumentException>(() => DealOf(2, new Dictionary<int, string> { [0] = "As 7s 9h 4d 8c 2c", [1] = "Ks Qs Js 10s 9s 8s" }));
        Assert.Throws<ArgumentException>(() => Deal.Shuffle([0, 1, 2, 3, 4, 5, 6], null, new SeededShuffleSource(1)));
    }

    [Fact]
    public void Every_card_of_the_deck_is_dealt_now_and_then()
    {
        var seen = CardSet.Empty;
        for (var seed = 0; seed < 100; seed++)
        {
            seen = RandomRounds.Dealt(6, seed).Hands.Aggregate(seen, (all, hand) => all.Union(hand.Hand));
        }

        Assert.Equal(Card.DeckSize, seen.Count);
    }
}
