namespace Games.LongTu.Tests;

/// <summary>
/// What a lever may still do at the close (docs/cong/go88/HOP-DONG-LONG-TU.md §8.3): only the last card of each side may be swapped, so an
/// outcome the admin asked for can be out of reach — and then nothing is applied.
/// </summary>
public sealed class LeverTests
{
    // Three kings against three aces: blue is 36 up with one card each to come, so the round is already blue's.
    private static readonly int[] KingsShown = [48, 49, 50];
    private static readonly int[] AcesShown = [0, 1, 2];

    // 5, 6, 7 on both sides: level, with every outcome still open.
    private static readonly int[] LevelBlue = [16, 20, 24];
    private static readonly int[] LevelRed = [17, 21, 25];

    [Fact]
    public void What_is_left_is_the_deck_less_the_six_cards_up()
    {
        var left = Lever.CardsLeft(KingsShown, AcesShown);

        Assert.Equal(46, left.Length);
        Assert.Equal(left.Order(), left);
        Assert.DoesNotContain(48, left);
        Assert.DoesNotContain(0, left);
        Assert.Contains(51, left);
    }

    [Fact]
    public void A_card_shown_twice_is_a_bug()
    {
        Assert.Throws<ArgumentException>(() => Lever.CardsLeft([0, 1, 2], [2, 3, 4]));
        Assert.Throws<ArgumentOutOfRangeException>(() => Lever.CardsLeft([0, 1, 52], [3, 4, 5]));
    }

    [Fact]
    public void A_round_already_settled_can_be_laid_only_the_way_it_stands()
    {
        Assert.Equal([RoundOutcome.Blue], Lever.Reachable(KingsShown, AcesShown));

        var source = new ScriptedSource();

        Assert.Null(Lever.LastCardsFor(RoundOutcome.Red, KingsShown, AcesShown, source));
        Assert.Null(Lever.LastCardsFor(RoundOutcome.Draw, KingsShown, AcesShown, source));
        Assert.Equal(0, source.Asked);
    }

    [Fact]
    public void A_level_board_can_still_be_laid_any_of_the_three_ways()
    {
        Assert.Equal([RoundOutcome.Blue, RoundOutcome.Red, RoundOutcome.Draw], Lever.Reachable(LevelBlue, LevelRed));

        // 126 pairs end level: of each rank, one card to blue and another to red. The pair is drawn evenly over all of them.
        var source = new ScriptedSource(0);

        var pair = Lever.LastCardsFor(RoundOutcome.Draw, LevelBlue, LevelRed, source);

        Assert.Equal([126], source.Bounds);
        Assert.NotNull(pair);
        Assert.Equal(0, pair.Value.Blue);
        Assert.Equal(1, pair.Value.Red);
    }

    [Fact]
    public void Laying_a_round_leaves_every_card_already_turned_over_where_it_was()
    {
        var drawn = Deal.Of([.. LevelBlue, 40], [.. LevelRed, 41]);

        var laid = Lever.LayFor(RoundOutcome.Draw, drawn, new ScriptedSource(0));

        Assert.NotNull(laid);
        ShownCards.Same(drawn.Shown(RoundRules.Turns - 1), laid.Shown(RoundRules.Turns - 1));
        Assert.Equal([.. LevelBlue, 0], laid.Blue);
        Assert.Equal([.. LevelRed, 1], laid.Red);
        Assert.Equal(RoundOutcome.Draw, laid.Outcome);

        // And the quotes it was sold at do not move, because they were counted on the shown cards alone.
        Assert.Equal(Odds.ForRound(drawn), Odds.ForRound(laid));
    }

    [Fact]
    public void A_round_that_cannot_be_laid_the_way_the_admin_asked_is_left_alone()
    {
        var drawn = Deal.Of([.. KingsShown, 40], [.. AcesShown, 41]);

        Assert.Null(Lever.LayFor(RoundOutcome.Red, drawn, new ScriptedSource()));
        Assert.Equal([RoundOutcome.Blue], Lever.Reachable(drawn));
    }

    [Fact]
    public void A_lever_runs_with_three_cards_up_on_each_side_and_no_other_number()
    {
        Assert.Throws<ArgumentException>(() => Lever.Reachable([0, 1], [2, 3]));
        Assert.Throws<ArgumentException>(() => Lever.Reachable([0, 1, 2], [3, 4]));
        Assert.Throws<ArgumentException>(() => Lever.Reachable([0, 1, 2, 3], [4, 5, 6, 7]));
    }

    [Fact]
    public void An_outcome_that_is_not_one_of_the_three_is_refused() => Assert.Throws<ArgumentOutOfRangeException>(
        () => Lever.LastCardsFor((RoundOutcome)4, LevelBlue, LevelRed, new ScriptedSource()));

    [Fact]
    public void Whatever_is_reachable_can_really_be_laid_and_what_was_dealt_always_is()
    {
        var source = new SeededSource(29);
        var laid = 0;

        for (var round = 0; round < 300; round++)
        {
            var drawn = Deal.Draw(source);
            var reachable = Lever.Reachable(drawn);

            // The cards actually dealt are one of the pairs on offer, so the round's own outcome is always reachable.
            Assert.Contains(drawn.Outcome, reachable);
            Assert.Equal(reachable.Distinct().Count(), reachable.Count);

            foreach (var wanted in new[] { RoundOutcome.Blue, RoundOutcome.Red, RoundOutcome.Draw })
            {
                var result = Lever.LayFor(wanted, drawn, source);
                if (!reachable.Contains(wanted))
                {
                    Assert.Null(result);
                    continue;
                }

                Assert.NotNull(result);
                Assert.Equal(wanted, result.Outcome);
                ShownCards.Same(drawn.Shown(RoundRules.Turns - 1), result.Shown(RoundRules.Turns - 1));
                Assert.Equal(8, result.Cards.Distinct().Count());
                laid++;
            }
        }

        Assert.True(laid > 300, $"only {laid} rounds were laid: the sweep hardly exercised the lever");
    }
}
