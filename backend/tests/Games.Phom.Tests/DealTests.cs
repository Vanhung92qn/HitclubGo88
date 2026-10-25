using static Games.Phom.Tests.TestCards;

namespace Games.Phom.Tests;

public sealed class DealTests
{
    private static readonly int[] SomeSeats = [7, 2, 5, 0];

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Nine_cards_a_seat_ten_for_the_first_and_a_stock_of_four_draws_a_seat_less_one(int players)
    {
        var seats = SomeSeats.Take(players).ToArray();
        var source = new ScriptedShuffleSource(bound => bound - 1);
        var deal = Deal.Shuffle(seats, firstSeat: null, source);

        Assert.Equal(seats.Order(), deal.Hands.Select(h => h.Seat));
        Assert.All(deal.Hands, h => Assert.Equal(h.Seat == deal.FirstSeat ? 10 : 9, h.Hand.Count));
        Assert.Equal((4 * players) - 1, deal.Stock.Length);
        var all = deal.Hands.Aggregate(CardSet.Of([.. deal.Stock]), (cards, h) => cards.Union(h.Hand));
        Assert.Equal((9 * players) + 1 + (4 * players) - 1, all.Count);

        // 51 answers for the shuffle, then the first seat is drawn among the seats.
        Assert.Equal([.. Enumerable.Range(2, 51).Reverse(), players], source.Bounds);
        Assert.Equal(seats.Max(), deal.FirstSeat);
    }

    [Fact]
    public void The_last_winner_plays_first_when_it_is_dealt_in()
    {
        var source = new ScriptedShuffleSource(_ => 0);
        Assert.Equal(5, Deal.Shuffle([2, 5], firstSeat: 5, source).FirstSeat);
        Assert.Equal(51, source.Bounds.Count);

        // Gone from the table: the first seat is drawn.
        Assert.Equal(2, Deal.Shuffle([2, 5], firstSeat: 3, new ScriptedShuffleSource(_ => 0)).FirstSeat);
    }

    [Fact]
    public void A_broken_source_or_a_wrong_deal_fails()
    {
        Assert.Throws<InvalidOperationException>(() => Deal.Shuffle([0, 1], null, new ScriptedShuffleSource(bound => bound)));
        Assert.Throws<ArgumentException>(() => Deal.Shuffle([0], null, new SeededShuffleSource(1)));
        Assert.Throws<ArgumentException>(() => Deal.Shuffle([0, 1, 2, 3, 4], null, new SeededShuffleSource(1)));

        var hands = new[] { new SeatHand(0, S("As 2s 3s 4s 5s 6s 7s 8s 9s 10s")), new SeatHand(1, S("Ac 2c 3c 4c 5c 6c 7c 8c 9c")) };
        var stock = S("Ad 2d 3d 4d 5d 6d 7d").ToArray();
        Assert.Equal(0, new Deal(hands, 0, stock).FirstSeat);
        Assert.Throws<ArgumentException>(() => new Deal(hands, 1, stock));
        Assert.Throws<ArgumentException>(() => new Deal(hands, 0, stock[..6]));
        Assert.Throws<ArgumentException>(() => new Deal(hands, 0, [.. stock[..6], C("As")]));
        Assert.True(new CryptoShuffleSource().NextBelow(52) is >= 0 and < 52);
    }
}
