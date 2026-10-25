using static Games.TienLen.Tests.TestCards;

namespace Games.TienLen.Tests;

/// <summary>
/// The deal: "Bài Tiến Lên Miền Nam sử dụng bộ bài tú lơ khơ gồm 52 lá bài", "mỗi người chơi được chia 13 lá bài", "Lượt
/// đi trước sẽ là ngẫu nhiên kể cả khi bạn vừa thắng ván bài trước đó", "Số lượng người chơi tối đa là 4 người, tối thiểu
/// 2 người" — and the source money draws from.
/// </summary>
public sealed class DealTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Every_seat_gets_thirteen_cards_and_no_card_is_dealt_twice(int players)
    {
        var seats = Enumerable.Range(0, players).ToArray();

        var deal = Deal.Shuffle(seats, new SeededShuffleSource(players));

        Assert.Equal(seats, deal.Hands.Select(h => h.Seat));
        Assert.All(deal.Hands, h => Assert.Equal(13, h.Hand.Count));
        Assert.Equal(13 * players, deal.Hands.Aggregate(CardSet.Empty, (all, h) => all.Union(h.Hand)).Count);
        Assert.Contains(deal.FirstSeat, seats);
    }

    /// <summary>
    /// The shuffle is Fisher–Yates from the last card down, on the deck in code order: with a source that always answers
    /// "the last one" every card stays where it is, so the lowest seat gets codes 0–12 (A♠…A♥, 2♠…2♥, 3♠…3♥, 4♠) and the
    /// next one codes 13–25. The 52nd answer picks the first seat.
    /// </summary>
    [Fact]
    public void A_source_that_always_answers_the_last_position_leaves_the_deck_in_code_order()
    {
        var source = new ScriptedShuffleSource(bound => bound - 1);

        var deal = Deal.Shuffle([5, 2], source);

        Assert.Equal(Enumerable.Range(0, 13), deal.Hands[0].Hand.Select(c => c.Code).Order());
        Assert.Equal(Enumerable.Range(13, 13), deal.Hands[1].Hand.Select(c => c.Code).Order());
        Assert.Equal((2, 5), (deal.Hands[0].Seat, deal.Hands[1].Seat));
        // 51 swaps with bounds 52 down to 2, then one draw among the two seats: its answer, 1, is the higher seat.
        Assert.Equal([.. Enumerable.Range(2, 51).Reverse(), 2], source.Bounds);
        Assert.Equal(5, deal.FirstSeat);
    }

    /// <summary>
    /// With a source that always answers 0, each step swaps the first card to the end of what is left: position 51 gets
    /// code 0, and every later step moves the card that was just swapped in, so the deck ends as 1, 2, …, 51, 0.
    /// </summary>
    [Fact]
    public void A_source_that_always_answers_zero_rotates_the_deck_by_one()
    {
        var deal = Deal.Shuffle([0, 1, 2, 3], new ScriptedShuffleSource(_ => 0));

        Assert.Equal(Enumerable.Range(1, 13), deal.Hands[0].Hand.Select(c => c.Code).Order());
        Assert.Equal(Enumerable.Range(14, 13), deal.Hands[1].Hand.Select(c => c.Code).Order());
        Assert.Equal(Enumerable.Range(27, 13), deal.Hands[2].Hand.Select(c => c.Code).Order());
        Assert.Equal([.. Enumerable.Range(40, 12), 0], deal.Hands[3].Hand.Select(c => c.Code).OrderBy(code => code == 0 ? 52 : code));
        Assert.Equal(0, deal.FirstSeat);
    }

    [Fact]
    public void The_first_seat_is_drawn_among_the_seats_that_play()
    {
        int[] seatsInOrder = [0, 1, 3];
        for (var answer = 0; answer < seatsInOrder.Length; answer++)
        {
            var chosen = answer;
            var deal = Deal.Shuffle([3, 0, 1], new ScriptedShuffleSource(bound => bound == seatsInOrder.Length ? chosen : 0));

            Assert.Equal(seatsInOrder[answer], deal.FirstSeat);
        }
    }

    /// <summary>
    /// One hundred thousand deals from the source money uses. Where a card lands is uniform: each of the 52 cards is in the
    /// lowest seat's hand one time in four (chi-squared on 51 degrees of freedom, bound 120 — a fair shuffle exceeds it
    /// about once in ten million runs), and each of four seats plays first one time in four (3 degrees, bound 35). A
    /// Fisher–Yates that never leaves a card in place, or draws the first seat from too small a range, fails both.
    /// </summary>
    [Fact]
    public void The_money_source_deals_every_card_to_every_seat_and_lets_every_seat_start_equally_often()
    {
        const int Deals = 100_000;
        var source = new CryptoShuffleSource();
        var inLowestSeat = new long[Card.DeckSize];
        var first = new long[4];
        for (var i = 0; i < Deals; i++)
        {
            var deal = Deal.Shuffle([0, 1, 2, 3], source);
            foreach (var card in deal.Hands[0].Hand)
            {
                inLowestSeat[card.Code]++;
            }

            first[deal.FirstSeat]++;
        }

        const double Expected = Deals / 4.0;
        var cards = inLowestSeat.Sum(c => (c - Expected) * (c - Expected) / Expected);
        var seats = first.Sum(c => (c - Expected) * (c - Expected) / Expected);

        Assert.True(cards < 120, $"chi-squared {cards:F1} for the cards of the lowest seat");
        Assert.True(seats < 35, $"chi-squared {seats:F1} over first seats {string.Join(", ", first)}");
    }

    [Fact]
    public void The_money_source_answers_within_its_bound()
    {
        var source = new CryptoShuffleSource();
        var seen = new bool[5];
        for (var i = 0; i < 10_000; i++)
        {
            seen[source.NextBelow(5)] = true;
        }

        Assert.All(seen, Assert.True);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(52)]
    public void A_source_that_answers_outside_its_bound_stops_the_deal(int answer) =>
        Assert.Throws<InvalidOperationException>(() => Deal.Shuffle([0, 1], new ScriptedShuffleSource(_ => answer)));

    [Fact]
    public void A_round_has_two_to_four_seats_each_once()
    {
        Assert.Throws<ArgumentException>(() => Deal.Shuffle([0], new SeededShuffleSource(1)));
        Assert.Throws<ArgumentException>(() => Deal.Shuffle([0, 1, 2, 3, 4], new SeededShuffleSource(1)));
        Assert.Throws<ArgumentException>(() => Deal.Shuffle([1, 1], new SeededShuffleSource(1)));
        Assert.Throws<ArgumentException>(() => Deal.Shuffle([-1, 0], new SeededShuffleSource(1)));
    }

    [Fact]
    public void A_deal_written_by_hand_must_be_thirteen_different_cards_a_seat_and_a_first_seat_that_plays()
    {
        const string North = "3s 4s 5s 6s 7s 8s 9s 10s Js Qs Ks As 2s";
        const string South = "3c 4c 5c 6c 7c 8c 9c 10c Jc Qc Kc Ac 2c";

        var deal = new Deal([new SeatHand(2, Cards(South)), new SeatHand(0, Cards(North))], firstSeat: 2);

        Assert.Equal([new SeatHand(0, Cards(North)), new SeatHand(2, Cards(South))], deal.Hands);
        Assert.Equal(2, deal.FirstSeat);

        // Twelve cards; a card held twice; a first seat that does not play; one seat only.
        Assert.Throws<ArgumentException>(() => new Deal([new SeatHand(0, Cards(North)), new SeatHand(1, Cards("3c 4c 5c 6c 7c 8c 9c 10c Jc Qc Kc Ac"))], 0));
        Assert.Throws<ArgumentException>(() => new Deal([new SeatHand(0, Cards(North)), new SeatHand(1, Cards("3s 4c 5c 6c 7c 8c 9c 10c Jc Qc Kc Ac 2c"))], 0));
        Assert.Throws<ArgumentException>(() => new Deal([new SeatHand(0, Cards(North)), new SeatHand(1, Cards(South))], 2));
        Assert.Throws<ArgumentException>(() => new Deal([new SeatHand(0, Cards(North))], 0));
    }
}
