using Games.XiTo.CappedFourStreets;
using static Games.XiTo.Tests.TestCards;

namespace Games.XiTo.Tests;

/// <summary>
/// One deal, played every way the rules allow. Seat 0 holds nothing (A K 9 8 7), seat 1 a pair of kings, seat 2 two pairs
/// (queens and jacks): each seat's five cards in the order it gets them — two at the deal, then one a street.
/// </summary>
public sealed class RoundTests
{
    private const long Stake = 100;
    private const long Chips = 10_000;

    private static readonly Deal ThreeSeats = DealOf(
        "A♠ 7♣ K♠ 9♦ 8♥",
        "K♥ 10♣ K♦ 8♦ 7♦",
        "Q♠ J♣ Q♥ J♦ 10♥");

    [Fact]
    public void The_deal_takes_the_ante_and_shows_each_seat_its_two_first_cards_only()
    {
        var start = Round.Start(new RoundSetup(CappedFourStreetsRules.Rules, ThreeSeats, ThreeSeats.SeatNumbers.ToDictionary(s => s, _ => Chips), Stake, 0));
        var state = start.State;
        Assert.Equal(RoundPhase.Reveal, state.Phase);
        Assert.Equal(1, state.Street);
        Assert.Null(state.TurnSeat);
        Assert.Equal(Stake, state.MaxBet);
        Assert.All(state.Seats, s => Assert.Equal((Stake, Stake, Chips - Stake), (s.Committed, s.StreetBet, s.Remaining)));

        var dealt = Assert.IsType<RoundDealt>(Assert.Single(start.Events));
        Assert.Equal(Stake, dealt.Ante);
        Assert.Equal(
            [new FirstCards(0, C("A♠"), C("7♣")), new FirstCards(1, C("K♥"), C("10♣")), new FirstCards(2, C("Q♠"), C("J♣"))],
            dealt.Cards);
    }

    [Fact]
    public void A_seat_chooses_one_of_its_two_first_cards_and_nobody_learns_which_until_all_chose()
    {
        var state = Started(ThreeSeats, Stake, Chips);
        Assert.Equal(MoveRefusal.Revealing, Round.Apply(state, 0, Move.Check).Refusal);
        Assert.Equal(MoveRefusal.CardNotHeld, Round.Reveal(state, 0, C("K♥").Code).Refusal);   // another seat's
        Assert.Equal(MoveRefusal.CardNotHeld, Round.Reveal(state, 0, C("K♠").Code).Refusal);   // its card of the second street
        Assert.Equal(MoveRefusal.CardNotHeld, Round.Reveal(state, 0, 4).Refusal);               // a two: no card of the deck
        Assert.Equal(MoveRefusal.NotInRound, Round.Reveal(state, 7, C("A♠").Code).Refusal);

        var chosen = Round.Reveal(state, 0, C("7♣").Code);
        Assert.Equal(new RevealChosen(0), Assert.Single(chosen.Events));
        Assert.Equal(MoveRefusal.AlreadyRevealed, Round.Reveal(chosen.State, 0, C("A♠").Code).Refusal);

        state = Reveal(chosen.State, 1, C("K♥"));
        var last = Round.Reveal(state, 2, C("Q♠").Code);
        Assert.Equal(2, last.Events.Length);
        var turned = Assert.IsType<CardsRevealed>(last.Events[1]);
        Assert.Equal([new RevealedCard(0, C("7♣"), false), new RevealedCard(1, C("K♥"), false), new RevealedCard(2, C("Q♠"), false)], turned.Cards);

        // The best card face up bets first: K♥.
        Assert.Equal(1, turned.FirstSeat);
        Assert.Equal((RoundPhase.Betting, 1, (int?)1), (last.State.Phase, last.State.Street, last.State.TurnSeat));
        Assert.Equal(MoveRefusal.NotRevealing, Round.Reveal(last.State, 0, C("A♠").Code).Refusal);
        Assert.Equal(C("A♠"), last.State.SeatOf(0).Hole);
    }

    [Fact]
    public void When_the_time_to_choose_runs_out_the_machine_turns_up_the_lower_card()
    {
        var state = Reveal(Started(ThreeSeats, Stake, Chips), 0, C("A♠"));
        var timedOut = Round.RevealTimeout(state);
        Assert.True(timedOut.Accepted);
        var turned = Assert.IsType<CardsRevealed>(timedOut.Events[^1]);
        Assert.Equal([new RevealedCard(0, C("A♠"), false), new RevealedCard(1, C("10♣"), true), new RevealedCard(2, C("J♣"), true)], turned.Cards);
        Assert.Equal(0, turned.FirstSeat);
        Assert.Throws<InvalidOperationException>(() => Round.RevealTimeout(timedOut.State));
    }

    [Fact]
    public void A_street_ends_when_every_seat_has_the_streets_bet_and_the_next_card_goes_face_up()
    {
        var state = RevealFirst(Started(ThreeSeats, Stake, Chips, rakeBasisPoints: 200));
        Assert.Equal(0, state.TurnSeat);   // A♠ face up

        // The ante is the first street's bet: everybody may check.
        state = Do(state, 0, Move.Check);
        state = Do(state, 1, Move.Call);   // nothing to call: a check
        Assert.Equal(SeatAction.Check, state.SeatOf(1).Action);
        var closing = Round.Apply(state, 2, Move.Check);

        var street = Assert.IsType<StreetDealt>(Assert.Single(closing.Events));
        Assert.Equal(new LastMove(2, SeatAction.Check, Stake, Chips - Stake, false), street.Closing);
        Assert.Equal(2, street.Street);
        Assert.Equal(
            [Cs("A♠ K♠"), Cs("K♥ K♦"), Cs("Q♠ Q♥")],
            street.Seats.Select(s => s.UpCards));
        Assert.All(street.Seats, s => Assert.Equal(Chips - Stake, s.Remaining));
        Assert.Equal([new PotSoFar(0, 3 * Stake)], street.Pots);

        // A pair of kings face up bets first.
        Assert.Equal(1, street.FirstSeat);
        var next = closing.State;
        Assert.Equal((2, 0L, (int?)1), (next.Street, next.MaxBet, next.TurnSeat));
        Assert.All(next.Seats, s => Assert.Equal((0L, false, SeatAction.None), (s.StreetBet, s.HasActed, s.Action)));
    }

    [Fact]
    public void A_raise_adds_one_to_twenty_stakes_above_the_call_or_exactly_everything_anybody_could_answer()
    {
        var state = CallAround(RevealFirst(Started(ThreeSeats, Stake, Chips)));
        Assert.Equal(1, state.TurnSeat);
        Assert.Equal(new RaiseRange(Stake, 20 * Stake, Chips - Stake), Round.RaiseRange(state, 1));
        Assert.Null(Round.RaiseRange(state, 2));

        Assert.Equal(MoveRefusal.RaiseOutOfRange, Round.Apply(state, 1, Move.Raise(Stake - 1)).Refusal);
        Assert.Equal(MoveRefusal.RaiseOutOfRange, Round.Apply(state, 1, Move.Raise((20 * Stake) + 1)).Refusal);
        Assert.Equal(MoveRefusal.RaiseOutOfRange, Round.Apply(state, 1, Move.Raise(Chips - Stake - 1)).Refusal);
        Assert.Equal(MoveRefusal.RaiseOutOfRange, Round.Apply(state, 1, Move.Raise(0)).Refusal);
        Assert.True(Round.Apply(state, 1, Move.Raise(20 * Stake)).Accepted);
        Assert.True(Round.Apply(state, 1, Move.Raise(Stake + 1)).Accepted);

        var allIn = Do(state, 1, Move.Raise(Chips - Stake));
        Assert.Equal(SeatAction.AllIn, allIn.SeatOf(1).Action);
        Assert.Equal((Chips - Stake, 0L), (allIn.MaxBet, allIn.SeatOf(1).Remaining));
        Assert.Null(Round.RaiseRange(allIn, 2));   // nobody could answer more
    }

    [Fact]
    public void The_cap_of_the_raise_is_what_the_richest_other_seat_still_in_could_answer()
    {
        var state = CallAround(RevealFirst(Started(ThreeSeats, Stake, 0, chipsBySeat: new Dictionary<int, long> { [0] = 1_000, [1] = 50_000, [2] = 600 })));
        // Seat 1 after the call has 49,900; the others 900 and 500: everything anybody could answer is 900, below 20 stakes.
        Assert.Equal(new RaiseRange(Stake, 900, 900), Round.RaiseRange(state, 1));
    }

    [Fact]
    public void A_seat_below_the_streets_bet_must_call_raise_or_fold_and_a_folded_seat_acts_no_more()
    {
        var state = CallAround(RevealFirst(Started(ThreeSeats, Stake, Chips)));
        state = Do(state, 1, Move.Raise(400));
        Assert.Equal(MoveRefusal.MustCallOrFold, Round.Apply(state, 2, Move.Check).Refusal);
        state = Do(state, 2, Move.Fold);
        Assert.Equal(MoveRefusal.Folded, Round.Apply(state, 2, Move.Call).Refusal);
        Assert.Equal(MoveRefusal.NotYourTurn, Round.Apply(state, 1, Move.Call).Refusal);
        var closing = Round.Apply(state, 0, Move.Call);

        var street = Assert.IsType<StreetDealt>(Assert.Single(closing.Events));
        Assert.Equal(new LastMove(0, SeatAction.Call, 400, Chips - 500, false), street.Closing);
        Assert.Equal([0, 1], street.Seats.Select(s => s.Seat));
        Assert.Equal([new PotSoFar(0, 500 + 500 + 100)], street.Pots);
        Assert.Equal(1, street.FirstSeat);   // K♥ K♦ 8♦ over A♠ K♠ 9♦
        Assert.Equal(SeatAction.Fold, closing.State.SeatOf(2).Action);
    }

    [Fact]
    public void A_seat_left_alone_takes_everything_and_shows_nothing()
    {
        var state = RevealFirst(Started(ThreeSeats, Stake, Chips));
        state = Do(state, 0, Move.Raise(400));
        state = Do(state, 1, Move.Fold);
        var last = Round.Apply(state, 2, Move.Fold);

        var outcome = Assert.IsType<RoundFinished>(Assert.Single(last.Events)).Outcome;
        Assert.False(outcome.Showdown);
        Assert.Empty(outcome.Shown);
        Assert.Equal(new LastMove(2, SeatAction.Fold, Stake, Chips - Stake, false), outcome.LastMove);
        var pot = Assert.Single(outcome.Pots);
        Assert.Equal((700L, 0, 200L), (pot.Amount, pot.Winner, pot.Take));
        Assert.Equal([200L, -100L, -100L], outcome.Seats.Select(s => s.Net));
    }

    [Fact]
    public void After_the_fourth_street_the_hands_are_shown_hole_card_first_and_the_best_takes_the_pot()
    {
        var state = RevealFirst(Started(ThreeSeats, Stake, Chips, rakeBasisPoints: 200));
        for (var street = 1; street <= Round.Streets; street++)
        {
            Assert.Equal(street, state.Street);
            state = CallAround(state);
        }

        var outcome = state.Outcome!;
        Assert.True(outcome.Showdown);
        Assert.Equal(
            [Cs("7♣ A♠ K♠ 9♦ 8♥"), Cs("10♣ K♥ K♦ 8♦ 7♦"), Cs("J♣ Q♠ Q♥ J♦ 10♥")],
            outcome.Shown.Select(s => s.Cards));
        var pot = Assert.Single(outcome.Pots);
        Assert.Equal((300L, 2, 200L, 4L), (pot.Amount, pot.Winner, pot.Take, pot.Rake));
        Assert.Equal([-100L, -100L, 196L], outcome.Seats.Select(s => s.Net));
        Assert.Equal(0, outcome.Seats.Sum(s => s.Net) + outcome.Rake);
    }

    [Fact]
    public void Once_fewer_than_two_seats_can_bet_the_cards_left_are_dealt_out_and_shown()
    {
        var state = RevealFirst(Started(ThreeSeats, Stake, 0, chipsBySeat: new Dictionary<int, long> { [0] = 300, [1] = Chips, [2] = Chips }));
        state = Do(state, 0, Move.Raise(200));   // A♠ face up opens: 300 in, all its chips
        Assert.Equal(SeatAction.AllIn, state.SeatOf(0).Action);
        state = Do(state, 1, Move.Fold);
        var last = Round.Apply(state, 2, Move.Call);

        var outcome = Assert.IsType<RoundFinished>(Assert.Single(last.Events)).Outcome;
        Assert.True(outcome.Showdown);
        Assert.Equal(1, last.State.Street);
        Assert.Equal([Cs("7♣ A♠ K♠ 9♦ 8♥"), Cs("J♣ Q♠ Q♥ J♦ 10♥")], outcome.Shown.Select(s => s.Cards));
        var pot = Assert.Single(outcome.Pots);
        Assert.Equal((700L, 2), (pot.Amount, pot.Winner));
    }

    [Fact]
    public void When_nobody_can_bet_after_the_ante_the_hands_are_shown_at_once()
    {
        var state = Started(ThreeSeats, Stake, 0, chipsBySeat: new Dictionary<int, long> { [0] = Stake, [1] = Stake, [2] = Chips });
        state = Reveal(state, 0, C("A♠"));
        state = Reveal(state, 1, C("K♥"));
        var last = Round.Reveal(state, 2, C("Q♠").Code);

        Assert.Equal(3, last.Events.Length);
        Assert.Null(Assert.IsType<CardsRevealed>(last.Events[1]).FirstSeat);
        var outcome = Assert.IsType<RoundFinished>(last.Events[2]).Outcome;
        Assert.Null(outcome.LastMove);
        Assert.Equal(3, outcome.Shown.Length);
        Assert.Equal(2, Assert.Single(outcome.Pots).Winner);
    }

    [Fact]
    public void The_best_cards_face_up_of_a_seat_that_cannot_bet_do_not_open_the_street()
    {
        var state = Started(ThreeSeats, Stake, 0, chipsBySeat: new Dictionary<int, long> { [0] = Chips, [1] = Stake, [2] = Chips });
        state = Reveal(state, 0, C("7♣"));
        state = Reveal(state, 1, C("K♥"));
        var last = Round.Reveal(state, 2, C("Q♠").Code);
        Assert.Equal(2, Assert.IsType<CardsRevealed>(last.Events[1]).FirstSeat);
    }

    [Fact]
    public void The_machine_checks_when_it_has_the_streets_bet_and_folds_otherwise()
    {
        var state = RevealFirst(Started(ThreeSeats, Stake, Chips));
        Assert.Equal(Move.Check, Round.TimeoutMove(state));
        state = Do(state, 0, Move.Raise(Stake));
        Assert.Equal(Move.Fold, Round.TimeoutMove(state));
    }

    [Fact]
    public void A_seat_sees_its_own_cards_dealt_so_far_and_of_the_others_only_their_cards_face_up()
    {
        var state = Reveal(Started(ThreeSeats, Stake, Chips), 0, C("7♣"));
        var choosing = Round.ViewOf(state, 0);
        Assert.Equal(Cs("A♠ 7♣"), choosing.Dealt);
        Assert.Equal((C("7♣"), C("A♠")), (choosing.Revealed!.Value, choosing.Hole!.Value));
        Assert.All(choosing.Others, o => Assert.Empty(o.UpCards));   // seat 1 and 2 have not chosen, and nothing is turned
        Assert.Empty(choosing.Pots);

        state = Reveal(state, 1, C("K♥"));
        state = Reveal(state, 2, C("Q♠"));
        state = CallAround(state);
        var view = Round.ViewOf(state, 0);
        Assert.Equal(Cs("A♠ 7♣ K♠"), view.Dealt);   // never the card of the third street
        Assert.Equal(Cs("7♣ K♠"), view.UpCards);
        Assert.Equal([Cs("K♥ K♦"), Cs("Q♠ Q♥")], view.Others.Select(o => o.UpCards));
        Assert.Equal([new PotSoFar(0, 300)], view.Pots);
        Assert.Equal(1, view.TurnSeat);
        Assert.Null(view.RaiseRange);
        Assert.NotNull(Round.ViewOf(state, 1).RaiseRange);
    }

    [Fact]
    public void A_refusal_changes_nothing()
    {
        var state = RevealFirst(Started(ThreeSeats, Stake, Chips));
        foreach (var (seat, move) in new[] { (1, Move.Check), (0, Move.Raise(1)), (0, Move.Raise(1_000_000)), (5, Move.Fold) })
        {
            var refused = Round.Apply(state, seat, move);
            Assert.False(refused.Accepted);
            Assert.Same(state, refused.State);
            Assert.Empty(refused.Events);
        }
    }
}
