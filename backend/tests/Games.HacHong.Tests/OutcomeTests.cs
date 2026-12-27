namespace Games.HacHong.Tests;

/// <summary>How a hand is read and how it is drawn (docs/cong/go88/HOP-DONG-HAC-HONG.md §1, §8.4).</summary>
public sealed class OutcomeTests
{
    [Fact]
    public void A_card_splits_into_the_rank_and_suit_the_client_reads()
    {
        // assets/scripts/T120/HHUtils.ts:107-116 — rank = card / 4, suit = card % 4.
        Assert.Equal((0, Suit.Spade), (Deck.RankOf(0), Deck.SuitOf(0)));
        Assert.Equal((0, Suit.Heart), (Deck.RankOf(3), Deck.SuitOf(3)));
        Assert.Equal((12, Suit.Heart), (Deck.RankOf(51), Deck.SuitOf(51)));
        Assert.Equal(26, Deck.CardOf(6, Suit.Diamond));
        Assert.All(Enumerable.Range(0, Deck.Cards), card => Assert.Equal(card, Deck.CardOf(Deck.RankOf(card), Deck.SuitOf(card))));
    }

    [Theory]
    [InlineData(Suit.Spade, true)]
    [InlineData(Suit.Club, true)]
    [InlineData(Suit.Diamond, false)]
    [InlineData(Suit.Heart, false)]
    public void Spades_and_clubs_are_the_black_suits(Suit suit, bool black)
    {
        Assert.Equal(black, Deck.IsBlack(suit));
    }

    [Fact]
    public void Two_black_cards_make_the_hand_black_and_one_makes_it_red()
    {
        var two = Outcome.Of([Deck.CardOf(0, Suit.Spade), Deck.CardOf(4, Suit.Club), Deck.CardOf(7, Suit.Heart)]);
        var one = Outcome.Of([Deck.CardOf(0, Suit.Spade), Deck.CardOf(4, Suit.Diamond), Deck.CardOf(7, Suit.Heart)]);

        Assert.True(two.IsBlack);
        Assert.True(two.Wins(BetEntry.Black));
        Assert.False(two.Wins(BetEntry.Red));
        Assert.False(one.IsBlack);
        Assert.True(one.Wins(BetEntry.Red));
    }

    [Fact]
    public void A_straight_is_three_ranks_in_a_row_and_ace_queen_king_too()
    {
        Assert.True(Straight(0, 1, 2));
        Assert.True(Straight(10, 11, 12));
        Assert.True(Straight(0, 11, 12));
        Assert.True(Straight(12, 0, 11)); // the order the cards come in does not matter
        Assert.False(Straight(11, 12, 1)); // queen, king, two is not one
        Assert.False(Straight(0, 1, 3));
        Assert.False(Straight(5, 5, 6));

        // Twelve straights, no more: eleven in a row plus ace-queen-king, each in 4³ suit combinations.
        Assert.Equal(12 * 4 * 4 * 4, Outcome.Hands.Count(hand => hand.IsStraight));

        static bool Straight(int a, int b, int c) => Outcome
            .Of([Deck.CardOf(a, Suit.Spade), Deck.CardOf(b, Suit.Club), Deck.CardOf(c, Suit.Diamond)]).IsStraight;
    }

    [Fact]
    public void A_flush_is_three_of_one_suit_and_a_pair_is_two_of_one_rank()
    {
        var flush = Outcome.Of([Deck.CardOf(0, Suit.Heart), Deck.CardOf(5, Suit.Heart), Deck.CardOf(9, Suit.Heart)]);
        var pair = Outcome.Of([Deck.CardOf(7, Suit.Heart), Deck.CardOf(7, Suit.Club), Deck.CardOf(9, Suit.Heart)]);
        var trips = Outcome.Of([Deck.CardOf(7, Suit.Heart), Deck.CardOf(7, Suit.Club), Deck.CardOf(7, Suit.Spade)]);

        Assert.True(flush.IsFlush);
        Assert.False(flush.IsPair);
        Assert.True(pair.IsPair);
        Assert.True(trips.IsPair);
        Assert.False(trips.IsFlush);
    }

    [Fact]
    public void A_suit_entry_wins_on_one_card_of_that_suit()
    {
        var hand = Outcome.Of([Deck.CardOf(0, Suit.Spade), Deck.CardOf(4, Suit.Heart), Deck.CardOf(7, Suit.Heart)]);

        Assert.True(hand.Wins(BetEntry.Spade));
        Assert.True(hand.Wins(BetEntry.Heart));
        Assert.False(hand.Wins(BetEntry.Club));
        Assert.False(hand.Wins(BetEntry.Diamond));
    }

    [Fact]
    public void A_straight_flush_pays_its_colour_its_suit_the_straight_and_the_flush_at_once()
    {
        var hand = Outcome.Of([Deck.CardOf(4, Suit.Club), Deck.CardOf(5, Suit.Club), Deck.CardOf(6, Suit.Club)]);

        Assert.True(hand.IsStraightFlush);
        Assert.Equal<int[]>(
            [(int)BetEntry.Black, (int)BetEntry.Straight, (int)BetEntry.Flush, (int)BetEntry.Club],
            [.. hand.WinningEntries]);
        Assert.Equal(Outcome.StraightFlushCount, Outcome.StraightFlushes.Count);
        Assert.Equal(Outcome.StraightFlushCount, Outcome.Hands.Count(other => other.IsStraightFlush));
    }

    [Fact]
    public void The_winning_mask_says_the_same_as_the_list_of_winning_entries()
    {
        foreach (var hand in Outcome.Hands)
        {
            var fromList = hand.WinningEntries.Aggregate(0, (mask, entry) => mask | (1 << entry));
            Assert.Equal(fromList, hand.WinningMask);
        }
    }

    [Fact]
    public void A_deal_takes_three_different_cards_off_the_whole_deck()
    {
        // The first draw is over 52 cards, the next over 51, the last over 50 — a partial shuffle, so every hand is as likely.
        var source = new ScriptedSource(0, 0, 0);

        var hand = Outcome.Draw(source);

        Assert.Equal<int[]>([Deck.Cards, Deck.Cards - 1, Deck.Cards - 2], [.. source.Bounds]);
        Assert.Equal(Deck.Dealt, hand.Cards.Distinct().Count());
    }

    [Fact]
    public void Every_card_comes_up_about_as_often_over_many_deals()
    {
        var source = new SeededSource(20_261_228);
        var seen = new int[Deck.Cards];
        const int deals = 200_000;
        for (var round = 0; round < deals; round++)
        {
            foreach (var card in Outcome.Draw(source).Cards)
            {
                seen[card]++;
            }
        }

        var expected = deals * Deck.Dealt / (double)Deck.Cards;
        Assert.All(seen, count => Assert.InRange(count, expected * 0.94, expected * 1.06));
    }

    [Fact]
    public void A_pop_lays_a_straight_flush_of_the_suit_the_admin_picked()
    {
        // The first draw picks one of the twelve straights, the next two shuffle the three cards.
        var source = new ScriptedSource(0, 0, 0);

        var hand = Outcome.StraightFlush(Suit.Heart, source);

        Assert.Equal(12, source.Bounds[0]);
        Assert.True(hand.IsStraightFlush);
        Assert.All(hand.Cards, card => Assert.Equal(Suit.Heart, Deck.SuitOf(card)));
        Assert.True(hand.Wins(BetEntry.Heart));
        Assert.All(
            Enumerable.Range(0, 12),
            straight => Assert.True(Outcome.StraightFlush(Suit.Spade, new ScriptedSource(straight, 0, 0)).IsStraightFlush));
    }

    [Fact]
    public void A_straight_flush_a_round_deals_on_its_own_is_only_a_hand_the_pool_is_the_admins_to_pop()
    {
        // docs/THIET-KE-HU.md §2: a round never pops. The deal keeps all 22,100 hands, so the printed returns hold.
        Assert.Equal(Outcome.HandCount, Outcome.Hands.Count);
        Assert.Contains(Outcome.Hands, hand => hand.IsStraightFlush);
        Assert.Equal(EndGameType.DramaticCard, EndGameTypes.Of(Outcome.Of([4, 8, 12]), popped: false));
        Assert.Equal(EndGameType.Jackpot, EndGameTypes.Of(Outcome.Of([4, 8, 12]), popped: true));
    }

    [Fact]
    public void The_third_card_is_turned_slowly_when_it_could_still_have_made_a_straight_flush()
    {
        // Two spades a rank apart: any of two ranks would have finished the straight.
        Assert.True(Dramatic(Deck.CardOf(4, Suit.Spade), Deck.CardOf(5, Suit.Spade), Deck.CardOf(9, Suit.Heart)));
        // Ace and queen of one suit: the king would have finished it.
        Assert.True(Dramatic(Deck.CardOf(0, Suit.Club), Deck.CardOf(11, Suit.Club), Deck.CardOf(2, Suit.Heart)));
        // Same suit but four ranks apart: nothing finishes it.
        Assert.False(Dramatic(Deck.CardOf(1, Suit.Club), Deck.CardOf(6, Suit.Club), Deck.CardOf(7, Suit.Club)));
        // Two suits: never.
        Assert.False(Dramatic(Deck.CardOf(4, Suit.Spade), Deck.CardOf(5, Suit.Heart), Deck.CardOf(6, Suit.Spade)));
        // Same suit, same rank is impossible; a repeated rank across suits is not a dramatic turn either.
        Assert.False(Dramatic(Deck.CardOf(4, Suit.Spade), Deck.CardOf(4, Suit.Heart), Deck.CardOf(6, Suit.Spade)));

        static bool Dramatic(int a, int b, int c) => Outcome.Of([a, b, c]).IsDramaticThirdCard;
    }

    [Fact]
    public void A_hand_of_the_wrong_size_or_with_a_card_twice_is_refused()
    {
        Assert.Throws<ArgumentException>(() => Outcome.Of([1, 2]));
        Assert.Throws<ArgumentException>(() => Outcome.Of([1, 2, 1]));
        Assert.Throws<ArgumentOutOfRangeException>(() => Outcome.Of([1, 2, 52]));
        Assert.Throws<ArgumentOutOfRangeException>(() => Outcome.Of([-1, 2, 3]));
    }
}
