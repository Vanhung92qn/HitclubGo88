using Games.SamLoc.FoursOnly;
using static Games.SamLoc.Tests.TestCards;
using static Games.SamLoc.Tests.TestRounds;

namespace Games.SamLoc.Tests;

/// <summary>The round as a state machine, one rule at a time; RoundPropertyTests plays thousands of whole rounds.</summary>
public sealed class RoundTests
{
    // ---------------------------------------------------------------------------------------------------- the asking

    [Fact]
    public void After_the_deal_the_seats_are_asked_and_nobody_plays()
    {
        var deal = DealWith(1, "3s", "4s");
        var start = Round.Start(deal, FoursOnlyRules.Rules);
        var started = Assert.IsType<RoundStarted>(Assert.Single(start.Events));
        Assert.Equal(deal.Hands, started.Hands);

        var state = start.State;
        Assert.Equal(RoundPhase.Declaring, state.Phase);
        Assert.Null(state.TurnSeat);
        Assert.False(Round.DeclaringSettled(state));
        Assert.Equal(MoveRefusal.StillDeclaring, state.Move(1, "3s").Refusal);
        Assert.Equal(MoveRefusal.StillDeclaring, state.Move(1, Pass).Refusal);
        Assert.Throws<InvalidOperationException>(() => Round.TimeoutMove(state));
    }

    [Fact]
    public void Each_seat_answers_once_and_when_all_declined_the_deals_first_seat_leads()
    {
        var state = Started(DealWith(1, "3s", "4s"));
        var declined = state.Move(0, Decline);
        Assert.Equal(new SamDeclined(0), Assert.Single(declined.Events));
        Assert.Equal(MoveRefusal.AlreadyAnswered, declined.State.Move(0, Decline).Refusal);
        Assert.Equal(MoveRefusal.AlreadyAnswered, declined.State.Move(0, Declare).Refusal);
        Assert.Equal(MoveRefusal.NotInRound, declined.State.Move(7, Decline).Refusal);
        Assert.False(Round.DeclaringSettled(declined.State));

        var both = declined.State.After((1, Decline));
        Assert.True(Round.DeclaringSettled(both));

        var opened = Round.OpenPlay(both);
        Assert.Equal(new PlayOpened(1, null), Assert.Single(opened.Events));
        Assert.Equal(RoundPhase.Playing, opened.State.Phase);
        Assert.Equal(1, opened.State.TurnSeat);
        Assert.Null(opened.State.OnTable);
        Assert.Equal(MoveRefusal.DeclaringOver, opened.State.Move(0, Declare).Refusal);
        Assert.Throws<InvalidOperationException>(() => Round.OpenPlay(opened.State));
    }

    [Fact]
    public void A_declaration_settles_the_asking_at_once_nobody_else_declares_and_the_declarer_leads()
    {
        var state = Started(DealWith(0, "3s", "4s", "5s"));
        var declared = state.Move(1, Declare);
        Assert.Equal(new SamDeclared(1), Assert.Single(declared.Events));
        Assert.True(Round.DeclaringSettled(declared.State));
        Assert.Equal(MoveRefusal.SamTaken, declared.State.Move(2, Declare).Refusal);

        // A seat that says "Không Sâm" after it is still heard: its buttons were up until the play started.
        var after = declared.State.After((2, Decline));
        var opened = Round.OpenPlay(after);
        Assert.Equal(new PlayOpened(1, 1), Assert.Single(opened.Events));
        Assert.Equal(1, opened.State.TurnSeat);
        Assert.Equal(1, opened.State.DeclarerSeat);
    }

    [Fact]
    public void A_seat_that_said_nothing_has_not_declared_when_the_clock_opens_the_play()
    {
        var state = Started(DealWith(2, "3s", "4s", "5s")).After((0, Decline));
        Assert.False(Round.DeclaringSettled(state));
        var opened = Round.OpenPlay(state);
        Assert.Equal(new PlayOpened(2, null), Assert.Single(opened.Events));
    }

    // ---------------------------------------------------------------------------------------------------- the play

    [Fact]
    public void A_pass_puts_a_seat_out_of_the_trick_and_when_all_others_passed_the_last_player_leads()
    {
        var state = Playing(DealWith(0, "3s", "5s", "7s"));
        state = state.After((0, "3s"), (1, "5s"));
        var passed = state.Move(2, Pass);
        Assert.Equal(new TurnPassed(2, 0), Assert.Single(passed.Events));

        var reset = passed.State.Move(0, Pass);
        Assert.Equal([new TurnPassed(0, 1), new TrickReset(1)], reset.Events);
        Assert.Equal(1, reset.State.TurnSeat);
        Assert.Null(reset.State.OnTable);
        Assert.All(reset.State.Seats, seat => Assert.False(seat.HasPassed));
        Assert.Equal(MoveRefusal.MustLead, reset.State.Move(1, Pass).Refusal);
    }

    [Fact]
    public void A_seat_that_passed_is_skipped_until_the_trick_ends()
    {
        var state = Playing(DealWith(0, "3s 9s", "5s", "7s 8s"));
        state = state.After((0, "3s"), (1, Pass), (2, "7s"));
        Assert.Equal(0, state.TurnSeat);
        var played = state.Move(0, "9s");
        Assert.Equal(2, Assert.IsType<CardsPlayed>(Assert.Single(played.Events)).NextSeat);
    }

    [Theory]
    [InlineData("2h", MoveRefusal.CardNotHeld)]
    [InlineData("3s 9s", MoveRefusal.NotACombination)]
    [InlineData("3s 3s", MoveRefusal.RepeatedCard)]
    public void A_play_the_rules_do_not_take_is_refused_and_changes_nothing(string play, MoveRefusal refusal)
    {
        var state = Playing(DealWith(0, "3s 9s", "5s"));
        var result = state.Move(0, play);
        Assert.Equal(refusal, result.Refusal);
        Assert.Same(state, result.State);
        Assert.Empty(result.Events);
    }

    [Fact]
    public void Codes_that_are_no_cards_no_cards_at_all_and_the_wrong_seat_are_refused()
    {
        var state = Playing(DealWith(0, "3s", "5s"));
        Assert.Equal(MoveRefusal.UnknownCard, Round.Play(state, 0, [52]).Refusal);
        Assert.Equal(MoveRefusal.NoCards, Round.Play(state, 0, []).Refusal);
        Assert.Equal(MoveRefusal.NoCards, Round.Play(state, 0, null).Refusal);
        Assert.Equal(MoveRefusal.NotYourTurn, state.Move(1, "5s").Refusal);
        Assert.Equal(MoveRefusal.NotInRound, state.Move(4, "5s").Refusal);
    }

    [Fact]
    public void A_single_of_the_same_or_a_lower_rank_does_not_beat_whatever_the_suit()
    {
        var state = Playing(DealWith(0, "5s", "3h 5h 6h")).After((0, "5s"));
        Assert.Equal(MoveRefusal.DoesNotBeat, state.Move(1, "3h").Refusal);
        Assert.Equal(MoveRefusal.DoesNotBeat, state.Move(1, "5h").Refusal);
        Assert.True(state.Move(1, "6h").Accepted);
    }

    [Fact]
    public void Two_fours_of_a_kind_do_not_open_a_trick()
    {
        var state = Playing(DealWith(0, "9s 9c 9d 9h Ks Kc Kd Kh", "5s"));
        Assert.Equal(MoveRefusal.CannotLead, state.Move(0, "9s 9c 9d 9h Ks Kc Kd Kh").Refusal);
        Assert.True(state.Move(0, "9s 9c 9d 9h").Accepted);
    }

    // ---------------------------------------------------------------------------------------------------- chops

    [Fact]
    public void A_four_of_a_kind_on_a_two_is_a_chop_owed_by_the_seat_that_played_the_two()
    {
        var state = Playing(DealWith(0, "2s", "9s 9c 9d 9h"));
        var chopped = state.After((0, "2s")).Move(1, "9s 9c 9d 9h");
        var chop = Assert.IsType<Chop>(chopped.Chop);
        Assert.Equal(new Chop(1, 0, Combo("2s"), 10), chop);
        Assert.Equal([chop], chopped.State.Chops);
        Assert.IsType<CardsPlayed>(Assert.Single(chopped.Events));
    }

    [Fact]
    public void Two_fours_of_a_kind_on_a_pair_of_twos_chop_both_twos()
    {
        var state = Playing(DealWith(0, "2s 2h", "9s 9c 9d 9h Ks Kc Kd Kh"));
        var chopped = state.After((0, "2s 2h")).Move(1, "9s 9c 9d 9h Ks Kc Kd Kh");
        Assert.Equal(new Chop(1, 0, Combo("2s 2h"), 20), chopped.Chop);
    }

    [Fact]
    public void A_four_of_a_kind_on_a_lower_one_is_no_chop()
    {
        var state = Playing(DealWith(0, "2s 4s 4c 4d 4h", "9s 9c 9d 9h"));
        var played = state.After((0, "4s 4c 4d 4h")).Move(1, "9s 9c 9d 9h");
        Assert.True(played.Accepted);
        Assert.Null(played.Chop);
        Assert.Empty(played.State.Chops);
    }

    // ---------------------------------------------------------------------------------------------------- the ends

    // X = seat 1, which will hold one card; G = seat 0, the seat before it.
    private const string Gatekeeper = "Qs Qh 3s As 5s 5c 10s 10c 6d 8h";
    private const string LastCardSeat = "3h 4c 5d 6h 7s 8c 9d Jc Jd Kh";

    [Fact]
    public void A_seat_that_plays_its_last_card_wins_and_every_other_seat_still_holds_cards()
    {
        var state = Playing(DealOf(1, Gatekeeper, LastCardSeat));
        state = state.After((1, "3h 4c 5d 6h 7s 8c 9d"), (0, Pass), (1, "Jc Jd"), (0, Pass));
        var last = state.Move(1, "Kh");
        var outcome = Assert.IsType<RoundFinished>(Assert.Single(last.Events)).Outcome;
        Assert.Equal(RoundEnding.WentOut, outcome.Ending);
        Assert.Equal(1, outcome.FinisherSeat);
        Assert.Equal(1, outcome.WinnerSeat);
        Assert.Equal(Combo("Kh"), outcome.FinishingPlay);
        Assert.Equal(Cards(Gatekeeper), outcome.Hands[0].Hand);
        Assert.True(outcome.Hands[1].Hand.IsEmpty);
        Assert.Equal(RoundPhase.Finished, last.State.Phase);
        Assert.Null(last.State.TurnSeat);
    }

    [Fact]
    public void A_gatekeeper_that_leads_a_single_below_its_highest_while_the_next_seat_holds_one_card_pays_when_that_seat_goes_out()
    {
        var state = Playing(DealOf(1, Gatekeeper, LastCardSeat));
        // X leads a straight (three left), G cannot beat it; X leads a pair (one left), G beats it; X passes, G leads.
        state = state.After((1, "3h 4c 5d 6h 7s 8c 9d"), (0, Pass), (1, "Jc Jd"), (0, "Qs Qh"), (1, Pass));
        Assert.Equal(0, state.TurnSeat);
        Assert.Null(state.GatekeeperAtFault);

        var fault = state.Move(0, "3s");
        Assert.Equal(0, fault.State.GatekeeperAtFault);
        var outcome = Assert.IsType<RoundFinished>(Assert.Single(fault.State.Move(1, "Kh").Events)).Outcome;
        Assert.Equal(RoundEnding.GatekeeperPays, outcome.Ending);
        Assert.Equal(0, outcome.GatekeeperSeat);
        Assert.Equal(1, outcome.WinnerSeat);

        // Its highest card, alone, is no fault: the seat with one card cannot beat it.
        var highest = state.Move(0, "As");
        Assert.Null(highest.State.GatekeeperAtFault);
        Assert.Equal(MoveRefusal.DoesNotBeat, highest.State.Move(1, "Kh").Refusal);

        // A pair is no fault either: one card cannot answer it.
        Assert.Null(state.Move(0, "5s 5c").State.GatekeeperAtFault);
    }

    [Fact]
    public void A_gatekeeper_that_passes_on_a_single_it_could_beat_pays_when_the_next_seat_goes_out()
    {
        // X leads a long straight (two left), G passes; X leads the jack (one left), G passes holding the queen.
        var round = Playing(DealOf(1, Gatekeeper, "3h 4c 5d 6h 7s 8c 9d 10d Jc Kh"));
        round = round.After((1, "3h 4c 5d 6h 7s 8c 9d 10d"), (0, Pass), (1, "Jc"));
        var fault = round.Move(0, Pass);
        Assert.Equal(0, fault.State.GatekeeperAtFault);
        Assert.Equal([new TurnPassed(0, 1), new TrickReset(1)], fault.Events);
        var outcome = Assert.IsType<RoundFinished>(Assert.Single(fault.State.Move(1, "Kh").Events)).Outcome;
        Assert.Equal(RoundEnding.GatekeeperPays, outcome.Ending);
        Assert.Equal(0, outcome.GatekeeperSeat);
    }

    [Fact]
    public void A_gatekeeper_that_had_nothing_higher_owes_nothing_for_its_pass()
    {
        var round = Playing(DealOf(1, "3s 4s 5s 6c 7c 8s 9h 10h Jd 5h", "3h 4c 5d 6h 7s 8c 9d 10d Qc Kh"));
        round = round.After((1, "3h 4c 5d 6h 7s 8c 9d 10d"), (0, Pass), (1, "Qc"));
        var pass = round.Move(0, Pass);
        Assert.Null(pass.State.GatekeeperAtFault);
        Assert.Equal(RoundEnding.WentOut, Assert.IsType<RoundFinished>(Assert.Single(pass.State.Move(1, "Kh").Events)).Outcome.Ending);
    }

    [Fact]
    public void Nobody_guards_a_seat_that_holds_more_than_one_card_even_if_it_goes_out_next()
    {
        // X holds three nines after the jack: G's pass on the jack is no fault, and X going out on its triple pays as usual.
        var round = Playing(DealOf(1, Gatekeeper, "3h 4c 5d 6h 7s 8c Jc 9s 9c 9d"));
        round = round.After((1, "3h 4c 5d 6h 7s 8c"), (0, Pass), (1, "Jc"));
        var pass = round.Move(0, Pass);
        Assert.Null(pass.State.GatekeeperAtFault);
        Assert.Equal(RoundEnding.WentOut, Assert.IsType<RoundFinished>(Assert.Single(pass.State.Move(1, "9s 9c 9d").Events)).Outcome.Ending);
    }

    [Fact]
    public void A_fault_is_forgotten_by_any_move_that_does_not_put_the_next_seat_out()
    {
        var state = Playing(DealOf(1, Gatekeeper, LastCardSeat));
        state = state.After((1, "3h 4c 5d 6h 7s 8c 9d"), (0, Pass), (1, "Jc Jd"), (0, "Qs Qh"), (1, Pass), (0, "3s"));
        Assert.Equal(0, state.GatekeeperAtFault);
        Assert.Null(state.Move(1, Pass).State.GatekeeperAtFault);
    }

    [Fact]
    public void A_seat_that_goes_out_on_a_two_ends_the_round_and_is_the_one_that_pays()
    {
        var state = Playing(DealOf(0, "3s 4c 5d 6h 7s 9s 10c Jd Qh 2c", "3h 3c 4s 4h 5s 6s 8d 10s Jh Ah"));
        state = state.After((0, "3s 4c 5d 6h 7s"), (1, Pass), (0, "9s 10c Jd Qh"), (1, Pass));
        var outcome = Assert.IsType<RoundFinished>(Assert.Single(state.Move(0, "2c").Events)).Outcome;
        Assert.Equal(RoundEnding.WentOutOnTwo, outcome.Ending);
        Assert.Equal(0, outcome.FinisherSeat);
        Assert.Null(outcome.WinnerSeat);
    }

    [Fact]
    public void A_two_in_the_last_card_outweighs_the_gatekeepers_fault()
    {
        // (A queen, not a jack: 2-3-…-J would be a dragon straight, a win at the deal.)
        var round = Playing(DealOf(1, Gatekeeper, "3h 4c 5d 6h 7s 8c 9d 10d Qc 2d"));
        round = round.After((1, "3h 4c 5d 6h 7s 8c 9d 10d"), (0, Pass), (1, "Qc"), (0, Pass));
        Assert.Equal(0, round.GatekeeperAtFault);
        var outcome = Assert.IsType<RoundFinished>(Assert.Single(round.Move(1, "2d").Events)).Outcome;
        Assert.Equal(RoundEnding.WentOutOnTwo, outcome.Ending);
        Assert.Null(outcome.GatekeeperSeat);
    }

    // The declarer can go out in two straights; the other seat can beat neither.
    private const string Declarer = "3s 4c 5d 6h 7s 9s 10c Jd Qh Kc";
    private const string Weak = "3h 3c 4s 4h 5s 6s 8d 10s Jh Ah";

    [Fact]
    public void A_declarer_nobody_beats_wins_when_it_goes_out()
    {
        var state = Started(DealOf(1, Declarer, Weak)).After((0, Declare)).Opened();
        Assert.Equal(0, state.TurnSeat);
        state = state.After((0, "3s 4c 5d 6h 7s"), (1, Pass));
        var outcome = Assert.IsType<RoundFinished>(Assert.Single(state.Move(0, "9s 10c Jd Qh Kc").Events)).Outcome;
        Assert.Equal(RoundEnding.SamWon, outcome.Ending);
        Assert.Equal(0, outcome.DeclarerSeat);
        Assert.Equal(0, outcome.WinnerSeat);
    }

    [Fact]
    public void A_seat_that_beats_the_declarer_ends_the_round_on_that_play()
    {
        var state = Started(DealWith(0, "5s 6c", "9h", "Kd")).After((0, Declare)).Opened();
        var blocked = state.After((0, "5s")).Move(1, "9h");
        var outcome = Assert.IsType<RoundFinished>(Assert.Single(blocked.Events)).Outcome;
        Assert.Equal(RoundEnding.SamBlocked, outcome.Ending);
        Assert.Equal(1, outcome.FinisherSeat);
        Assert.Equal(1, outcome.WinnerSeat);
        Assert.Equal(0, outcome.DeclarerSeat);
        Assert.Equal(Combo("9h"), outcome.FinishingPlay);
        Assert.Equal(9, outcome.Hands.Single(h => h.Seat == 1).Hand.Count);
        Assert.Equal(9, outcome.Hands.Single(h => h.Seat == 0).Hand.Count);
        Assert.Equal(10, outcome.Hands.Single(h => h.Seat == 2).Hand.Count);
    }

    [Fact]
    public void Chopping_the_declarers_two_blocks_it_and_is_no_chop()
    {
        var state = Started(DealWith(0, "2s", "9s 9c 9d 9h")).After((0, Declare)).Opened();
        var blocked = state.After((0, "2s")).Move(1, "9s 9c 9d 9h");
        Assert.Null(blocked.Chop);
        var outcome = Assert.IsType<RoundFinished>(Assert.Single(blocked.Events)).Outcome;
        Assert.Equal(RoundEnding.SamBlocked, outcome.Ending);
        Assert.Empty(outcome.Chops);
    }

    [Fact]
    public void Nobody_guards_in_a_declared_round()
    {
        // The same moves as the second fault above, after the seat that goes out declared.
        var state = Started(DealOf(1, Gatekeeper, "3h 4c 5d 6h 7s 8c 9d 10d Jc Kh")).After((1, Declare)).Opened();
        state = state.After((1, "3h 4c 5d 6h 7s 8c 9d 10d"), (0, Pass), (1, "Jc"));
        Assert.Null(state.Move(0, Pass).State.GatekeeperAtFault);
    }

    // ---------------------------------------------------------------------------------------------------- the machine

    [Fact]
    public void The_machine_leads_its_lowest_card_and_passes_when_it_follows()
    {
        var state = Playing(DealWith(0, "3s 9s", "5s"));
        Assert.Equal(Play("3s"), Round.TimeoutMove(state));
        Assert.Equal(Move.Pass, Round.TimeoutMove(state.After((0, "3s"))));
    }

    [Fact]
    public void The_machine_never_makes_the_gatekeepers_fault()
    {
        // Leading while the next seat holds one card: the highest card.
        var state = Playing(DealOf(1, Gatekeeper, LastCardSeat));
        state = state.After((1, "3h 4c 5d 6h 7s 8c 9d"), (0, Pass), (1, "Jc Jd"), (0, "Qs Qh"), (1, Pass));
        Assert.Equal(Play("As"), Round.TimeoutMove(state));

        // Following a single it can beat: its highest card, not a pass.
        var round = Playing(DealOf(1, Gatekeeper, "3h 4c 5d 6h 7s 8c 9d 10d Jc Kh"));
        round = round.After((1, "3h 4c 5d 6h 7s 8c 9d 10d"), (0, Pass), (1, "Jc"));
        var move = Round.TimeoutMove(round);
        Assert.Equal(Play("As"), move);
        Assert.Null(Round.Apply(round, 0, move).State.GatekeeperAtFault);
    }

    [Fact]
    public void The_machine_does_not_guard_a_seat_that_has_passed_the_trick()
    {
        // Seat 2 holds one card but passed: it cannot answer this trick, so seat 1 keeps its king and passes.
        var state = MidTrick(toAct: 1, onTable: "7h", onTableSeat: 0, (0, "9s 10s", false), (1, "Ks 5c", false), (2, "Jd", true));
        Assert.Equal(Move.Pass, Round.TimeoutMove(state));
    }

    [Fact]
    public void The_machine_never_goes_out_on_a_two_while_it_may_pass()
    {
        // A two as the last card costs fifteen to every other seat; a pass costs nothing unless seat 2 can beat the seven.
        var lastTwo = MidTrick(toAct: 1, onTable: "7h", onTableSeat: 0, (0, "9s 10s", false), (1, "2h", false), (2, "Jd", false));
        Assert.Equal(Move.Pass, Round.TimeoutMove(lastTwo));

        // With another card beside it the two is no last card: the machine still guards with its highest.
        var twoAndMore = MidTrick(toAct: 1, onTable: "7h", onTableSeat: 0, (0, "9s 10s", false), (1, "2h 5c", false), (2, "Jd", false));
        Assert.Equal(Play("2h"), Round.TimeoutMove(twoAndMore));
    }

    // A round in the middle of a trick, nobody declared, as the rules would hold it.
    private static SamLocRoundState MidTrick(int toAct, string onTable, int onTableSeat, params (int Seat, string Hand, bool Passed)[] seats) =>
        new(FoursOnlyRules.Rules, [.. seats.Select(s => new SeatState(s.Seat, Cards(s.Hand), s.Passed, SamAnswer.Declined))], RoundPhase.Playing, firstSeat: 0, declarerSeat: null,
            toAct, Combo(onTable), onTableSeat, gatekeeperAtFault: null, chops: [], outcome: null);

    // ---------------------------------------------------------------------------------------------------- the view

    [Fact]
    public void A_view_holds_the_seats_own_cards_and_of_the_others_a_count_a_pass_and_an_answer()
    {
        var state = Started(DealWith(0, "3s", "5s", "7s")).After((2, Decline));
        var view = Round.ViewOf(state, 1);
        Assert.Equal(1, view.Seat);
        Assert.Equal(state.HandOf(1), view.Hand);
        Assert.Equal(RoundPhase.Declaring, view.Phase);
        Assert.Equal(SamAnswer.None, view.Answer);
        Assert.Equal([new OtherSeat(0, 10, false, SamAnswer.None), new OtherSeat(2, 10, false, SamAnswer.Declined)], view.Others);
        Assert.Throws<ArgumentException>(() => Round.ViewOf(state, 5));
    }

    /// <summary>
    /// The round as everybody sees it — what a seat that only watches is shown (the owner, 2026-11-02): every seat's count,
    /// pass and answer as the table was told it. A "Báo Sâm" while the seats are asked is told by nobody until the 703 that
    /// opens the play: until then it is no answer at all, and nobody declared.
    /// </summary>
    [Fact]
    public void The_round_as_everybody_sees_it_holds_no_card_and_no_declaration_while_the_seats_are_asked()
    {
        var asked = Started(DealWith(0, "3s", "5s", "7s")).After((2, Decline), (0, Declare));
        var whileAsked = Round.PublicOf(asked);
        Assert.Equal(RoundPhase.Declaring, whileAsked.Phase);
        Assert.Null(whileAsked.DeclarerSeat);
        Assert.Null(whileAsked.TurnSeat);
        Assert.Equal([new OtherSeat(0, 10, false, SamAnswer.None), new OtherSeat(1, 10, false, SamAnswer.None), new OtherSeat(2, 10, false, SamAnswer.Declined)], whileAsked.Seats);

        // The play is open: the declaration is everybody's now.
        var open = Round.PublicOf(asked.Opened());
        Assert.Equal(RoundPhase.Playing, open.Phase);
        Assert.Equal(0, open.DeclarerSeat);
        Assert.Equal(0, open.TurnSeat);
        Assert.Equal(SamAnswer.Declared, open.Seats.Single(seat => seat.Seat == 0).Answer);
    }

}
