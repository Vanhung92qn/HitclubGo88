namespace Games.LongTu.Tests;

/// <summary>
/// The deck and the deal (docs/cong/go88/HOP-DONG-LONG-TU.md §1): the card codes the client decodes, the score it sums, and the eight
/// distinct cards of a round.
/// </summary>
public sealed class DeckTests
{
    [Theory]
    [InlineData(0, 1)]      // the first four codes are the aces: T604/GameCardSprite.ts:126-142.
    [InlineData(3, 1)]
    [InlineData(4, 2)]
    [InlineData(24, 7)]
    [InlineData(48, 13)]
    [InlineData(51, 13)]
    public void A_card_scores_its_rank_the_ace_one(int code, int score) => Assert.Equal(score, Deck.ScoreOf(code));

    [Theory]
    [InlineData(-1)]
    [InlineData(52)]
    public void A_code_outside_the_deck_is_refused(int code) => Assert.Throws<ArgumentOutOfRangeException>(() => Deck.ScoreOf(code));

    [Fact]
    public void A_side_scores_four_to_fifty_two()
    {
        Assert.Equal(4, Deck.ScoreOf([0, 1, 2, 3]));
        Assert.Equal(Deck.MostScore, Deck.ScoreOf([48, 49, 50, 51]));
        Assert.Equal(52, Deck.MostScore);
    }

    [Fact]
    public void Every_card_of_the_deck_is_there_once()
    {
        var deck = Deck.All();

        Assert.Equal(Deck.Cards, deck.Length);
        Assert.Equal(Deck.Cards, deck.Distinct().Count());
        Assert.All(deck, card => Assert.True(Deck.IsCard(card)));
    }

    [Fact]
    public void A_draw_takes_distinct_cards_each_from_the_whole_of_what_is_left()
    {
        // A partial Fisher-Yates: the first draw is over all 52, the next over 51, and so on.
        var source = new ScriptedSource(7, 0, 3, 1, 40, 0, 2, 2);

        var drawn = Deck.Draw(source, 8);

        Assert.Equal([52, 51, 50, 49, 48, 47, 46, 45], source.Bounds);
        Assert.Equal(8, drawn.Distinct().Count());
        Assert.Equal(7, drawn[0]);
    }

    [Fact]
    public void A_deal_is_four_cards_a_side_all_eight_different()
    {
        var deal = Deal.Of([0, 5, 10, 15], [1, 6, 11, 16]);

        Assert.Equal([0, 5, 10, 15], deal.Blue);
        Assert.Equal([1, 6, 11, 16], deal.Red);
        Assert.Equal(1 + 2 + 3 + 4, deal.BlueScore);
        Assert.Equal(1 + 2 + 3 + 5, deal.RedScore);
        Assert.Equal(RoundOutcome.Red, deal.Outcome);
    }

    [Theory]
    [InlineData(new[] { 0, 1, 2 }, new[] { 4, 5, 6, 7 })]                 // three cards on a side
    [InlineData(new[] { 0, 1, 2, 3 }, new[] { 3, 5, 6, 7 })]              // a card in both hands
    [InlineData(new[] { 0, 0, 2, 3 }, new[] { 4, 5, 6, 7 })]              // a card twice in one hand
    public void A_deal_that_is_not_eight_different_cards_is_refused(int[] blue, int[] red) =>
        Assert.Throws<ArgumentException>(() => Deal.Of(blue, red));

    [Fact]
    public void A_card_code_outside_the_deck_is_refused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Deal.Of([0, 1, 2, 52], [4, 5, 6, 7]));

    [Fact]
    public void The_higher_score_wins_and_level_scores_draw()
    {
        Assert.Equal(RoundOutcome.Blue, Deal.OutcomeOf(30, 29));
        Assert.Equal(RoundOutcome.Red, Deal.OutcomeOf(29, 30));
        Assert.Equal(RoundOutcome.Draw, Deal.OutcomeOf(30, 30));
    }

    [Fact]
    public void A_turn_shows_one_more_card_of_each_side()
    {
        var deal = Deal.Of([0, 5, 10, 15], [1, 6, 11, 16]);

        ShownCards.Same(([0], [1]), deal.Shown(0));
        ShownCards.Same(([0, 5], [1, 6]), deal.Shown(1));
        ShownCards.Same(([0, 5, 10], [1, 6, 11]), deal.Shown(2));
        Assert.Throws<ArgumentOutOfRangeException>(() => deal.Shown(3));
        Assert.Throws<ArgumentOutOfRangeException>(() => deal.Shown(-1));
    }

    [Fact]
    public void Swapping_the_last_cards_leaves_the_shown_ones_alone()
    {
        var deal = Deal.Of([0, 5, 10, 15], [1, 6, 11, 16]);

        var laid = deal.WithLastCards(51, 50);

        Assert.Equal([0, 5, 10, 51], laid.Blue);
        Assert.Equal([1, 6, 11, 50], laid.Red);
        ShownCards.Same(deal.Shown(2), laid.Shown(2));
        Assert.Throws<ArgumentException>(() => deal.WithLastCards(51, 51));
        Assert.Throws<ArgumentException>(() => deal.WithLastCards(5, 50));
    }

    [Fact]
    public void Two_deals_of_the_same_cards_in_the_same_order_are_the_same_deal()
    {
        var one = Deal.Of([0, 5, 10, 15], [1, 6, 11, 16]);

        Assert.Equal(one, Deal.Of([0, 5, 10, 15], [1, 6, 11, 16]));
        Assert.Equal(one.GetHashCode(), Deal.Of([0, 5, 10, 15], [1, 6, 11, 16]).GetHashCode());
        Assert.NotEqual(one, Deal.Of([5, 0, 10, 15], [1, 6, 11, 16]));
        Assert.NotEqual(one, Deal.Of([1, 6, 11, 16], [0, 5, 10, 15]));
    }

    [Fact]
    public void A_drawn_deal_is_eight_different_cards_blue_first()
    {
        var source = new SeededSource(11);

        for (var round = 0; round < 500; round++)
        {
            var deal = Deal.Draw(source);

            Assert.Equal(8, deal.Cards.Distinct().Count());
            Assert.All(deal.Cards, card => Assert.True(Deck.IsCard(card)));
        }
    }

    [Fact]
    public void What_is_left_of_a_rank_counts_down_from_four()
    {
        Assert.Equal(Enumerable.Repeat(4, 13), Deck.RanksLeft([]));

        var left = Deck.RanksLeft([0, 1, 2, 3, 4]);

        Assert.Equal(0, left[0]);
        Assert.Equal(3, left[1]);
        Assert.Throws<ArgumentException>(() => Deck.RanksLeft([0, 1, 2, 3, 0]));
    }
}
