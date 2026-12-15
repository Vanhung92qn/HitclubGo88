using System.Collections.Immutable;
using Games.Lieng.OneBettingRound;
using static Games.Lieng.Tests.TestCards;

namespace Games.Lieng.Tests;

/// <summary>
/// A round, move by move: the ante, the squeeze, the turn, every move and every refusal, each from the rule sheet
/// (lc_lieng.png, "CÁC LỰA CHỌN CỦA NGƯỜI CHƠI TẠI VÒNG CƯỢC") or the owner's decisions (docs/THIET-KE-LIENG.md §3).
/// </summary>
public sealed class RoundTests
{
    private const long Stake = 100;

    // Weakest to strongest: two points, a straight, a triple.
    private const string Weak = "2♠ 3♣ 7♦";
    private const string Middle = "Q♠ K♠ A♠";
    private const string Strong = "A♦ A♥ A♣";

    [Fact]
    public void Every_seat_puts_the_ante_in_and_the_cards_are_looked_at_before_anybody_bets()
    {
        var start = Round.Start(new RoundSetup(OneBettingRoundRules.Rules, DealOf(Weak, Strong), new Dictionary<int, long> { [0] = 1_000, [1] = 500 }, Stake, 0, firstSeat: 1));

        Assert.Equal(RoundPhase.Squeeze, start.State.Phase);
        Assert.Null(start.State.TurnSeat);
        Assert.Equal(Stake, start.State.MaxBet);
        Assert.All(start.State.Seats, s => Assert.Equal(Stake, s.Bet));
        Assert.Equal([900L, 400L], start.State.Seats.Select(s => s.Remaining));
        var dealt = Assert.IsType<RoundDealt>(Assert.Single(start.Events));
        Assert.Equal(Stake, dealt.Ante);

        // Nobody bets in the squeeze — the one who will bet first neither.
        var early = Round.Apply(start.State, 1, Move.Check);
        Assert.Equal(MoveRefusal.BettingNotOpen, early.Refusal);
        Assert.Same(start.State, early.State);
        Assert.Empty(early.Events);
    }

    [Fact]
    public void The_betting_opens_with_the_seat_that_bets_first()
    {
        var state = Started(DealOf(Weak, Middle, Strong), Stake, 1_000, firstSeat: 2);

        var opened = Round.OpenBetting(state);

        Assert.Equal(2, opened.State.TurnSeat);
        Assert.Equal(RoundPhase.Betting, opened.State.Phase);
        Assert.Equal(2, Assert.IsType<BettingOpened>(Assert.Single(opened.Events)).TurnSeat);
        Assert.Throws<InvalidOperationException>(() => Round.OpenBetting(opened.State));
    }

    [Fact]
    public void Checks_all_around_end_the_betting_and_the_best_hand_takes_the_antes()
    {
        var state = Open(Started(DealOf(Weak, Middle, Strong), Stake, 1_000, firstSeat: 1, rakeBasisPoints: 200));
        state = Do(state, 1, Move.Check);
        state = Do(state, 2, Move.Check);
        var last = Round.Apply(state, 0, Move.Check);

        var outcome = Assert.IsType<RoundFinished>(Assert.Single(last.Events)).Outcome;
        Assert.True(outcome.Showdown);
        var pot = Assert.Single(outcome.Pots);
        Assert.Equal((300L, 2, 200L, 4L), (pot.Amount, pot.Winner, pot.Take, pot.Rake));
        Assert.Equal([-100L, -100L, 196L], outcome.Seats.Select(s => s.Net));
        Assert.Equal(4, outcome.Rake);
        Assert.Equal(new LastMove(0, SeatAction.Check, Stake, 900, ByMachine: false), outcome.LastMove);
        Assert.Equal([0, 1, 2], outcome.Shown.Select(s => s.Seat));
    }

    [Fact]
    public void A_raise_asks_every_other_seat_again_and_a_check_no_longer_does()
    {
        var state = Open(Started(DealOf(Weak, Middle, Strong), Stake, 1_000));
        state = Do(state, 0, Move.Check);
        state = Do(state, 1, Move.Raise(200));
        Assert.Equal(300, state.MaxBet);
        Assert.Equal(2, state.TurnSeat);

        Assert.Equal(MoveRefusal.MustCallOrFold, Round.Apply(state, 2, Move.Check).Refusal);
        state = Do(state, 2, Move.Call);
        Assert.Equal(0, state.TurnSeat);   // the seat that checked before the raise acts again
        state = Do(state, 0, Move.Fold);

        var outcome = state.Outcome!;
        Assert.Equal([0, 1, 2], outcome.Seats.Select(s => s.Seat));
        Assert.Equal([-100L, -300L, 400L], outcome.Seats.Select(s => s.Net));
        Assert.Equal([1, 2], outcome.Shown.Select(s => s.Seat));      // the seat that folded shows nothing
    }

    [Fact]
    public void A_seat_left_alone_takes_everything_and_shows_nothing()
    {
        var state = Open(Started(DealOf(Strong, Weak, Middle), Stake, 1_000));
        state = Do(state, 0, Move.Raise(500));
        state = Do(state, 1, Move.Fold);
        var last = Round.Apply(state, 2, Move.Fold);

        var outcome = last.State.Outcome!;
        Assert.False(outcome.Showdown);
        Assert.Empty(outcome.Shown);
        var pot = Assert.Single(outcome.Pots);
        Assert.Equal((800L, 0, 200L), (pot.Amount, pot.Winner, pot.Take));
        Assert.Equal([200L, -100L, -100L], outcome.Seats.Select(s => s.Net));
        Assert.Equal(SeatAction.Fold, outcome.LastMove!.Value.Action);
    }

    [Fact]
    public void A_raise_is_the_stake_at_least_and_at_most_what_the_richest_other_seat_could_answer()
    {
        var state = Open(Started(DealOf(Weak, Middle, Strong), Stake, 0, chipsBySeat: new Dictionary<int, long> { [0] = 5_000, [1] = 1_000, [2] = 700 }));

        Assert.Equal(new RaiseRange(Stake, 900), Round.RaiseRange(state, 0));
        Assert.Equal(MoveRefusal.RaiseOutOfRange, Round.Apply(state, 0, Move.Raise(99)).Refusal);
        Assert.Equal(MoveRefusal.RaiseOutOfRange, Round.Apply(state, 0, Move.Raise(901)).Refusal);
        Assert.Equal(MoveRefusal.RaiseOutOfRange, Round.Apply(state, 0, Move.Raise(0)).Refusal);
        Assert.Equal(MoveRefusal.RaiseOutOfRange, Round.Apply(state, 0, Move.Raise(-100)).Refusal);
        Assert.Null(Round.RaiseRange(state, 1));    // not its turn

        state = Do(state, 0, Move.Raise(900));
        Assert.Equal(SeatAction.Raise, state.SeatOf(0).Action);      // 4,000 chips left: no all-in
        Assert.Equal(1_000, state.MaxBet);
    }

    [Fact]
    public void A_raise_of_every_chip_is_all_in_and_below_the_stake_when_that_is_all_that_can_be_answered()
    {
        var state = Open(Started(DealOf(Weak, Middle), Stake, 0, chipsBySeat: new Dictionary<int, long> { [0] = 1_000, [1] = 150 }));

        // Seat 1 can answer 50 more: the least raise is cut to it.
        Assert.Equal(new RaiseRange(50, 50), Round.RaiseRange(state, 0));
        state = Do(state, 0, Move.Raise(50));
        state = Do(state, 1, Move.Call);
        Assert.Equal(SeatAction.AllIn, state.Outcome!.LastMove!.Value.Action);

        var allIn = Open(Started(DealOf(Weak, Middle), Stake, 1_000));
        allIn = Do(allIn, 0, Move.Raise(900));
        Assert.Equal(SeatAction.AllIn, allIn.SeatOf(0).Action);
        Assert.Equal(0, allIn.SeatOf(0).Remaining);
    }

    [Fact]
    public void Nobody_raises_what_nobody_could_answer()
    {
        var state = Open(Started(DealOf(Weak, Middle, Strong), Stake, 0, chipsBySeat: new Dictionary<int, long> { [0] = 1_000, [1] = 400, [2] = 1_000 }));
        state = Do(state, 0, Move.Raise(900));     // all in
        state = Do(state, 1, Move.Call);           // all in for less
        Assert.Equal(SeatAction.AllIn, state.SeatOf(1).Action);
        Assert.Null(Round.RaiseRange(state, 2));   // seat 2 could only raise against seats that cannot answer
        Assert.Equal(MoveRefusal.CannotRaise, Round.Apply(state, 2, Move.Raise(100)).Refusal);
    }

    [Fact]
    public void A_call_with_nothing_to_call_is_a_check()
    {
        var state = Open(Started(DealOf(Weak, Middle), Stake, 1_000));

        var called = Round.Apply(state, 0, Move.Call);

        var acted = Assert.IsType<SeatActed>(Assert.Single(called.Events));
        Assert.Equal(SeatAction.Check, acted.Move.Action);
        Assert.Equal(Stake, called.State.SeatOf(0).Bet);
    }

    [Fact]
    public void All_ins_make_side_pots_each_taken_by_the_best_hand_that_reached_it()
    {
        // A: the weakest hand and the most chips; B: the best hand, the fewest; C: the second hand.
        var state = Open(Started(DealOf(Weak, Strong, Middle), Stake, 0, rakeBasisPoints: 200,
            chipsBySeat: new Dictionary<int, long> { [0] = 1_000, [1] = 300, [2] = 600 }));
        state = Do(state, 0, Move.Raise(500));     // bet 600: all that seat 2 can answer
        state = Do(state, 1, Move.Call);           // all in, 300
        state = Do(state, 2, Move.Call);           // all in, 600

        var outcome = state.Outcome!;
        Assert.Equal(
            [(0, 900L, 1, 600L, 12L), (1, 600L, 2, 300L, 6L)],
            outcome.Pots.Select(p => (p.Index, p.Amount, p.Winner, p.Take, p.Rake)));
        Assert.Equal([[0, 1, 2], [0, 2]], outcome.Pots.Select(p => p.Contenders.ToArray()));
        Assert.Equal([-600L, 588L, -6L], outcome.Seats.Select(s => s.Net));
        Assert.Equal([400L, 888L, 594L], outcome.Seats.Select(s => s.ChipsAfter));
        Assert.Equal(0, outcome.Seats.Sum(s => s.Net) + outcome.Rake);
        Assert.Equal(900, outcome.Collected);
    }

    [Fact]
    public void A_raise_the_seats_still_in_did_not_call_comes_back_as_a_pot_its_seat_alone_contests_without_rake()
    {
        // Seat 0 raises what seat 1 could answer; seat 1 folds, seat 2 calls with all it has — less.
        var state = Open(Started(DealOf(Weak, Middle, Strong), Stake, 0, rakeBasisPoints: 200,
            chipsBySeat: new Dictionary<int, long> { [0] = 2_000, [1] = 1_000, [2] = 300 }));
        state = Do(state, 0, Move.Raise(900));
        state = Do(state, 1, Move.Fold);
        state = Do(state, 2, Move.Call);

        var outcome = state.Outcome!;
        Assert.Equal(
            [(700L, 2, 400L, 8L), (700L, 0, 0L, 0L)],
            outcome.Pots.Select(p => (p.Amount, p.Winner, p.Take, p.Rake)));
        Assert.Equal([0], outcome.Pots[1].Contenders);
        Assert.Equal([-300L, -100L, 392L], outcome.Seats.Select(s => s.Net));
    }

    [Fact]
    public void What_the_seats_that_folded_put_in_stays_in_the_pots()
    {
        // Seat 0 raises, seat 1 re-raises, seat 2 calls with all it has, seat 0 folds.
        var state = Open(Started(DealOf(Strong, Middle, Weak), Stake, 0,
            chipsBySeat: new Dictionary<int, long> { [0] = 2_000, [1] = 2_000, [2] = 150 }));
        state = Do(state, 0, Move.Raise(400));     // 500
        state = Do(state, 1, Move.Raise(1_000));   // 1,500
        state = Do(state, 2, Move.Call);           // all in, 150
        state = Do(state, 0, Move.Fold);

        var outcome = state.Outcome!;
        Assert.Equal([(450L, 1), (1_700L, 1)], outcome.Pots.Select(p => (p.Amount, p.Winner)));
        Assert.Equal(outcome.Seats.Sum(s => s.Bet), outcome.Pots.Sum(p => p.Amount));
        Assert.Equal([-500L, 650L, -150L], outcome.Seats.Select(s => s.Net));
        Assert.Equal([1, 2], outcome.Shown.Select(s => s.Seat));
    }

    [Fact]
    public void When_nobody_can_bet_the_hands_are_shown_as_the_betting_opens()
    {
        var everybodyIn = Started(DealOf(Weak, Strong), Stake, Stake);
        var opened = Round.OpenBetting(everybodyIn);
        Assert.Equal([typeof(BettingOpened), typeof(RoundFinished)], opened.Events.Select(e => e.GetType()));
        Assert.Null(((BettingOpened)opened.Events[0]).TurnSeat);
        Assert.Null(opened.State.Outcome!.LastMove);
        Assert.Equal([-100L, 100L], opened.State.Outcome.Seats.Select(s => s.Net));

        // One seat can still bet, with nobody to bet against.
        var oneLeft = Round.OpenBetting(Started(DealOf(Weak, Strong), Stake, 0, chipsBySeat: new Dictionary<int, long> { [0] = 1_000, [1] = Stake }));
        Assert.True(oneLeft.State.IsFinished);
    }

    [Fact]
    public void The_seat_that_bets_first_is_skipped_when_its_ante_was_all_it_had()
    {
        var state = Started(DealOf(Weak, Middle, Strong), Stake, 0, firstSeat: 1, chipsBySeat: new Dictionary<int, long> { [0] = 1_000, [1] = Stake, [2] = 1_000 });

        Assert.Equal(2, Round.OpenBetting(state).State.TurnSeat);
    }

    [Fact]
    public void The_machine_checks_when_it_can_and_folds_otherwise()
    {
        var state = Open(Started(DealOf(Weak, Middle, Strong), Stake, 1_000));
        Assert.Equal(Move.Check, Round.TimeoutMove(state));

        state = Do(state, 0, Move.Raise(100));
        Assert.Equal(Move.Fold, Round.TimeoutMove(state));
        var machine = Round.Apply(state, 1, Round.TimeoutMove(state), byMachine: true);
        Assert.True(Assert.IsType<SeatActed>(Assert.Single(machine.Events)).Move.ByMachine);

        Assert.Throws<InvalidOperationException>(() => Round.TimeoutMove(Started(DealOf(Weak, Middle), Stake, 1_000)));
    }

    [Fact]
    public void Moves_out_of_turn_by_strangers_or_after_the_end_are_refused_and_change_nothing()
    {
        var state = Open(Started(DealOf(Weak, Middle), Stake, 1_000));
        Assert.Equal(MoveRefusal.NotYourTurn, Round.Apply(state, 1, Move.Fold).Refusal);
        Assert.Equal(MoveRefusal.NotInRound, Round.Apply(state, 7, Move.Fold).Refusal);

        var over = Do(state, 0, Move.Fold);
        var late = Round.Apply(over, 1, Move.Check);
        Assert.Equal(MoveRefusal.RoundFinished, late.Refusal);
        Assert.Same(over, late.State);
    }

    [Fact]
    public void Two_cards_at_the_most_are_shown_each_once_by_a_seat_still_in()
    {
        var state = Started(DealOf("2♠ 3♣ 7♦", "Q♠ K♠ A♠"), Stake, 1_000);

        // In the squeeze already, out of turn, and it changes no turn.
        var shown = Round.Show(state, 1, [C("K♠").Code]);
        Assert.True(shown.Accepted);
        Assert.Equal([C("K♠")], Assert.IsType<CardsShown>(Assert.Single(shown.Events)).Cards);
        state = shown.State;

        Assert.Equal(MoveRefusal.AlreadyShown, Round.Show(state, 1, [C("K♠").Code]).Refusal);
        Assert.Equal(MoveRefusal.TooManyShown, Round.Show(state, 1, [C("Q♠").Code, C("A♠").Code]).Refusal);
        Assert.Equal(MoveRefusal.CardNotHeld, Round.Show(state, 1, [C("2♠").Code]).Refusal);
        Assert.Equal(MoveRefusal.RepeatedCard, Round.Show(state, 0, [C("2♠").Code, C("2♠").Code]).Refusal);
        Assert.Equal(MoveRefusal.UnknownCard, Round.Show(state, 0, [52]).Refusal);
        Assert.Equal(MoveRefusal.NoCards, Round.Show(state, 0, []).Refusal);
        Assert.Equal(MoveRefusal.NoCards, Round.Show(state, 0, null).Refusal);
        Assert.Equal(MoveRefusal.NotInRound, Round.Show(state, 4, [C("2♠").Code]).Refusal);

        state = Round.Show(state, 1, [C("A♠").Code]).State;
        Assert.Equal([C("K♠"), C("A♠")], state.SeatOf(1).Shown);

        state = Open(state);
        state = Do(state, 0, Move.Raise(100));
        Assert.Equal(1, state.TurnSeat);
        state = Do(state, 1, Move.Call);
        Assert.Equal(MoveRefusal.RoundFinished, Round.Show(state, 0, [C("2♠").Code]).Refusal);
    }

    [Fact]
    public void A_seat_that_folded_shows_nothing_more()
    {
        var state = Open(Started(DealOf(Weak, Middle, Strong), Stake, 1_000));
        state = Do(state, 0, Move.Fold);

        Assert.Equal(MoveRefusal.Folded, Round.Show(state, 0, [C("2♠").Code]).Refusal);
    }

    [Fact]
    public void A_seat_sees_its_own_cards_and_of_the_others_what_the_table_knows()
    {
        var state = Started(DealOf(Weak, Middle, Strong), Stake, 1_000);
        state = Round.Show(state, 2, [C("A♥").Code]).State;
        state = Open(state);

        var view = Round.ViewOf(state, 1);

        Assert.Equal(H(Middle).Cards, view.Hand.Cards);
        Assert.Equal([0, 2], view.Others.Select(o => o.Seat));
        Assert.Equal([C("A♥")], view.Others[1].Shown);
        Assert.Null(view.RaiseRange);
        Assert.Equal(new RaiseRange(Stake, 900), Round.ViewOf(state, 0).RaiseRange);

        // No member of what a seat sees of another seat holds a hand.
        Assert.DoesNotContain(typeof(OtherSeat).GetProperties(), p => p.PropertyType == typeof(Hand) || p.PropertyType == typeof(ImmutableArray<SeatHand>));
        Assert.Throws<ArgumentException>(() => Round.ViewOf(state, 5));
    }

    [Fact]
    public void A_setup_takes_what_a_table_can_deal_and_nothing_else()
    {
        var deal = DealOf(Weak, Middle);
        var chips = new Dictionary<int, long> { [0] = 1_000, [1] = 1_000 };

        Assert.Throws<ArgumentException>(() => new RoundSetup(OneBettingRoundRules.Rules, deal, new Dictionary<int, long> { [0] = 1_000, [1] = 99 }, Stake, 0, 0));
        Assert.Throws<ArgumentException>(() => new RoundSetup(OneBettingRoundRules.Rules, deal, new Dictionary<int, long> { [0] = 1_000 }, Stake, 0, 0));
        Assert.Throws<ArgumentException>(() => new RoundSetup(OneBettingRoundRules.Rules, deal, new Dictionary<int, long> { [0] = 1_000, [2] = 1_000 }, Stake, 0, 0));
        Assert.Throws<ArgumentException>(() => new RoundSetup(OneBettingRoundRules.Rules, deal, chips, Stake, 0, firstSeat: 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RoundSetup(OneBettingRoundRules.Rules, deal, chips, 0, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RoundSetup(OneBettingRoundRules.Rules, deal, chips, Stake, 10_001, 0));
        Assert.Throws<ArgumentException>(() => new RoundSetup(OneBettingRoundRules.Rules, deal, new Dictionary<int, long> { [0] = 1_000, [1] = 9_007_199_254_740_992 }, Stake, 0, 0));
    }
}
