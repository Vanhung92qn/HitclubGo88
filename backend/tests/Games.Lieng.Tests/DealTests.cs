using static Games.Lieng.Tests.TestCards;

namespace Games.Lieng.Tests;

public sealed class DealTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(9)]
    public void Each_seat_gets_three_cards_nobody_else_holds(int players)
    {
        var seats = Enumerable.Range(0, players).Select(i => (i * 3) + 1).ToArray();

        var deal = Deal.Shuffle(seats, new SeededShuffleSource(players));

        Assert.Equal(seats, deal.Seats);
        Assert.All(deal.Hands, h => Assert.Equal(Hand.Size, h.Hand.Cards.Length));
        Assert.Equal(players * Hand.Size, deal.Hands.SelectMany(h => h.Hand.Cards).Distinct().Count());
    }

    [Fact]
    public void The_shuffle_draws_once_for_each_card_dealt_from_what_is_left_of_the_deck()
    {
        var source = new ScriptedShuffleSource(_ => 0);

        var deal = Deal.Shuffle([4, 0], source);

        Assert.Equal(Enumerable.Range(0, 6).Select(i => Card.DeckSize - i), source.Bounds);

        // Every draw 0: the deck as it lies, seat 0 first.
        Assert.Equal([0, 1, 2], deal.HandOf(0).Cards.Select(c => c.Code));
        Assert.Equal([3, 4, 5], deal.HandOf(4).Cards.Select(c => c.Code));
    }

    [Fact]
    public void The_same_seed_deals_the_same_cards()
    {
        var first = Deal.Shuffle([0, 1, 2], new SeededShuffleSource(7));
        var again = Deal.Shuffle([0, 1, 2], new SeededShuffleSource(7));

        Assert.Equal(first.Hands.SelectMany(h => h.Hand.Cards), again.Hands.SelectMany(h => h.Hand.Cards));
    }

    [Fact]
    public void The_seat_after_the_previous_winner_bets_first_and_a_drawn_one_at_a_tables_first_round()
    {
        var deal = new Deal([new SeatHand(0, H("A♠ 2♠ 3♠")), new SeatHand(2, H("4♠ 5♠ 6♠")), new SeatHand(5, H("7♠ 8♠ 9♠"))]);
        var never = new ScriptedShuffleSource(_ => throw new Xunit.Sdk.XunitException("drawn although the winner is known"));

        Assert.Equal(5, Deal.ChooseFirstSeat(deal, previousWinnerSeat: 2, never));
        Assert.Equal(2, Deal.ChooseFirstSeat(deal, previousWinnerSeat: 1, never));     // the winner left: the seat after theirs
        Assert.Equal(0, Deal.ChooseFirstSeat(deal, previousWinnerSeat: 5, never));     // around the table
        Assert.Equal(0, Deal.ChooseFirstSeat(deal, previousWinnerSeat: 8, never));

        var drawn = new ScriptedShuffleSource(_ => 1);
        Assert.Equal(2, Deal.ChooseFirstSeat(deal, previousWinnerSeat: null, drawn));
        Assert.Equal([3], drawn.Bounds);
    }

    [Fact]
    public void A_deal_is_two_to_nine_seats_each_once_and_no_card_twice()
    {
        Assert.Throws<ArgumentException>(() => DealOf("A♠ 2♠ 3♠"));
        Assert.Throws<ArgumentException>(() => DealOf("A♠ 2♠ 3♠", "A♠ 5♠ 6♠"));
        Assert.Throws<ArgumentException>(() => new Deal([new SeatHand(1, H("A♠ 2♠ 3♠")), new SeatHand(1, H("4♠ 5♠ 6♠"))]));
        Assert.Throws<ArgumentException>(() => new Deal([new SeatHand(-1, H("A♠ 2♠ 3♠")), new SeatHand(1, H("4♠ 5♠ 6♠"))]));
        Assert.Throws<ArgumentException>(() => Deal.Shuffle(Enumerable.Range(0, 10).ToArray(), new SeededShuffleSource(1)));
    }
}
