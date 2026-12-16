using static Games.XiDach.Tests.Cards;

namespace Games.XiDach.Tests;

/// <summary>The dealer's turn (docs/THIET-KE-XI-HOANG-GIA.md §4.4, Q9) and "chống non" (Q14).</summary>
public sealed class DealerPlanTests
{
    /// <summary>A card source that hands out <paramref name="codes"/> in order.</summary>
    private static Func<IReadOnlyList<Card>, Card> Next(params string[] codes)
    {
        var queue = new Queue<Card>(H(codes));
        return _ => queue.Dequeue();
    }

    [Fact]
    public void With_no_hand_to_check_the_dealer_only_turns_its_cards_over()
    {
        var plan = DealerPlan.Make(H("2C", "3C"), [], Next());
        Assert.Equal([new DealerStep(DealerStepKind.Reveal, 2, null, [])], plan.Steps);
        Assert.Equal(H("2C", "3C"), plan.DealerCards);
    }

    [Fact]
    public void The_dealer_draws_to_fifteen_checks_the_long_hands_draws_while_at_most_sixteen_then_checks_the_rest()
    {
        var two = new HandKey(1, 0);
        var three = new HandKey(2, 0);
        var plan = DealerPlan.Make(H("9C", "3C"), [new OpenHand(two, 2), new OpenHand(three, 3)], Next("4C", "2C", "KC"));

        Assert.Equal(
            [
                (DealerStepKind.Reveal, 2, (Card?)null),
                (DealerStepKind.Draw, 3, Card.Parse("4C")), // 16: of age
                (DealerStepKind.Check, 3, null), // the three-card hand, at 16
                (DealerStepKind.Draw, 4, Card.Parse("2C")), // 18: no more
                (DealerStepKind.CheckAll, 4, null),
            ],
            plan.Steps.Select(s => (s.Kind, s.DealerCount, s.Card)).ToList());
        Assert.Equal([three], plan.Steps[2].Hands);
        Assert.Equal([two], plan.Steps[4].Hands);
        Assert.Equal(3, plan.CheckedAt[three]);
        Assert.Equal(4, plan.CheckedAt[two]);
        Assert.Equal(H("9C", "3C", "4C", "2C"), plan.DealerCards);
    }

    [Fact]
    public void A_dealer_that_busts_or_makes_five_cards_draws_no_more_and_checks_everything_at_once()
    {
        var hand = new HandKey(1, 0);
        var busted = DealerPlan.Make(H("9C", "3C"), [new OpenHand(hand, 4)], Next("2C", "KC"));
        Assert.Equal(H("9C", "3C", "2C", "KC"), busted.DealerCards);
        Assert.Equal(DealerStepKind.CheckAll, busted.Steps[^1].Kind);
        Assert.Equal(4, busted.CheckedAt[hand]);

        var five = DealerPlan.Make(H("2C", "3C"), [new OpenHand(hand, 2)], Next("2H", "3H", "4H"));
        Assert.Equal(HandKind.FiveCards, Hand.Of(five.DealerCards).Kind);
        Assert.Equal([DealerStepKind.Reveal, DealerStepKind.Draw, DealerStepKind.Draw, DealerStepKind.Draw, DealerStepKind.CheckAll], five.Steps.Select(s => s.Kind));
    }

    [Fact]
    public void A_dealer_of_seventeen_checks_without_drawing()
    {
        var hand = new HandKey(1, 0);
        var plan = DealerPlan.Make(H("KC", "7C"), [new OpenHand(hand, 2)], Next());
        Assert.Equal([DealerStepKind.Reveal, DealerStepKind.CheckAll], plan.Steps.Select(s => s.Kind));
        Assert.Equal(2, plan.CheckedAt[hand]);
    }

    [Fact]
    public void A_natural_dealer_has_no_turn() =>
        Assert.Throws<ArgumentException>(() => DealerPlan.Make(H("AC", "KC"), [], Next()));

    [Fact]
    public void Chong_non_draws_until_the_target_and_not_past_what_a_hand_may_draw()
    {
        var most = XiDachVariants.AutoDrawTo21.AutoDrawMost;
        Assert.Equal(H("5R", "7R"), AutoDraw.Draws(H("2B", "3B"), 16, most, Next("5R", "7R")));
        Assert.Empty(AutoDraw.Draws(H("KB", "6B"), 16, most, Next()));
        Assert.Equal(H("2R"), AutoDraw.Draws(H("KB", "6B"), 18, most, Next("2R")));
        Assert.Equal(H("2R", "3R", "AR"), AutoDraw.Draws(H("2B", "3B"), 16, most, Next("2R", "3R", "AR"))); // five cards: stops at 11
        Assert.Throws<ArgumentOutOfRangeException>(() => AutoDraw.Draws(H("2B", "3B"), 15, most, Next()));
    }

    [Fact]
    public void Chong_non_refuses_a_target_above_the_versions_highest_and_a_highest_above_the_ceiling()
    {
        // AutoDrawTo21's client allows 16 to 21 (PopupSetting7994.js:44): a 21 draws to 21, a 22 its store let through throws.
        Assert.Equal(21, XiDachVariants.AutoDrawTo21.AutoDrawMost);
        Assert.Equal(H("2R", "3R"), AutoDraw.Draws(H("KB", "6B"), 21, XiDachVariants.AutoDrawTo21.AutoDrawMost, Next("2R", "3R")));
        Assert.Equal(H("2R"), AutoDraw.Draws(H("KB", "6B"), 18, XiDachVariants.AutoDrawTo21.AutoDrawMost, Next("2R", "3R")));
        Assert.Throws<ArgumentOutOfRangeException>(() => AutoDraw.Draws(H("KB", "6B"), 22, XiDachVariants.AutoDrawTo21.AutoDrawMost, Next("2R")));

        // The highest a version may name is 16 to 21 — the database's CHECK on every version's setting (V720).
        Assert.Equal(H("2R", "3R"), AutoDraw.Draws(H("KB", "6B"), 21, AutoDraw.CeilingTarget, Next("2R", "3R")));
        Assert.Throws<ArgumentOutOfRangeException>(() => AutoDraw.Draws(H("KB", "6B"), 16, AutoDraw.CeilingTarget + 1, Next()));
        Assert.Throws<ArgumentOutOfRangeException>(() => AutoDraw.Draws(H("KB", "6B"), 16, AutoDraw.LeastTarget - 1, Next()));
    }
}

/// <summary>Phase lengths (docs/THIET-KE-XI-HOANG-GIA.md §4.3, §7) against what the client plays in each (docs/lich-su/HOP-DONG-XI-HOANG-GIA.md §7).</summary>
public sealed class ClockTests
{
    [Fact]
    public void A_deal_lasts_as_long_as_the_client_flies_its_cards_and_half_a_second()
    {
        Assert.Equal(TimeSpan.FromSeconds((0.3 * 11) + 1.6 + 0.5), XiDachTimings.AutoDrawTo21.Deal(6, solo: false));
        Assert.Throws<ArgumentOutOfRangeException>(() => XiDachTimings.AutoDrawTo21.Deal(7, solo: false));
        Assert.Throws<ArgumentOutOfRangeException>(() => XiDachTimings.AutoDrawTo21.Deal(1, solo: false));
    }

    [Fact]
    public void The_dealer_turn_lasts_its_lead_its_steps_and_a_margin()
    {
        var plan = DealerPlan.Make(H("9C", "3C"), [new OpenHand(new HandKey(1, 0), 2), new OpenHand(new HandKey(2, 0), 3)], Queue("4C", "2C"));
        // Reveal 1 · draw 1.5 · check 2 · draw 1.5 · check all 0.
        Assert.Equal(
            [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(4.5), TimeSpan.FromSeconds(6.5), TimeSpan.FromSeconds(8)],
            XiDachTimings.AutoDrawTo21.StepOffsets(plan, solo: false));
        Assert.Equal(TimeSpan.FromSeconds(2 + 1 + 1.5 + 2 + 1.5 + 1), XiDachTimings.AutoDrawTo21.Host(plan, solo: false));
        Assert.Equal(TimeSpan.FromSeconds(2 + 1), XiDachTimings.AutoDrawTo21.Host(null, solo: false));
    }

    [Fact]
    public void AutoDrawTo21s_deal_flies_its_cards_and_turns_its_own_over_and_its_draw_phase_keeps_room_for_chong_non()
    {
        // 0.3·(2N−1) + 0.6 s, its own two cards turned over in 1 s, and half a second (g7994DealState.js:51; THIET-KE-XI-DACH-DOI-B §8.9).
        var timings = XiDachTimings.AutoDrawTo21;
        Assert.Equal(TimeSpan.FromSeconds((0.3 * 9) + 0.6 + 1 + 0.5), timings.Deal(5, solo: false));
        Assert.True(timings.Draw - timings.AutoDrawLead >= timings.DrawEarliestEnd);
        Assert.True(timings.DrawQuiet >= TimeSpan.FromSeconds(3.5));
        Assert.True(timings.DrawStep >= TimeSpan.FromSeconds(1.01));
        Assert.True(timings.Result >= TimeSpan.FromSeconds(1.6));
        Assert.True(timings.Finish(solo: false, doubleLoss: false) + timings.End >= TimeSpan.FromSeconds(4.81));
    }

    [Fact]
    public void The_end_lasts_longer_when_someone_loses_twice()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), XiDachTimings.AutoDrawTo21.Finish(solo: false, doubleLoss: false));
        Assert.Equal(TimeSpan.FromSeconds(6.5), XiDachTimings.AutoDrawTo21.Finish(solo: false, doubleLoss: true));
    }

    private static Func<IReadOnlyList<Card>, Card> Queue(params string[] codes)
    {
        var queue = new Queue<Card>(H(codes));
        return _ => queue.Dequeue();
    }
}
