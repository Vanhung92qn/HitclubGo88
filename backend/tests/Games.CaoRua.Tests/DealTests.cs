using static Games.CaoRua.Tests.TestCards;

namespace Games.CaoRua.Tests;

/// <summary>The deal (HOP-DONG-CAO-RUA.md §4.1): three cards a seat by ascending seat, the rest the stock, every card once.</summary>
public sealed class DealTests
{
    [Fact]
    public void A_shuffle_draws_51_choices_and_deals_three_cards_a_seat_by_ascending_seat_the_rest_the_stock()
    {
        var source = new ScriptedShuffleSource(bound => bound / 3);
        var deal = Deal.Shuffle([7, 2, 5], source);

        Assert.Equal(Enumerable.Range(2, 51).Reverse(), source.Bounds);
        Assert.Equal([2, 5, 7], deal.Hands.Select(hand => hand.Seat));
        Assert.All(deal.Hands, hand => Assert.Equal(Deal.HandSize, hand.Cards.Length));
        Assert.Equal(Card.DeckSize - 9, deal.Stock.Length);
        Assert.Equal(Card.DeckSize, deal.Hands.SelectMany(hand => hand.Cards).Concat(deal.Stock).Select(card => card.Code).Distinct().Count());

        // The deck the same choices give, dealt in order: cards 0-2 to seat 2, 3-5 to seat 5, 6-8 to seat 7, the rest the stock.
        var again = Deal.Shuffle([5, 7, 2], new ScriptedShuffleSource(bound => bound / 3));
        var deck = again.Hands.SelectMany(hand => hand.Cards).Concat(again.Stock).ToArray();
        Assert.Equal(deck[..3], deal.HandOf(2));
        Assert.Equal(deck[3..6], deal.HandOf(5));
        Assert.Equal(deck[6..9], deal.HandOf(7));
        Assert.Equal(deck[9..], deal.Stock);
    }

    [Fact]
    public void The_cryptographic_source_deals_nine_seats_the_whole_deck_once()
    {
        var deal = Deal.Shuffle(Enumerable.Range(0, 9).ToArray(), new CryptoShuffleSource());
        Assert.Equal(9, deal.Hands.Length);
        Assert.Equal(25, deal.Stock.Length);
        Assert.Equal(Card.DeckSize, deal.Hands.SelectMany(hand => hand.Cards).Concat(deal.Stock).Distinct().Count());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(52)]
    public void A_shuffle_source_that_answers_outside_its_bound_deals_nothing(int answer)
    {
        Assert.Throws<InvalidOperationException>(() => Deal.Shuffle([0, 1], new ScriptedShuffleSource(_ => answer)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    public void A_round_has_two_to_nine_seats(int seats)
    {
        Assert.Throws<ArgumentException>(() => Deal.Shuffle(Enumerable.Range(0, seats).ToArray(), new SeededShuffleSource(1)));
    }

    [Fact]
    public void A_deal_is_every_card_once_three_a_seat_each_seat_once()
    {
        var rest = (string used) => Enumerable.Range(0, Card.DeckSize).Select(code => new Card(code)).Except(H(used));

        // Valid.
        _ = new Deal([new SeatHand(0, H("As 2s 3s")), new SeatHand(4, H("4s 5s 6s"))], rest("As 2s 3s 4s 5s 6s"));

        // A card twice, a hand of two, a seat twice, a card missing.
        Assert.Throws<ArgumentException>(() => new Deal([new SeatHand(0, H("As 2s 3s")), new SeatHand(4, H("As 5s 6s"))], rest("As 2s 3s 5s 6s")));
        Assert.Throws<ArgumentException>(() => new Deal([new SeatHand(0, H("As 2s")), new SeatHand(4, H("4s 5s 6s"))], rest("As 2s 4s 5s 6s")));
        Assert.Throws<ArgumentException>(() => new Deal([new SeatHand(4, H("As 2s 3s")), new SeatHand(4, H("4s 5s 6s"))], rest("As 2s 3s 4s 5s 6s")));
        Assert.Throws<ArgumentException>(() => new Deal([new SeatHand(0, H("As 2s 3s")), new SeatHand(4, H("4s 5s 6s"))], rest("As 2s 3s 4s 5s 6s 7s")));
    }

    [Fact]
    public void A_deal_of_chosen_hands_keeps_them_and_shuffles_the_rest_into_the_stock()
    {
        var deal = Deal.WithHands([new SeatHand(3, H("Jh Qh Kh")), new SeatHand(1, H("9s 9c 9d"))], new SeededShuffleSource(7));
        Assert.Equal(H("9s 9c 9d"), deal.HandOf(1));
        Assert.Equal(H("Jh Qh Kh"), deal.HandOf(3));
        Assert.Equal(46, deal.Stock.Length);
        Assert.DoesNotContain(deal.Stock, card => H("Jh Qh Kh 9s 9c 9d").Contains(card));
    }

    [Fact]
    public void A_deal_around_a_chosen_hand_draws_50_choices_and_deals_the_rest_as_a_shuffle_does()
    {
        var source = new ScriptedShuffleSource(bound => bound / 3);
        var deal = Deal.Around([7, 2, 5], new SeatHand(5, H("Jh Qh Kh")), source);

        // Two choices order the chosen hand, 48 shuffle the 49 cards left.
        Assert.Equal([3, 2, .. Enumerable.Range(2, 48).Reverse()], source.Bounds);
        Assert.Equal([2, 5, 7], deal.Hands.Select(hand => hand.Seat));
        Assert.Equal(H("Jh Qh Kh").Select(card => card.Code).Order(), deal.HandOf(5).Select(card => card.Code).Order());
        Assert.Equal(Card.DeckSize - 9, deal.Stock.Length);

        // The rest dealt in the deal's order: seat 2 takes its first three cards, seat 7 the next three, the stock the others.
        var rest = deal.HandOf(2).Concat(deal.HandOf(7)).Concat(deal.Stock).ToArray();
        Assert.Equal(Enumerable.Range(0, Card.DeckSize).Except(H("Jh Qh Kh").Select(card => card.Code)), rest.Select(card => card.Code).Order());
        var again = Deal.Around([2, 5, 7], new SeatHand(5, H("Jh Qh Kh")), new ScriptedShuffleSource(bound => bound / 3));
        Assert.Equal(rest, again.HandOf(2).Concat(again.HandOf(7)).Concat(again.Stock));
    }

    [Fact]
    public void Deals_around_a_chosen_hand_keep_it_at_its_seat_and_spread_every_other_card_everywhere()
    {
        var random = new Random(20261217);
        var orders = new HashSet<string>();
        var dealt = new HashSet<(int Seat, int Code)>();
        for (var seed = 1; seed <= 3_000; seed++)
        {
            var seats = Enumerable.Range(0, 9).OrderBy(_ => random.Next()).Take(random.Next(2, 10)).ToArray();
            var chosen = seats[random.Next(seats.Length)];
            var deal = Deal.Around(seats, new SeatHand(chosen, H("Jh Qh Kh")), new SeededShuffleSource(seed));

            Assert.Equal(seats.Order(), deal.Hands.Select(hand => hand.Seat));
            Assert.Equal(H("Jh Qh Kh").Select(card => card.Code).Order(), deal.HandOf(chosen).Select(card => card.Code).Order());
            Assert.Equal(Enumerable.Range(0, Card.DeckSize), deal.Hands.SelectMany(hand => hand.Cards).Concat(deal.Stock).Select(card => card.Code).Order());
            orders.Add(string.Join(' ', deal.HandOf(chosen)));
            foreach (var hand in deal.Hands.Where(hand => hand.Seat != chosen))
            {
                dealt.UnionWith(hand.Cards.Select(card => (hand.Seat, card.Code)));
            }
        }

        // The chosen hand in each of its six orders; every card left, at every seat.
        Assert.Equal(6, orders.Count);
        Assert.Equal(9 * (Card.DeckSize - 3), dealt.Count);
    }

    [Fact]
    public void A_deal_around_a_hand_that_is_no_hand_of_the_round_deals_nothing()
    {
        Assert.Throws<ArgumentException>(() => Deal.Around([0, 1], new SeatHand(4, H("Jh Qh Kh")), new SeededShuffleSource(1)));
        Assert.Throws<ArgumentException>(() => Deal.Around([0, 1], new SeatHand(1, H("Jh Qh")), new SeededShuffleSource(1)));
        Assert.Throws<ArgumentException>(() => Deal.Around([0, 1], new SeatHand(1, H("Jh Jh Kh")), new SeededShuffleSource(1)));
        Assert.Throws<ArgumentException>(() => Deal.Around([0, 1, 1], new SeatHand(0, H("Jh Qh Kh")), new SeededShuffleSource(1)));
        Assert.Throws<ArgumentException>(() => Deal.Around([1], new SeatHand(1, H("Jh Qh Kh")), new SeededShuffleSource(1)));
        Assert.Throws<ArgumentException>(() => Deal.Around([.. Enumerable.Range(0, 10)], new SeatHand(1, H("Jh Qh Kh")), new SeededShuffleSource(1)));
        Assert.Throws<InvalidOperationException>(() => Deal.Around([0, 1], new SeatHand(1, H("Jh Qh Kh")), new ScriptedShuffleSource(_ => 52)));
    }
}
