using static Games.Poker.Tests.TestCards;

namespace Games.Poker.Tests;

public sealed class DealTests
{
    [Fact]
    public void A_deal_draws_two_cards_a_seat_and_five_for_the_board_one_draw_each_from_what_is_left()
    {
        var source = new ScriptedShuffleSource(_ => 0);
        var deal = Deal.Shuffle([7, 2, 5], source);

        Assert.Equal([52, 51, 50, 49, 48, 47, 46, 45, 44, 43, 42], source.Bounds);
        Assert.Equal([2, 5, 7], deal.Seats);

        // Drawing 0 every time keeps the deck in order: the seats get 0-1, 2-3, 4-5 by ascending seat, the board 6 to 10.
        Assert.Equal([(0, 1), (2, 3), (4, 5)], deal.Holes.Select(h => (h.Hole.First.Code, h.Hole.Second.Code)));
        Assert.Equal([6, 7, 8, 9, 10], deal.Board.Select(c => c.Code));
    }

    [Fact]
    public void Every_card_of_a_deal_is_a_different_card()
    {
        for (var seed = 0; seed < 2_000; seed++)
        {
            var deal = Deal.Shuffle([.. Enumerable.Range(0, Deal.MaximumPlayers)], new SeededShuffleSource(seed));
            var cards = deal.Holes.SelectMany(h => h.Hole.Cards).Concat(deal.Board).ToArray();
            Assert.Equal((Deal.MaximumPlayers * Deal.HoleSize) + Deal.BoardSize, cards.Distinct().Count());
        }
    }

    [Fact]
    public void A_deal_refuses_too_few_or_too_many_seats_a_seat_twice_a_card_twice_or_a_short_board()
    {
        Assert.Throws<ArgumentException>(() => DealOf("2♣ 7♦ 9♥ J♠ 4♣", "A♠ A♦"));
        Assert.Throws<ArgumentException>(() => DealOf("2♣ 7♦ 9♥ J♠ 4♣", "A♠ A♦", "A♠ K♦"));
        Assert.Throws<ArgumentException>(() => DealOf("2♣ 7♦ 9♥ J♠", "A♠ A♦", "K♠ K♦"));
        Assert.Throws<ArgumentException>(() => new Deal([new SeatHole(1, Hole("A♠ A♦")), new SeatHole(1, Hole("K♠ K♦"))], Cs("2♣ 7♦ 9♥ J♠ 4♣")));
        Assert.Throws<ArgumentException>(() => DealOf("2♣ 7♦ 9♥ J♠ 2♣", "A♠ A♦", "K♠ K♦"));
    }

    [Fact]
    public void The_button_moves_to_the_next_seat_dealt_in_after_the_last_one_and_is_drawn_at_a_table_s_first_round()
    {
        var deal = Deal.Shuffle([1, 4, 6], new SeededShuffleSource(1));
        Assert.Equal(4, Deal.ChooseButton(deal, 1, new ScriptedShuffleSource(_ => throw new InvalidOperationException())));
        Assert.Equal(6, Deal.ChooseButton(deal, 5, new ScriptedShuffleSource(_ => throw new InvalidOperationException())));
        Assert.Equal(1, Deal.ChooseButton(deal, 6, new ScriptedShuffleSource(_ => throw new InvalidOperationException())));

        var drawn = new ScriptedShuffleSource(_ => 2);
        Assert.Equal(6, Deal.ChooseButton(deal, null, drawn));
        Assert.Equal([3], drawn.Bounds);
    }

    [Theory]
    [InlineData(0, 1, 2)]
    [InlineData(1, 2, 0)]
    [InlineData(2, 0, 1)]
    public void The_small_blind_sits_after_the_button_and_the_big_after_it(int button, int small, int big)
    {
        var setup = Setup(DealOf("2♣ 7♦ 9♥ J♠ 4♣", "A♠ A♦", "K♠ K♦", "Q♠ Q♦"), stake: 100, chips: 1_000, button);
        Assert.Equal((small, big), (setup.SmallBlindSeat, setup.BigBlindSeat));
    }

    [Fact]
    public void Two_seats_the_button_is_the_small_blind()
    {
        var setup = Setup(DealOf("2♣ 7♦ 9♥ J♠ 4♣", "A♠ A♦", "K♠ K♦"), stake: 100, chips: 1_000, button: 1);
        Assert.Equal((1, 0), (setup.SmallBlindSeat, setup.BigBlindSeat));
    }
}
