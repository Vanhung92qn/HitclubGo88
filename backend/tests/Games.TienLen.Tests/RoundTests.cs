using static Games.TienLen.Tests.TestCards;
using static Games.TienLen.Tests.TestRounds;

namespace Games.TienLen.Tests;

/// <summary>
/// The round as a state machine — the rule sheet's "CÁCH CHƠI" — and what it tells the server to narrate. Random rounds
/// by the thousand are in <see cref="RoundPropertyTests"/>; these are the cases written out move by move.
/// </summary>
public sealed class RoundTests
{
    // Two full hands for rounds played to the end: seat 0 can go out in three plays, seat 1 holds the rest of two suits.
    private const string LongRun = "3s 4s 5s 6s 7s 8s 9s 10s Js Qs Ks As 2h";
    private const string Clubs = "3c 4c 5c 6c 7c 8c 9c 10c Jc Qc Kc Ac 2s";

    [Fact]
    public void A_round_starts_with_the_first_seat_to_lead_and_one_event_that_carries_the_hands()
    {
        var deal = DealWith(firstSeat: 1, "3s", "4s", "5s");

        var start = Round.Start(deal, TestRounds.NoInstantWins);

        Assert.False(start.State.IsFinished);
        Assert.Equal(1, start.State.TurnSeat);
        Assert.Null(start.State.OnTable);
        Assert.Null(start.State.OnTableSeat);
        Assert.Null(start.State.Outcome);
        Assert.Equal(deal.Hands.Select(h => new SeatState(h.Seat, h.Hand, HasPassed: false)), start.State.Seats);
        Assert.Equal(deal.Hands[2].Hand, start.State.HandOf(2));
        var started = Assert.IsType<RoundStarted>(Assert.Single(start.Events));
        Assert.Equal(deal.Hands, started.Hands);
        Assert.Equal(1, started.FirstSeat);
    }

    /// <summary>"Lượt đánh bài giữa các người chơi được tính ngược chiều kim đồng hồ": ascending seats, and round again.</summary>
    [Fact]
    public void The_turn_goes_to_the_next_higher_seat_and_from_the_highest_back_to_the_lowest()
    {
        var state = Started(DealWith(firstSeat: 2, (0, "5s"), (2, "3s"), (3, "4s")));

        var first = state.Move(2, "3s");
        var second = first.State.Move(3, "4s");
        var third = second.State.Move(0, "5s");

        Assert.Equal(new CardsPlayed(2, Combo("3s"), cardsLeft: 12, nextSeat: 3), Assert.Single(first.Events));
        Assert.Equal(new CardsPlayed(3, Combo("4s"), cardsLeft: 12, nextSeat: 0), Assert.Single(second.Events));
        Assert.Equal(new CardsPlayed(0, Combo("5s"), cardsLeft: 12, nextSeat: 2), Assert.Single(third.Events));
        Assert.Equal(2, third.State.TurnSeat);
        Assert.Equal(Combo("5s"), third.State.OnTable);
        Assert.Equal(0, third.State.OnTableSeat);
    }

    [Fact]
    public void A_play_takes_its_cards_out_of_the_hand_and_is_told_weakest_card_first_whatever_order_it_came_in()
    {
        var state = Started(DealWith(firstSeat: 0, "7h 5d 6c", "9s"));

        var result = Round.Play(state, 0, Codes("7h 5d 6c"));

        Assert.True(result.Accepted);
        Assert.Null(result.Refusal);
        var played = Assert.IsType<CardsPlayed>(Assert.Single(result.Events));
        Assert.Equal(CombinationKind.Straight, played.Play.Kind);
        Assert.Equal([CardOf("5d"), CardOf("6c"), CardOf("7h")], played.Play.Cards.ToList());
        Assert.Equal(10, played.CardsLeft);
        Assert.Equal(state.HandOf(0).Except(Cards("5d 6c 7h")), result.State.HandOf(0));
        Assert.Equal(state.HandOf(1), result.State.HandOf(1));
        // The state the move was made on is untouched.
        Assert.Equal(13, state.HandOf(0).Count);
        Assert.Equal(0, state.TurnSeat);
    }

    /// <summary>"người tiếp theo phải đánh ra 1 Quân Bài Đơn, Đôi hoặc Xám Cô hay Sảnh,... lớn hơn."</summary>
    [Fact]
    public void A_play_that_does_not_beat_the_table_is_refused_and_changes_nothing()
    {
        var state = Started(DealWith(firstSeat: 0, "9s", "6s 6c 10h")).After((0, "9s"));

        var lower = state.Move(1, "6s");
        var anotherKind = state.Move(1, "6s 6c");
        var higher = state.Move(1, "10h");

        Assert.Equal(MoveRefusal.DoesNotBeat, lower.Refusal);
        Assert.Same(state, lower.State);
        Assert.Empty(lower.Events);
        Assert.False(lower.Accepted);
        Assert.Equal(MoveRefusal.DoesNotBeat, anotherKind.Refusal);
        Assert.True(higher.Accepted);
    }

    /// <summary>"Trong trường hợp không có bài lớn hơn có thể chặn được người chơi đó sẽ mất lượt."</summary>
    [Fact]
    public void A_seat_that_passed_is_skipped_until_the_trick_ends()
    {
        var state = Started(DealWith(firstSeat: 0, "5s 9s", "6s 10s", "7s"))
            .After((0, "5s"), (1, "6s"));

        var pass = state.Move(2, Pass);
        var afterPass = pass.State.After((0, "9s"));
        var answer = afterPass.Move(1, "10s");

        Assert.Equal(new TurnPassed(2, nextSeat: 0), Assert.Single(pass.Events));
        Assert.True(pass.State.Seats.Single(s => s.Seat == 2).HasPassed);
        Assert.Equal(Combo("6s"), pass.State.OnTable);       // a pass leaves the table as it is
        Assert.Equal(1, pass.State.OnTableSeat);
        Assert.Equal(1, afterPass.TurnSeat);
        // Seat 2 passed: after seat 1 the turn goes straight back to seat 0.
        Assert.Equal(new CardsPlayed(1, Combo("10s"), cardsLeft: 11, nextSeat: 0), Assert.Single(answer.Events));
        Assert.Equal(MoveRefusal.NotYourTurn, answer.State.Move(2, "7s").Refusal);
    }

    /// <summary>
    /// "Khi không có người chơi chặn được quân bài (hoặc bộ bài) vừa đánh thì lượt đánh kết thúc. Người vừa đánh có thể tiếp
    /// tục đánh ra quân bài tùy ý."
    /// </summary>
    [Fact]
    public void When_every_other_seat_has_passed_the_last_seat_that_played_leads_anything()
    {
        var state = Started(DealWith(firstSeat: 0, "5s", "6s 4d", "7s"))
            .After((0, "5s"), (1, "6s"), (2, Pass));

        var closing = state.Move(0, Pass);
        var lead = closing.State.Move(1, "4d");

        Assert.Equal([new TurnPassed(0, nextSeat: 1), new TrickReset(leaderSeat: 1)], closing.Events);
        Assert.Equal(1, closing.State.TurnSeat);
        Assert.Null(closing.State.OnTable);
        Assert.Null(closing.State.OnTableSeat);
        Assert.All(closing.State.Seats, s => Assert.False(s.HasPassed));
        // Anything: a card below the one that won the trick, and seat 2 is back in.
        Assert.Equal(new CardsPlayed(1, Combo("4d"), cardsLeft: 11, nextSeat: 2), Assert.Single(lead.Events));
    }

    /// <summary>
    /// "Người vừa đánh có thể tiếp tục đánh": the seat that played last leads — not the seat after the one whose pass ended
    /// the trick. Seat 1 passed first, seat 2 played, seat 0 passes last: the turn goes to seat 2, over seat 1.
    /// </summary>
    [Fact]
    public void The_seat_that_won_the_trick_leads_even_when_it_is_not_the_next_seat()
    {
        var state = Started(DealWith(firstSeat: 0, "5s", "6s", "7s 3d"))
            .After((0, "5s"), (1, Pass), (2, "7s"));

        var closing = state.Move(0, Pass);

        Assert.Equal([new TurnPassed(0, nextSeat: 2), new TrickReset(leaderSeat: 2)], closing.Events);
        Assert.Equal(2, closing.State.TurnSeat);
        Assert.Equal(MoveRefusal.NotYourTurn, closing.State.Move(1, "6s").Refusal);
        Assert.True(closing.State.Move(2, "3d").Accepted);
    }

    [Fact]
    public void With_two_players_every_pass_ends_the_trick()
    {
        var state = Started(DealWith(firstSeat: 1, "8h", "8s")).After((1, "8s"));

        var pass = state.Move(0, Pass);

        Assert.Equal([new TurnPassed(0, nextSeat: 1), new TrickReset(leaderSeat: 1)], pass.Events);
    }

    [Fact]
    public void A_seat_that_leads_cannot_pass()
    {
        var opening = Started(DealWith(firstSeat: 0, "5s", "6s"));
        var afterTrick = opening.After((0, "5s"), (1, Pass));

        Assert.Equal(MoveRefusal.MustLead, opening.Move(0, Pass).Refusal);
        Assert.Equal(MoveRefusal.MustLead, afterTrick.Move(0, Pass).Refusal);
        Assert.Same(opening, opening.Move(0, Pass).State);
        Assert.Equal(MoveRefusal.MustLead, Round.Check(opening, 0, Move.Pass));
    }

    [Fact]
    public void Only_the_seat_to_act_may_move_and_only_a_seat_of_the_round()
    {
        var state = Started(DealWith(firstSeat: 0, (0, "5s"), (1, "6s"), (3, "7s")));

        Assert.Equal(MoveRefusal.NotYourTurn, state.Move(1, "6s").Refusal);
        Assert.Equal(MoveRefusal.NotYourTurn, state.Move(3, Pass).Refusal);
        Assert.Equal(MoveRefusal.NotInRound, state.Move(2, "5s").Refusal);
        Assert.Equal(MoveRefusal.NotInRound, state.Move(-1, Pass).Refusal);
        Assert.Empty(state.Move(1, "6s").Events);
        Assert.Throws<ArgumentException>(() => state.HandOf(2));
    }

    [Fact]
    public void Cards_a_client_cannot_have_meant_are_refused_each_with_its_own_reason()
    {
        var state = Started(DealWith(firstSeat: 0, "5s 5c 9d", "6s"));
        var held = CardOf("5s").Code;

        Assert.Equal(MoveRefusal.NoCards, Round.Play(state, 0, null).Refusal);
        Assert.Equal(MoveRefusal.NoCards, Round.Play(state, 0, []).Refusal);
        Assert.Equal(MoveRefusal.UnknownCard, Round.Play(state, 0, [held, -1]).Refusal);
        Assert.Equal(MoveRefusal.UnknownCard, Round.Play(state, 0, [52]).Refusal);
        Assert.Equal(MoveRefusal.RepeatedCard, Round.Play(state, 0, [held, held]).Refusal);
        Assert.Equal(MoveRefusal.CardNotHeld, Round.Play(state, 0, Codes("6s")).Refusal);
        Assert.Equal(MoveRefusal.CardNotHeld, Round.Play(state, 0, Codes("5s 5c 6s")).Refusal);
        Assert.Equal(MoveRefusal.NotACombination, Round.Play(state, 0, Codes("5s 9d")).Refusal);
        Assert.Same(state, Round.Play(state, 0, Codes("5s 9d")).State);
        Assert.Empty(Round.Play(state, 0, Codes("5s 9d")).Events);
        // The turn is judged first: a seat that is not to act learns that, whatever it sent.
        Assert.Equal(MoveRefusal.NotYourTurn, Round.Play(state, 1, [52, 52]).Refusal);
        Assert.True(Round.Play(state, 0, Codes("5c 5s")).Accepted);
    }

    /// <summary>
    /// The client's PLAY button never compares one card with one card (TienLenFullScreenGameView.ts:463): against a two
    /// it lets the player send any card that belongs to a bomb. The rules refuse it.
    /// </summary>
    [Fact]
    public void One_card_of_a_bomb_does_not_beat_a_two_although_the_client_lets_the_player_send_it()
    {
        var state = Started(DealWith(firstSeat: 0, "2c", "3c 3d 3h 5c 9s 9c 10s 10h Js Jd Qs 2d 2h")).After((0, "2c"));

        Assert.Equal(MoveRefusal.DoesNotBeat, state.Move(1, "9s").Refusal);
        Assert.True(state.Move(1, "9s 9c 10s 10h Js Jd").Accepted);
        Assert.True(state.Move(1, "2d").Accepted);
    }

    /// <summary>"Ván bài kết thúc khi 1 trong các người chơi đã đánh hết bài trên tay. Một người về nhất thì kết thúc ván chơi."</summary>
    [Fact]
    public void The_round_ends_the_moment_a_seat_plays_its_last_card()
    {
        var state = Started(DealOf(firstSeat: 0, LongRun, Clubs))
            .After((0, "3s 4s 5s 6s 7s 8s 9s 10s Js Qs Ks As"), (1, Pass));

        var last = state.Move(0, "2h");

        Assert.True(last.State.IsFinished);
        Assert.Null(last.State.TurnSeat);
        var finished = Assert.IsType<RoundFinished>(Assert.Single(last.Events));
        Assert.Same(last.State.Outcome, finished.Outcome);
        Assert.Equal(0, finished.Outcome.WinnerSeat);
        Assert.Null(finished.Outcome.InstantWin);
        Assert.Equal(Combo("2h"), finished.Outcome.FinishingPlay);
        Assert.False(finished.Outcome.ThreeOfSpadesFinish);
        Assert.Equal([new SeatHand(0, CardSet.Empty), new SeatHand(1, Cards(Clubs))], finished.Outcome.Hands);

        // Nothing moves any more.
        Assert.Equal(MoveRefusal.RoundFinished, last.State.Move(1, "3c").Refusal);
        Assert.Equal(MoveRefusal.RoundFinished, last.State.Move(0, Pass).Refusal);
        Assert.Equal(MoveRefusal.RoundFinished, last.State.Move(7, Pass).Refusal);
        Assert.Throws<InvalidOperationException>(() => Round.TimeoutMove(last.State));
    }

    /// <summary>"Đút 3 Bích: Là chơi mà người chơi sẽ đánh cây 3 bích cuối cùng của bài mình và thắng."</summary>
    [Fact]
    public void Going_out_on_the_three_of_spades_alone_is_marked_in_the_outcome()
    {
        var state = Started(DealWith(firstSeat: 0, "3s 4c 5c 6c 7c 8c 9c 10c Jc Qc Kc Ac 2h", string.Empty))
            .After((0, "4c 5c 6c 7c 8c 9c 10c Jc Qc Kc Ac"), (1, Pass), (0, "2h"), (1, Pass));

        var last = state.Move(0, "3s");

        Assert.True(last.State.IsFinished);
        Assert.True(last.State.Outcome!.ThreeOfSpadesFinish);
    }

    [Fact]
    public void Going_out_on_a_pair_or_a_straight_that_holds_the_three_of_spades_is_not()
    {
        var pair = Started(DealWith(firstSeat: 0, "3s 3d 5c 6c 7c 8c 9c 10c Jc Qc Kc Ac 2h", string.Empty))
            .After((0, "5c 6c 7c 8c 9c 10c Jc Qc Kc Ac"), (1, Pass), (0, "2h"), (1, Pass), (0, "3s 3d"));
        var straight = Started(DealWith(firstSeat: 0, "3s 4c 5c 6c 7c 8c 9c 10c Jc Qc Kc Ac 2h", string.Empty))
            .After((0, "6c 7c 8c 9c 10c Jc Qc Kc Ac"), (1, Pass), (0, "2h"), (1, Pass), (0, "3s 4c 5c"));
        var otherCard = Started(DealWith(firstSeat: 0, "3c 4c 5c 6c 7c 8c 9c 10c Jc Qc Kc Ac 2h", string.Empty))
            .After((0, "4c 5c 6c 7c 8c 9c 10c Jc Qc Kc Ac"), (1, Pass), (0, "2h"), (1, Pass), (0, "3c"));

        Assert.True(pair.IsFinished && straight.IsFinished && otherCard.IsFinished);
        Assert.False(pair.Outcome!.ThreeOfSpadesFinish);
        Assert.False(straight.Outcome!.ThreeOfSpadesFinish);
        Assert.False(otherCard.Outcome!.ThreeOfSpadesFinish);
    }

    /// <summary>
    /// "Hết 30s, người chơi không thực hiện bất cứ thao tác nào thì máy sẽ tự động 'Bỏ lượt'" — and when the seat leads, where
    /// a pass is not allowed and would leave the table stuck, its lowest card alone (owner decision 2026-10-09). The
    /// lowest card is the weakest one, not the smallest code: seat 1 holds A♣ (code 1) and 2♠ (code 4), and plays 3♣.
    /// </summary>
    [Fact]
    public void The_timeout_move_is_a_pass_or_the_lowest_card_alone_when_the_seat_leads()
    {
        var leading = Started(DealOf(firstSeat: 1, LongRun, Clubs));
        var answering = leading.After((1, "5c"));

        Assert.Equal(Move.Play(Cards("3c")), Round.TimeoutMove(leading));
        Assert.Equal(Move.Pass, Round.TimeoutMove(answering));
        Assert.True(Round.TimeoutMove(answering).IsPass);
        Assert.False(Round.TimeoutMove(leading).IsPass);

        var led = Round.Apply(leading, 1, Round.TimeoutMove(leading));
        Assert.Equal(new CardsPlayed(1, Combo("3c"), cardsLeft: 12, nextSeat: 0), Assert.Single(led.Events));
    }

    /// <summary>
    /// A pass that ends the trick clears the table, and is still told as a pass — never as "a play of no cards", which
    /// the client would count wrongly. (Ported from the inherited
    /// <c>Pass_that_closes_the_round_is_reported_as_a_pass_not_an_empty_play</c>.)
    /// </summary>
    [Fact]
    public void A_timeout_pass_that_ends_the_trick_is_told_as_a_pass()
    {
        var state = Started(DealWith(firstSeat: 0, "3s", "4s")).After((0, "3s"));

        var timedOut = Round.Apply(state, 1, Round.TimeoutMove(state));

        Assert.True(timedOut.Accepted);
        Assert.Null(timedOut.State.OnTable);
        Assert.Equal([new TurnPassed(1, nextSeat: 0), new TrickReset(leaderSeat: 0)], timedOut.Events);
        Assert.DoesNotContain(timedOut.Events, e => e is CardsPlayed);
    }

    /// <summary>(Ported from the inherited <c>An_explicit_pass_never_carries_cards</c>.)</summary>
    [Fact]
    public void A_pass_in_the_middle_of_a_trick_is_one_event_and_no_reset()
    {
        var state = Started(DealWith(firstSeat: 0, "3s", "4s", "5s")).After((0, "3s"));

        var passed = state.Move(1, Pass);

        Assert.Equal(new TurnPassed(1, nextSeat: 2), Assert.Single(passed.Events));
        Assert.Equal(Combo("3s"), passed.State.OnTable);
    }

    [Fact]
    public void A_move_is_checked_without_being_made()
    {
        var state = Started(DealWith(firstSeat: 0, "9s 9c", "6s 10h")).After((0, "9s"));

        Assert.Null(Round.Check(state, 1, Play("10h")));
        Assert.Null(Round.Check(state, 1, Move.Pass));
        Assert.Equal(MoveRefusal.DoesNotBeat, Round.Check(state, 1, Play("6s")));
        Assert.Equal(MoveRefusal.CardNotHeld, Round.Check(state, 1, Play("9c")));
        Assert.Equal(MoveRefusal.NotYourTurn, Round.Check(state, 0, Play("9c")));
        Assert.Equal(1, state.TurnSeat);
    }

    [Fact]
    public void A_play_has_at_least_one_card() =>
        Assert.Throws<ArgumentException>(() => Move.Play(CardSet.Empty));
}
