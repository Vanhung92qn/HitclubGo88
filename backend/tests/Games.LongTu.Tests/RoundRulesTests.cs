using Platform.Core.Ledger;

namespace Games.LongTu.Tests;

/// <summary>The cell ids on the wire (docs/cong/go88/HOP-DONG-LONG-TU.md §1): the turn is inside the <c>eid</c>, which the client checks.</summary>
public sealed class CellTests
{
    [Theory]
    [InlineData(0, BetSide.Blue, 1001)]
    [InlineData(0, BetSide.Red, 1002)]
    [InlineData(1, BetSide.Blue, 2001)]
    [InlineData(1, BetSide.Red, 2002)]
    [InlineData(2, BetSide.Blue, 3001)]
    [InlineData(2, BetSide.Red, 3002)]
    public void A_cell_id_carries_its_turn_and_its_side(int turn, BetSide side, int eid)
    {
        Assert.Equal(eid, Cells.EidOf(turn, side));
        Assert.True(Cells.TryRead(eid, out var read, out var readSide));
        Assert.Equal(turn, read);
        Assert.Equal(side, readSide);
    }

    [Theory]
    [InlineData(Cells.ClosedEid)]   // the shut cell: the client drops the tap, and a hand-made frame is refused
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(1000)]
    [InlineData(1003)]
    [InlineData(4001)]
    [InlineData(-1001)]
    public void An_id_that_names_no_cell_is_read_as_none(int eid) => Assert.False(Cells.TryRead(eid, out _, out _));

    [Fact]
    public void A_round_has_six_cells_and_no_other_turn()
    {
        Assert.Equal(6, Cells.Count);
        Assert.Throws<ArgumentOutOfRangeException>(() => Cells.EidOf(RoundRules.Turns, BetSide.Blue));
        Assert.Throws<ArgumentOutOfRangeException>(() => Cells.EidOf(-1, BetSide.Blue));
    }
}

/// <summary>What a bet comes back as (docs/cong/go88/HOP-DONG-LONG-TU.md §2, §8.1).</summary>
public sealed class PaytableTests
{
    [Theory]
    [InlineData(BetSide.Blue, 500, 193, RoundOutcome.Blue, 965)]
    [InlineData(BetSide.Blue, 500, 193, RoundOutcome.Red, 0)]
    [InlineData(BetSide.Blue, 500, 193, RoundOutcome.Draw, 500)]
    [InlineData(BetSide.Red, 500, 193, RoundOutcome.Red, 965)]
    [InlineData(BetSide.Red, 500, 193, RoundOutcome.Blue, 0)]
    [InlineData(BetSide.Red, 500, 193, RoundOutcome.Draw, 500)]
    [InlineData(BetSide.Blue, 100_000_000, 10_000, RoundOutcome.Blue, 10_000_000_000)]
    [InlineData(BetSide.Blue, 500, 101, RoundOutcome.Blue, 505)]
    [InlineData(BetSide.Blue, 0, 193, RoundOutcome.Blue, 0)]
    public void A_win_pays_the_quote_a_draw_refunds_and_a_loss_pays_nothing(
        BetSide side, long amount, int quote, RoundOutcome outcome, long back) =>
        Assert.Equal(back, Paytable.ReturnOf(side, amount, quote, outcome));

    [Fact]
    public void Every_payout_is_whole_coins_whatever_the_quote()
    {
        // A stake is a whole number of 500, so stake × quote ÷ 100 never leaves a remainder: no coin evaporates (CLAUDE.md rule 8).
        for (var quote = Odds.LeastHundredths + 1; quote <= Odds.MaxHundredths; quote++)
        {
            Assert.Equal(0, BetAdmission.Step * quote % 100);
        }
    }

    [Theory]
    [InlineData(499)]
    [InlineData(750)]
    [InlineData(-500)]
    public void A_stake_that_is_not_a_whole_number_of_steps_is_refused(long amount) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Paytable.ReturnOf(BetSide.Blue, amount, 193, RoundOutcome.Blue));

    [Theory]
    [InlineData(Odds.Closed)]
    [InlineData(-1)]
    [InlineData(Odds.MaxHundredths + 1)]
    public void A_bet_at_a_price_that_was_never_published_is_loud_not_paid(int quote) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Paytable.ReturnOf(BetSide.Blue, 500, quote, RoundOutcome.Blue));

    [Fact]
    public void An_outcome_that_is_not_one_of_the_three_is_refused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Paytable.ReturnOf(BetSide.Blue, 500, 193, (RoundOutcome)4));
}

/// <summary>Settling a round (docs/cong/go88/HOP-DONG-LONG-TU.md §8.1).</summary>
public sealed class SettlementTests
{
    private static readonly TurnOdds[] Quotes = [new(193, 193), new(250, 160), new(500, 110)];

    [Fact]
    public void Each_bettor_gets_one_entry_even_when_every_bet_of_theirs_lost()
    {
        List<PlacedBet> bets =
        [
            new(1, 0, BetSide.Blue, 1_000),
            new(1, 2, BetSide.Blue, 500),
            new(2, 1, BetSide.Red, 2_000),
        ];

        var settled = RoundRules.Settle(RoundOutcome.Blue, bets, Quotes);

        // Player 1: 1,000 × 1.93 + 500 × 5.00 = 1,930 + 2,500. Player 2 backed red and gets nothing, but is still named.
        Assert.Equal(4_430, settled.ReturnedByPlayer[1]);
        Assert.Equal(0, settled.ReturnedByPlayer[2]);
        Assert.Equal(3_500, settled.Staked);
        Assert.Equal(4_430, settled.Paid);
        Assert.Equal(-930, settled.HouseNet);
    }

    [Fact]
    public void A_draw_gives_both_sides_their_stakes_back_and_the_house_keeps_nothing()
    {
        List<PlacedBet> bets = [new(1, 0, BetSide.Blue, 1_000), new(2, 0, BetSide.Red, 4_000)];

        var settled = RoundRules.Settle(RoundOutcome.Draw, bets, Quotes);

        Assert.Equal(1_000, settled.ReturnedByPlayer[1]);
        Assert.Equal(4_000, settled.ReturnedByPlayer[2]);
        Assert.Equal(0, settled.HouseNet);
    }

    [Fact]
    public void A_round_nobody_bet_on_settles_to_nothing()
    {
        var settled = RoundRules.Settle(RoundOutcome.Red, [], Quotes);

        Assert.Empty(settled.ReturnedByPlayer);
        Assert.Equal(0, settled.Staked);
        Assert.Equal(0, settled.Paid);
        Assert.Equal(0, settled.HouseNet);
    }

    [Fact]
    public void A_bet_on_a_turn_the_round_does_not_have_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RoundRules.Settle(RoundOutcome.Blue, [new(1, 3, BetSide.Blue, 500)], Quotes));
        Assert.Throws<ArgumentException>(() => RoundRules.Settle(RoundOutcome.Blue, [new(1, 0, BetSide.Blue, 500)], [new(193, 193)]));
    }

    [Fact]
    public void A_stake_over_the_cell_limit_is_refused() => Assert.Throws<ArgumentOutOfRangeException>(
        () => RoundRules.Settle(RoundOutcome.Blue, [new(1, 0, BetSide.Blue, BetAdmission.MostPerCell + 500)], Quotes));

    [Fact]
    public void The_largest_a_round_can_pay_one_player_stays_inside_what_the_client_can_hold()
    {
        // Three cells of the winning side, each at the limit and the cap: 3 × 100,000,000 × 100.
        Assert.Equal(30_000_000_000, RoundRules.MostReturnedInARound);
        Assert.True(RoundRules.MostReturnedInARound <= MoneyLimits.MaxAbsoluteAmount);

        List<PlacedBet> bets =
        [
            new(1, 0, BetSide.Blue, BetAdmission.MostPerCell),
            new(1, 1, BetSide.Blue, BetAdmission.MostPerCell),
            new(1, 2, BetSide.Blue, BetAdmission.MostPerCell),
        ];
        TurnOdds[] capped = [new(Odds.MaxHundredths, 0), new(Odds.MaxHundredths, 0), new(Odds.MaxHundredths, 0)];

        Assert.Equal(RoundRules.MostReturnedInARound, RoundRules.Settle(RoundOutcome.Blue, bets, capped).Paid);
    }
}

/// <summary>What a bet request may add (docs/cong/go88/HOP-DONG-LONG-TU.md §1).</summary>
public sealed class BetAdmissionTests
{
    private static readonly TurnOdds Open = new(193, 250);

    [Theory]
    [InlineData(500, 0)]
    [InlineData(500, 99_999_500)]
    [InlineData(100_000_000, 0)]
    public void A_stake_inside_the_limits_goes_in(long amount, long holding) =>
        Assert.Null(BetAdmission.Check(0, BetSide.Blue, amount, holding, Open));

    [Theory]
    [InlineData(499, 0, BetRefusal.BelowMinimum)]       // under the floor is said first: it is the one the player can act on
    [InlineData(400, 0, BetRefusal.BelowMinimum)]
    [InlineData(750, 0, BetRefusal.Malformed)]          // over the floor but not a whole step: no chip of the client sends it
    [InlineData(500, 99_999_501, BetRefusal.OverLimit)]
    [InlineData(100_000_500, 0, BetRefusal.Malformed)]  // over the cell limit on its own
    [InlineData(0, 0, BetRefusal.Malformed)]
    [InlineData(-500, 0, BetRefusal.Malformed)]
    public void A_stake_outside_them_is_refused_and_says_why(long amount, long holding, BetRefusal refusal) =>
        Assert.Equal(refusal, BetAdmission.Check(0, BetSide.Blue, amount, holding, Open));

    [Fact]
    public void A_shut_cell_takes_nothing()
    {
        Assert.Equal(BetRefusal.CellClosed, BetAdmission.Check(0, BetSide.Blue, 500, 0, new TurnOdds(Odds.Closed, 250)));
        Assert.Equal(BetRefusal.CellClosed, BetAdmission.Check(0, BetSide.Red, 500, 0, new TurnOdds(193, Odds.Closed)));
        Assert.Null(BetAdmission.Check(0, BetSide.Red, 500, 0, new TurnOdds(Odds.Closed, 250)));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    public void A_turn_the_round_does_not_have_is_refused(int turn) =>
        Assert.Equal(BetRefusal.Malformed, BetAdmission.Check(turn, BetSide.Blue, 500, 0, Open));

    [Fact]
    public void A_side_that_is_not_blue_or_red_is_refused() =>
        Assert.Equal(BetRefusal.Malformed, BetAdmission.Check(0, (BetSide)3, 500, 0, Open));

    [Fact]
    public void A_holding_below_zero_is_a_bug_not_a_refusal() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => BetAdmission.Check(0, BetSide.Blue, 500, -1, Open));

    [Fact]
    public void The_chips_the_client_shows_are_all_whole_steps()
    {
        // T595/LongTuController.ts:177 — every chip goes in, and the smallest is the step.
        long[] chips = [500, 1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 5_000_000, 10_000_000];

        Assert.Equal(BetAdmission.LeastStake, chips.Min());
        Assert.All(chips, chip => Assert.Null(BetAdmission.Check(0, BetSide.Blue, chip, 0, Open)));
    }
}

/// <summary>The auto-lose lever (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2; contract §8.3).</summary>
public sealed class AutoLoseTests
{
    private static readonly TurnOdds[] Quotes = [new(193, 193), new(250, 160), new(500, 110)];

    private static readonly RoundOutcome[] Anything = [RoundOutcome.Blue, RoundOutcome.Red, RoundOutcome.Draw];

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(-1, 0, false)]
    [InlineData(100, 99, true)]
    [InlineData(100, 0, true)]
    [InlineData(30, 29, true)]
    [InlineData(30, 30, false)]
    public void A_percentage_strikes_on_a_roll_under_it(int percent, int roll, bool strikes) =>
        Assert.Equal(strikes, AutoLose.Strikes(percent, roll));

    [Fact]
    public void The_house_keeps_most_on_the_side_it_owes_least()
    {
        // Everything is on blue, so red pays nothing at all; a draw would hand all of it back.
        List<PlacedBet> bets = [new(1, 0, BetSide.Blue, 10_000), new(2, 1, BetSide.Blue, 10_000)];

        Assert.Equal([RoundOutcome.Red], AutoLose.Worst(bets, Quotes, Anything));
    }

    [Fact]
    public void A_draw_can_be_the_worst_of_the_three()
    {
        // Even money both ways: a draw hands back 20,000, while either side costs more than that.
        List<PlacedBet> bets = [new(1, 2, BetSide.Blue, 10_000), new(2, 2, BetSide.Red, 10_000)];
        TurnOdds[] quotes = [new(193, 193), new(193, 193), new(300, 300)];

        Assert.Equal([RoundOutcome.Draw], AutoLose.Worst(bets, quotes, Anything));
    }

    [Fact]
    public void Outcomes_the_round_cannot_reach_are_never_chosen()
    {
        // Red pays least, but the last cards cannot make red win: the lever takes the best of what is left.
        List<PlacedBet> bets = [new(1, 0, BetSide.Blue, 10_000)];

        Assert.Equal([RoundOutcome.Draw], AutoLose.Worst(bets, Quotes, [RoundOutcome.Blue, RoundOutcome.Draw]));
    }

    [Fact]
    public void A_round_with_no_bets_leaves_every_reachable_outcome_tied_and_draws_one_evenly()
    {
        Assert.Equal(Anything, AutoLose.Worst([], Quotes, Anything));

        var source = new ScriptedSource(2);

        Assert.Equal(RoundOutcome.Draw, AutoLose.Worst([], Quotes, Anything, source));
        Assert.Equal([3], source.Bounds);
    }

    [Fact]
    public void A_round_that_can_end_no_way_at_all_is_a_bug() =>
        Assert.Throws<ArgumentException>(() => AutoLose.Worst([], Quotes, []));
}

/// <summary>A round's rhythm (docs/cong/go88/HOP-DONG-LONG-TU.md §4).</summary>
public sealed class RoundScheduleTests
{
    [Fact]
    public void The_games_round_is_three_turns_of_fifteen_seconds_then_fifteen_more()
    {
        var schedule = RoundSchedule.Game;

        Assert.Equal(TimeSpan.FromSeconds(15), schedule.Turn);
        Assert.Equal(TimeSpan.FromSeconds(2), schedule.Denies);
        Assert.Equal(TimeSpan.FromSeconds(45), schedule.Betting);
        Assert.Equal(TimeSpan.FromSeconds(45), schedule.Settles);
        Assert.Equal(TimeSpan.FromSeconds(43), schedule.Closes);
        Assert.Equal(TimeSpan.FromSeconds(60), schedule.Ends);
    }

    [Theory]
    [InlineData(0, 0, 13)]
    [InlineData(1, 15, 28)]
    [InlineData(2, 30, 43)]
    public void Each_turn_opens_on_the_quarter_minute_and_takes_bets_until_two_seconds_before_the_next(
        int turn, int opens, int closes)
    {
        Assert.Equal(TimeSpan.FromSeconds(opens), RoundSchedule.Game.OpensTurn(turn));
        Assert.Equal(TimeSpan.FromSeconds(closes), RoundSchedule.Game.ClosesTurn(turn));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(14, 0)]
    [InlineData(15, 1)]
    [InlineData(44, 2)]
    [InlineData(45, null)]
    [InlineData(59, null)]
    [InlineData(-1, null)]
    public void The_turn_running_is_the_one_the_clock_is_inside(int second, int? turn) =>
        Assert.Equal(turn, RoundSchedule.Game.TurnAt(TimeSpan.FromSeconds(second)));

    [Fact]
    public void A_turn_the_round_does_not_have_has_no_time_of_its_own()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RoundSchedule.Game.OpensTurn(RoundRules.Turns));
        Assert.Throws<ArgumentOutOfRangeException>(() => RoundSchedule.Game.OpensTurn(-1));
    }

    [Theory]
    [InlineData(0, 2, 10, 5)]       // a turn of no length
    [InlineData(15, 0, 10, 5)]      // nothing denied
    [InlineData(15, 15, 10, 5)]     // the whole turn denied
    [InlineData(15, 2, 0, 5)]       // no result shown
    [InlineData(15, 2, 10, 0)]      // no wait
    public void A_schedule_that_does_not_hold_together_is_refused(int turn, int denies, int shows, int waits) =>
        Assert.Throws<ArgumentException>(() => new RoundSchedule(
            TimeSpan.FromSeconds(turn), TimeSpan.FromSeconds(denies), TimeSpan.FromSeconds(shows), TimeSpan.FromSeconds(waits)));
}
