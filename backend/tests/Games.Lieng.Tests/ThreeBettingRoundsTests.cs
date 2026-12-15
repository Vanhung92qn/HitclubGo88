using Games.Lieng.OneBettingRound;
using Games.Lieng.ThreeBettingRounds;
using static Games.Lieng.Tests.TestCards;

namespace Games.Lieng.Tests;

/// <summary>
/// Hitclub's and Go88's Liêng (2005), move by move: three full betting rounds (A13, 2026-12-13), what the image leaves unsaid
/// as the portal lead decided on 2026-12-15 (docs/cong/SO-LUAT-NHOM-A.md §14.5, T1 to T6).
/// </summary>
public sealed class ThreeBettingRoundsTests
{
    private const long Stake = 100;

    // Weakest to strongest: two points, a straight, a triple.
    private const string Weak = "2♠ 3♣ 7♦";
    private const string Middle = "Q♠ K♠ A♠";
    private const string Strong = "A♦ A♥ A♣";

    private static readonly LiengRuleSet Three = ThreeBettingRoundsRules.Rules;

    [Fact]
    public void A_table_that_only_checks_plays_all_three_betting_rounds_then_shows_the_hands()
    {
        var state = Open(Started(DealOf(Weak, Middle, Strong), Stake, 1_000, rules: Three));

        for (var bettingRound = 1; bettingRound <= 2; bettingRound++)
        {
            Assert.Equal(bettingRound, state.BettingRound);
            state = Do(Do(state, 0, Move.Check), 1, Move.Check);
            var closing = Round.Apply(state, 2, Move.Check);

            // T6: the move that ends a betting round and the seat that opens the next, in ONE event.
            var acted = Assert.IsType<SeatActed>(Assert.Single(closing.Events));
            Assert.Equal((2, SeatAction.Check), (acted.Move.Seat, acted.Move.Action));
            Assert.Equal((0, bettingRound + 1, Stake), (acted.NextSeat, acted.BettingRound, acted.MaxBet));
            state = closing.State;
            Assert.Equal((0, bettingRound + 1), (state.TurnSeat, state.BettingRound));
            Assert.All(state.Seats, s => Assert.False(s.HasActed));
        }

        state = Do(Do(state, 0, Move.Check), 1, Move.Check);
        var end = Round.Apply(state, 2, Move.Check);

        var finished = Assert.IsType<RoundFinished>(Assert.Single(end.Events));
        Assert.True(finished.Outcome.Showdown);
        Assert.Equal(2, finished.Outcome.Winner);
        Assert.Equal(3, end.State.BettingRound);

        // Sunwin's rules end the same deal at the first round of checks.
        var sunwin = Open(Started(DealOf(Weak, Middle, Strong), Stake, 1_000));
        sunwin = Do(Do(sunwin, 0, Move.Check), 1, Move.Check);
        Assert.IsType<RoundFinished>(Assert.Single(Round.Apply(sunwin, 2, Move.Check).Events));
    }

    [Fact]
    public void A_raise_in_a_later_betting_round_makes_every_seat_answer_and_its_bet_is_kept_into_the_next()
    {
        var state = Open(Started(DealOf(Weak, Middle, Strong), Stake, 1_000, rules: Three));
        state = Do(Do(Do(state, 0, Move.Check), 1, Move.Check), 2, Move.Check);

        state = Do(Do(Do(state, 0, Move.Check), 1, Move.Raise(100)), 2, Move.Call);
        Assert.Equal(MoveRefusal.MustCallOrFold, Round.Apply(state, 0, Move.Check).Refusal);
        var closing = Round.Apply(state, 0, Move.Call);

        var acted = Assert.IsType<SeatActed>(Assert.Single(closing.Events));
        Assert.Equal((0, 3, 200L), (acted.NextSeat, acted.BettingRound, acted.MaxBet));
        Assert.All(closing.State.Seats, s => Assert.Equal(200, s.Bet));

        state = Do(Do(closing.State, 0, Move.Check), 1, Move.Check);
        var outcome = Assert.IsType<RoundFinished>(Assert.Single(Round.Apply(state, 2, Move.Check).Events)).Outcome;
        Assert.Equal(600, Assert.Single(outcome.Pots).Amount);
        Assert.Equal([-200L, -200L, 400L], outcome.Seats.Select(s => s.Net));
    }

    [Fact]
    public void The_next_betting_round_opens_after_the_first_seat_when_it_folded_or_put_every_chip_in()
    {
        var folded = Open(Started(DealOf(Weak, Middle, Strong), Stake, 1_000, rules: Three));
        folded = Do(Do(folded, 0, Move.Fold), 1, Move.Check);
        var afterFold = Assert.IsType<SeatActed>(Assert.Single(Round.Apply(folded, 2, Move.Check).Events));
        Assert.Equal((1, 2), (afterFold.NextSeat, afterFold.BettingRound));

        var chips = new Dictionary<int, long> { [0] = 300, [1] = 1_000, [2] = 1_000 };
        var allIn = Open(Started(DealOf(Weak, Middle, Strong), Stake, 0, chipsBySeat: chips, rules: Three));
        allIn = Do(allIn, 0, Move.Raise(200));
        Assert.True(allIn.SeatOf(0).IsAllIn);
        allIn = Do(allIn, 1, Move.Call);
        var afterAllIn = Assert.IsType<SeatActed>(Assert.Single(Round.Apply(allIn, 2, Move.Call).Events));
        Assert.Equal((1, 2, 300L), (afterAllIn.NextSeat, afterAllIn.BettingRound, afterAllIn.MaxBet));
    }

    [Fact]
    public void The_hands_are_shown_before_the_last_betting_round_when_one_seat_alone_can_still_bet()
    {
        var chips = new Dictionary<int, long> { [0] = 1_000, [1] = 300 };
        var state = Open(Started(DealOf(Weak, Middle), Stake, 0, chipsBySeat: chips, rules: Three));
        state = Do(Do(state, 0, Move.Check), 1, Move.Raise(200));
        var end = Round.Apply(state, 0, Move.Call);

        var outcome = Assert.IsType<RoundFinished>(Assert.Single(end.Events)).Outcome;
        Assert.True(outcome.Showdown);
        Assert.Equal(1, end.State.BettingRound);
    }

    [Fact]
    public void A_fold_in_the_last_betting_round_leaves_the_other_seat_alone_with_everything()
    {
        var state = Open(Started(DealOf(Weak, Strong), Stake, 1_000, rules: Three));
        state = Do(Do(state, 0, Move.Check), 1, Move.Check);
        state = Do(Do(state, 0, Move.Check), 1, Move.Check);
        Assert.Equal(3, state.BettingRound);
        state = Do(state, 0, Move.Raise(100));
        var end = Round.Apply(state, 1, Move.Fold);

        var outcome = Assert.IsType<RoundFinished>(Assert.Single(end.Events)).Outcome;
        Assert.False(outcome.Showdown);
        Assert.Equal(0, outcome.Winner);
        Assert.Equal([100L, -100L], outcome.Seats.Select(s => s.Net));
    }

    [Fact]
    public void The_machine_checks_for_a_seat_with_the_tables_bet_and_folds_one_below_it_in_every_betting_round()
    {
        var state = Open(Started(DealOf(Weak, Middle, Strong), Stake, 1_000, rules: Three));
        state = Do(Do(Do(state, 0, Move.Check), 1, Move.Check), 2, Move.Check);

        Assert.Equal(2, state.BettingRound);
        Assert.Equal(Move.Check, Round.TimeoutMove(state));
        state = Do(state, 0, Move.Raise(100));
        Assert.Equal(Move.Fold, Round.TimeoutMove(state));
    }

    /// <summary>
    /// The seat that bet first ends the first betting round with a call after a raise, and opens the second: the client's
    /// automatic box may send that call twice (the gen-B wire contract of the Liêng table, §10.1 case d). The rules take a
    /// call with nothing to call as a check, so the wire drops the second copy before the rules see it (R2). Two seats,
    /// stake 100, 1,000 chips each, seat 0 bets first: "2♠ 3♣ 7♦" against "Q♠ K♠ A♠".
    /// </summary>
    [Fact]
    public void The_seat_that_ends_a_betting_round_may_be_the_one_that_opens_the_next()
    {
        var state = Open(Started(DealOf(Weak, Middle), Stake, 1_000, rules: Three));
        state = Do(Do(state, 0, Move.Check), 1, Move.Raise(100));
        var closing = Round.Apply(state, 0, Move.Call);

        var acted = Assert.IsType<SeatActed>(Assert.Single(closing.Events));
        Assert.Equal(new LastMove(0, SeatAction.Call, 200, 800, ByMachine: false), acted.Move);
        Assert.Equal((0, 2, 200L), (acted.NextSeat, acted.BettingRound, acted.MaxBet));
        Assert.Equal(0, closing.State.TurnSeat);

        var again = Round.Apply(closing.State, 0, Move.Call);
        Assert.Equal(SeatAction.Check, Assert.IsType<SeatActed>(Assert.Single(again.Events)).Move.Action);
    }

    [Fact]
    public void A_seat_shows_two_cards_at_the_most_across_every_betting_round()
    {
        var state = Open(Started(DealOf(Weak, Middle), Stake, 1_000, rules: Three));
        state = Show(state, 0, "2♠");
        state = Do(Do(state, 0, Move.Check), 1, Move.Check);
        state = Show(state, 0, "3♣");
        state = Do(Do(state, 0, Move.Check), 1, Move.Check);

        Assert.Equal(3, state.BettingRound);
        Assert.Equal(MoveRefusal.TooManyShown, Round.Show(state, 0, [C("7♦").Code]).Refusal);
    }

    [Fact]
    public void A_record_of_three_betting_rounds_plays_again_only_under_its_own_rules()
    {
        var setup = new RoundSetup(Three, DealOf(Weak, Middle), new Dictionary<int, long> { [0] = 1_000, [1] = 1_000 }, Stake, 200, firstSeat: 1);
        var transcript = new LiengRoundTranscript(setup).With(RecordedStep.Opening);
        foreach (var seat in new[] { 1, 0, 1, 0, 1, 0 })
        {
            transcript = transcript.With(RecordedStep.Of(seat, Move.Check, byMachine: false));
        }

        var bytes = transcript.Encode();
        var replayed = LiengRoundTranscript.Decode(bytes, Three).Replay();
        Assert.Equal((3, 1), (replayed.BettingRound, replayed.Outcome!.Winner));
        Assert.Equal(bytes, LiengRoundTranscript.Decode(bytes, Three).Encode());

        // Under Sunwin's rules the round is over after two checks: the third step is refused.
        var wrong = Assert.Throws<FormatException>(() => LiengRoundTranscript.Decode(bytes, OneBettingRoundRules.Rules).Replay());
        Assert.Contains("RoundFinished", wrong.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_round_is_never_dealt_without_its_version()
    {
        Assert.Throws<ArgumentNullException>(() => new RoundSetup(null!, DealOf(Weak, Middle), new Dictionary<int, long> { [0] = 1_000, [1] = 1_000 }, Stake, 0, 0));
    }

    private static LiengRoundState Show(LiengRoundState state, int seat, string card)
    {
        var shown = Round.Show(state, seat, [C(card).Code]);
        Assert.True(shown.Accepted, $"seat {seat} shows {card}: {shown.Refusal}");
        return shown.State;
    }
}
