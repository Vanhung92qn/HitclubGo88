namespace Games.LongTu.Tests;

/// <summary>
/// The pricing (docs/cong/go88/HOP-DONG-LONG-TU.md §2): the exact count of how a round can still fall, and the quote that makes a stake on
/// a cell come back at <see cref="Odds.RtpPercent"/> %. The counts are pinned against the same combinatorics done apart (Python).
/// </summary>
public sealed class OddsTests
{
    [Fact]
    public void Before_a_card_is_turned_over_the_count_is_the_whole_space()
    {
        var chances = Odds.ChancesAfter([], []);

        // C(52,4) × C(48,4) ways to give one side four cards and the other four more.
        Assert.Equal(52_677_670_500L, chances.All);
        Assert.Equal(25_380_742_550L, chances.BlueWins);
        Assert.Equal(25_380_742_550L, chances.RedWins);
        Assert.Equal(1_916_185_400L, chances.Draws);
        Assert.Equal(chances.BlueWins, chances.WinsOf(BetSide.Blue));
        Assert.Equal(chances.RedWins, chances.WinsOf(BetSide.Red));
    }

    [Theory]
    // Blue's shown cards, red's, then the exact counts and the two quotes.
    [InlineData(new[] { 24 }, new[] { 25 }, 152_421_408L, 152_421_408L, 12_971_184L, 193, 193)]          // a seven each: level
    [InlineData(new[] { 48 }, new[] { 0 }, 285_046_920L, 26_699_845L, 6_067_235L, 106, 1131)]            // a king against an ace
    [InlineData(new[] { 0 }, new[] { 48 }, 26_699_845L, 285_046_920L, 6_067_235L, 1131, 106)]
    [InlineData(new[] { 16, 20, 24 }, new[] { 25, 21, 17 }, 972L, 972L, 126L, 193, 193)]                 // 5+6+7 each, one card to come
    public void A_board_is_counted_exactly_and_quoted_from_the_counts(
        int[] blue, int[] red, long blueWins, long redWins, long draws, int blueQuote, int redQuote)
    {
        var chances = Odds.ChancesAfter(blue, red);

        Assert.Equal(new Chances(blueWins, redWins, draws), chances);
        Assert.Equal(new TurnOdds(blueQuote, redQuote), Odds.Quote(chances));
    }

    [Fact]
    public void A_round_already_settled_closes_both_cells_of_the_turn()
    {
        // Three kings against three aces: whatever the last cards are, blue wins. Blue's quote would be ×0.97, red cannot win at all.
        var chances = Odds.ChancesAfter([48, 49, 50], [0, 1, 2]);

        Assert.Equal(new Chances(46 * 45, 0, 0), chances);

        var quotes = Odds.Quote(chances);

        Assert.Equal(Odds.Closed, quotes.BlueHundredths);
        Assert.Equal(Odds.Closed, quotes.RedHundredths);
        Assert.False(quotes.Takes(BetSide.Blue));
        Assert.False(quotes.Takes(BetSide.Red));
    }

    [Theory]
    [InlineData(0L, 100L, 0L, Odds.Closed)]                 // cannot win
    [InlineData(100L, 0L, 0L, Odds.Closed)]                 // cannot lose: ×0.97, so shut (the lead, 2026-12-27)
    [InlineData(97L, 3L, 0L, Odds.Closed)]                  // exactly ×1.00, so shut: a win must give back more than the stake
    [InlineData(96L, 4L, 0L, 101)]                          // ⌊9700 / 96⌋ = 101: the first quote offered
    [InlineData(50L, 50L, 0L, 194)]                         // even, no draws
    [InlineData(1L, 102L, 0L, 9991)]                        // ⌊97 × 103 / 1⌋, just inside the cap
    [InlineData(1L, 103L, 0L, Odds.Closed)]                 // over ×100: shut, not capped
    [InlineData(50L, 46L, 4L, 186)]                         // ⌊(97 × 100 − 400) / 50⌋: the draw's refund is in the price
    public void A_quote_is_the_price_that_returns_97_percent(long wins, long losses, long draws, int quote) =>
        Assert.Equal(quote, Odds.Hundredths(wins, losses, draws));

    [Theory]
    [InlineData(-1L, 0L, 0L)]
    [InlineData(0L, -1L, 0L)]
    [InlineData(0L, 0L, -1L)]
    public void A_count_below_zero_is_refused(long wins, long losses, long draws) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Odds.Hundredths(wins, losses, draws));

    [Fact]
    public void The_two_sides_hold_as_many_cards_as_each_other_and_no_more_than_four()
    {
        Assert.Throws<ArgumentException>(() => Odds.ChancesAfter([0, 1], [4]));
        Assert.Throws<ArgumentOutOfRangeException>(() => Odds.ChancesAfter([0, 1, 2, 3, 4], [5, 6, 7, 8, 9]));
    }

    [Fact]
    public void A_round_is_quoted_once_for_all_three_turns_off_the_cards_it_has_shown()
    {
        var deal = Deal.Of([48, 49, 50, 4], [0, 1, 2, 44]);

        var quotes = Odds.ForRound(deal);

        Assert.Equal(RoundRules.Turns, quotes.Length);
        for (var turn = 0; turn < quotes.Length; turn++)
        {
            var (blue, red) = deal.Shown(turn);
            Assert.Equal(Odds.Quote(Odds.ChancesAfter(blue, red)), quotes[turn]);
        }

        // Swapping the last cards is what a lever does at the close: the quotes were counted on the shown cards, so they do not move.
        Assert.Equal(quotes, Odds.ForRound(deal.WithLastCards(5, 45)));
    }

    [Fact]
    public void The_first_turn_always_takes_bets_on_both_sides()
    {
        // Every one of the 13 × 13 first boards, the extremes included: 1.06 (a king out against an ace) to 11.31 (the other way).
        var seen = new List<int>();
        for (var blue = 0; blue < Deck.Ranks; blue++)
        {
            for (var red = 0; red < Deck.Ranks; red++)
            {
                var quotes = Odds.Quote(Odds.ChancesAfter([blue * Deck.Suits], [(red * Deck.Suits) + 1]));

                Assert.True(quotes.Takes(BetSide.Blue), $"blue shut on {blue + 1} against {red + 1}");
                Assert.True(quotes.Takes(BetSide.Red), $"red shut on {blue + 1} against {red + 1}");
                seen.Add(quotes.BlueHundredths);
            }
        }

        Assert.Equal(106, seen.Min());
        Assert.Equal(1131, seen.Max());
    }
}
