using static Games.Poker.Tests.TestCards;

namespace Games.Poker.Tests;

/// <summary>Rounds played move by move — each a rule of docs/THIET-KE-POKER.md §3 seen to hold.</summary>
public sealed class RoundTests
{
    private const string Board = "2♣ 7♦ 9♥ J♠ 4♣";

    [Fact]
    public void The_seat_after_the_button_posts_the_small_blind_the_next_the_big_and_the_one_after_acts_first()
    {
        var start = Round.Start(Setup(DealOf(Board, "A♠ A♦", "K♠ K♦", "Q♠ Q♦"), stake: 100, chips: 10_000, button: 0));
        var state = start.State;

        Assert.Equal((1, 2), (state.Setup.SmallBlindSeat, state.Setup.BigBlindSeat));
        Assert.Equal([0L, 100L, 200L], state.Seats.Select(s => s.Committed));
        Assert.Equal((200L, 0), (state.MaxBet, state.TurnSeat));
        Assert.Empty(state.Board);
        var dealt = Assert.IsType<RoundDealt>(Assert.Single(start.Events));
        Assert.Equal((0, 1, 2, 0), (dealt.Button, dealt.SmallBlindSeat, dealt.BigBlindSeat, dealt.TurnSeat));
    }

    [Fact]
    public void Two_seats_the_button_is_the_small_blind_acts_first_before_the_flop_and_last_after()
    {
        var state = Started(DealOf(Board, "A♠ A♦", "K♠ K♦"), stake: 100, chips: 10_000, button: 0);
        Assert.Equal((0, 1, 0), (state.Setup.SmallBlindSeat, state.Setup.BigBlindSeat, state.TurnSeat));

        state = Do(state, 0, Move.Call);
        Assert.Equal(1, state.TurnSeat); // the big blind's option
        var flop = Round.Apply(state, 1, Move.Check);
        var street = Assert.IsType<StreetDealt>(Assert.Single(flop.Events));
        Assert.Equal((Street.Flop, 1), (street.Street, street.TurnSeat));
        Assert.Equal(Cs("2♣ 7♦ 9♥"), street.Board);
        Assert.Equal([400L], street.Pots);
        Assert.Equal((SeatAction.Check, 200L), (street.Closing!.Value.Action, street.Closing.Value.StreetBet));
    }

    [Fact]
    public void The_big_blind_may_raise_when_the_others_only_called_and_they_must_answer_it()
    {
        var state = Started(DealOf(Board, "A♠ A♦", "K♠ K♦", "Q♠ Q♦"), stake: 100, chips: 10_000, button: 0);
        state = Do(state, 0, Move.Call);
        state = Do(state, 1, Move.Call);
        Assert.Equal((2, new RaiseRange(100, 9_800)), (state.TurnSeat!.Value, Round.RaiseRange(state, 2)!.Value));

        state = Do(state, 2, Move.Raise(300));
        Assert.Equal((500L, 0), (state.MaxBet, state.TurnSeat));
        state = Do(state, 0, Move.Call);
        state = Do(state, 1, Move.Call);
        Assert.Equal((Street.Flop, 1), (state.Street, state.TurnSeat));
        Assert.All(state.Seats, s => Assert.Equal((0L, 500L, SeatAction.None), (s.StreetBet, s.Committed, s.Action)));
    }

    [Fact]
    public void A_refused_move_changes_nothing()
    {
        var state = Started(DealOf(Board, "A♠ A♦", "K♠ K♦", "Q♠ Q♦"), stake: 100, chips: 10_000, button: 0);
        foreach (var (seat, move, why) in new (int, Move, MoveRefusal)[]
        {
            (1, Move.Call, MoveRefusal.NotYourTurn),
            (0, Move.Check, MoveRefusal.MustCallOrFold),
            (0, Move.Raise(99), MoveRefusal.RaiseOutOfRange),
            (0, Move.Raise(9_801), MoveRefusal.RaiseOutOfRange),
            (7, Move.Fold, MoveRefusal.NotInRound),
        })
        {
            var refused = Round.Apply(state, seat, move);
            Assert.Equal(why, refused.Refusal);
            Assert.Same(state, refused.State);
            Assert.Empty(refused.Events);
        }
    }

    [Fact]
    public void An_all_in_that_raises_by_less_than_the_stake_leaves_the_raising_open_as_the_client_does()
    {
        // Seat 1 has 250 left after the flop; the others plenty.
        var chips = new Dictionary<int, long> { [0] = 10_000, [1] = 450, [2] = 10_000 };
        var state = Started(DealOf(Board, "A♠ A♦", "K♠ K♦", "Q♠ Q♦"), stake: 100, chips: 0, button: 0, chipsBySeat: chips);
        state = Do(state, 0, Move.Call);
        state = Do(state, 1, Move.Call);
        state = Do(state, 2, Move.Check);
        Assert.Equal((Street.Flop, 1), (state.Street, state.TurnSeat));

        state = Do(state, 1, Move.Check);
        state = Do(state, 2, Move.Raise(200));
        state = Do(state, 0, Move.Call);
        Assert.Equal(new RaiseRange(50, 50), Round.RaiseRange(state, 1)); // all it has: 50 above the call
        state = Do(state, 1, Move.Raise(50));
        Assert.Equal((250L, SeatAction.AllIn), (state.MaxBet, state.SeatOf(1).Action));

        // Seats 2 and 0 acted at 200 and the all-in raised by 50 only: each may still raise, as its page offers it "Tố" (R10,
        // the owner's choice of 2026-10-29) — the stake at least, what the other still able to answer has after a call at most.
        Assert.Equal(new RaiseRange(100, 9_550), Round.RaiseRange(state, 2));
        state = Do(state, 2, Move.Raise(100));
        Assert.Equal((350L, 0), (state.MaxBet, state.TurnSeat));
        Assert.Equal(new RaiseRange(100, 9_450), Round.RaiseRange(state, 0));
        state = Do(state, 0, Move.Call);

        // The street closes: the all-in seat has nothing to say; the turn opens with the first seat after the button that can bet.
        Assert.Equal((Street.Turn, 2), (state.Street, state.TurnSeat));
        // The all-in seat contests the main pot alone up to its 450; the raise above it is a side pot of the other two.
        Assert.Equal([1_350L, 200L], Round.Pots(state));
    }

    [Fact]
    public void A_raise_goes_no_higher_than_what_the_richest_other_seat_still_in_could_answer()
    {
        // Seat 1 (the big blind) has 1,000 in all: after a call of 200 it could answer 800 more, so nobody raises above that.
        var chips = new Dictionary<int, long> { [0] = 10_000, [1] = 1_000 };
        var state = Started(DealOf(Board, "A♠ A♦", "K♠ K♦"), stake: 100, chips: 0, button: 0, chipsBySeat: chips);

        Assert.Equal(new RaiseRange(100, 800), Round.RaiseRange(state, 0));
        Assert.Equal(MoveRefusal.RaiseOutOfRange, Round.Apply(state, 0, Move.Raise(801)).Refusal);
        state = Do(state, 0, Move.Raise(800));
        Assert.Null(Round.RaiseRange(state, 1)); // nobody left to answer a raise of the big blind
    }

    [Fact]
    public void A_big_blind_short_of_two_stakes_is_all_in_and_the_others_still_call_the_full_big_blind()
    {
        var chips = new Dictionary<int, long> { [0] = 10_000, [1] = 10_000, [2] = 150 };
        var state = Started(DealOf(Board, "A♠ A♦", "K♠ K♦", "Q♠ Q♦"), stake: 100, chips: 0, button: 0, chipsBySeat: chips);

        Assert.Equal((150L, SeatAction.None, true), (state.SeatOf(2).Committed, state.SeatOf(2).Action, state.SeatOf(2).IsAllIn));
        Assert.Equal((200L, 0), (state.MaxBet, state.TurnSeat));
        state = Do(state, 0, Move.Call);
        Assert.Equal(200L, state.SeatOf(0).StreetBet);
    }

    [Fact]
    public void When_the_blinds_put_everybody_all_in_nobody_acts_and_the_board_runs_out_street_by_street()
    {
        var chips = new Dictionary<int, long> { [0] = 100, [1] = 200 };
        var start = Round.Start(Setup(DealOf(Board, "A♠ A♦", "K♠ K♦"), stake: 100, chips: 0, button: 0, chipsBySeat: chips));
        var state = start.State;
        Assert.Equal((RoundPhase.RunOut, (int?)null), (state.Phase, state.TurnSeat));
        Assert.Null(Assert.IsType<RoundDealt>(Assert.Single(start.Events)).TurnSeat);
        Assert.Equal(MoveRefusal.NoBetting, Round.Apply(state, 1, Move.Check).Refusal);

        foreach (var (street, cards) in new[] { (Street.Flop, 3), (Street.Turn, 4), (Street.River, 5) })
        {
            var turned = Round.RunOut(state);
            var dealt = Assert.IsType<StreetDealt>(Assert.Single(turned.Events));
            Assert.Equal((street, cards, (int?)null, (LastMove?)null), (dealt.Street, dealt.Board.Length, dealt.TurnSeat, dealt.Closing));
            Assert.Equal([200L, 100L], dealt.Pots); // the big blind's chip above the small blind's is a pot of its own
            state = turned.State;
        }

        var end = Round.RunOut(state);
        var outcome = Assert.IsType<RoundFinished>(Assert.Single(end.Events)).Outcome;
        Assert.True(outcome.Showdown);
        Assert.Equal(Cs(Board), outcome.Board);
        Assert.Equal([100L, -100L], outcome.Seats.Select(s => s.Net)); // aces win the main pot; the side pot goes back
        Assert.Equal([0, 1], outcome.Pots[0].Contenders);
        Assert.Equal([1], outcome.Pots[1].Winners);
    }

    [Fact]
    public void An_all_in_called_before_the_flop_turns_the_flop_in_the_same_step_and_the_rest_runs_out()
    {
        var state = Started(DealOf(Board, "A♠ A♦", "K♠ K♦"), stake: 100, chips: 1_000, button: 0);
        state = Do(state, 0, Move.Raise(800));
        var called = Round.Apply(state, 1, Move.Call);

        var dealt = Assert.IsType<StreetDealt>(Assert.Single(called.Events));
        Assert.Equal((Street.Flop, (int?)null), (dealt.Street, dealt.TurnSeat));
        Assert.Equal((1, SeatAction.AllIn, 1_000L, 0L), (dealt.Closing!.Value.Seat, dealt.Closing.Value.Action, dealt.Closing.Value.StreetBet, dealt.Closing.Value.Remaining));
        Assert.Equal(RoundPhase.RunOut, called.State.Phase);
    }

    [Fact]
    public void A_seat_left_alone_takes_everything_nothing_is_shown_and_no_more_of_the_board_is_turned()
    {
        var state = Started(DealOf(Board, "A♠ A♦", "K♠ K♦", "Q♠ Q♦"), stake: 100, chips: 10_000, button: 0, rakeBasisPoints: 200);
        state = Do(state, 0, Move.Fold);
        var end = Round.Apply(state, 1, Move.Fold);

        var outcome = Assert.IsType<RoundFinished>(Assert.Single(end.Events)).Outcome;
        Assert.False(outcome.Showdown);
        Assert.Empty(outcome.Shown);
        Assert.Empty(outcome.Board);
        Assert.Equal((300L, 100L, 2L), (outcome.Pots.Single().Amount, outcome.Collected, outcome.Rake));
        Assert.Equal([0L, -100L, 98L], outcome.Seats.Select(s => s.Net));
        Assert.Equal((1, SeatAction.Fold), (outcome.LastMove!.Value.Seat, outcome.LastMove.Value.Action));
    }

    [Fact]
    public void A_seat_that_folded_is_told_so()
    {
        var state = Started(DealOf(Board, "A♠ A♦", "K♠ K♦", "Q♠ Q♦"), stake: 100, chips: 10_000, button: 0);
        state = Do(state, 0, Move.Fold);
        Assert.Equal(MoveRefusal.Folded, Round.Apply(state, 0, Move.Call).Refusal);
    }

    [Fact]
    public void The_machine_checks_when_it_may_and_folds_otherwise()
    {
        var state = Started(DealOf(Board, "A♠ A♦", "K♠ K♦", "Q♠ Q♦"), stake: 100, chips: 10_000, button: 0);
        Assert.Equal(Move.Fold, Round.TimeoutMove(state));
        state = Do(state, 0, Move.Call);
        state = Do(state, 1, Move.Call);
        Assert.Equal(Move.Check, Round.TimeoutMove(state));
    }

    [Fact]
    public void A_seat_sees_its_own_hole_and_only_the_board_its_streets_turned()
    {
        var state = Started(DealOf(Board, "A♠ A♦", "K♠ K♦", "Q♠ Q♦"), stake: 100, chips: 10_000, button: 0);
        state = Do(state, 0, Move.Call);
        state = Do(state, 1, Move.Call);
        state = Do(state, 2, Move.Check);

        var view = Round.ViewOf(state, 1);
        Assert.Equal(Hole("K♠ K♦"), view.Hole);
        Assert.Equal(Cs("2♣ 7♦ 9♥"), view.Board);
        Assert.Equal([0, 2], view.Others.Select(o => o.Seat));
        Assert.Equal([600L], view.Pots);
        Assert.Equal((0, 1, 2), (view.Button, view.SmallBlindSeat, view.BigBlindSeat));
        Assert.Equal(new RaiseRange(100, 9_800), view.RaiseRange);
    }
}
