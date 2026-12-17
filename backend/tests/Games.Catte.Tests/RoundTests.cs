using static Games.Catte.Tests.TestCards;

namespace Games.Catte.Tests;

public sealed class RoundTests
{
    // Three seats, no instant win; seat 0 leads round 1.
    private static Deal ThreeSeats() => DealOf(0, new Dictionary<int, string>
    {
        [0] = "As 7s 9h 4d 8c 2c",
        [1] = "Ks 10h Jd 6c 3s 5h",
        [2] = "Qs 8h Kd 5c 4s 6d",
    });

    [Fact]
    public void A_round_goes_through_six_rounds_and_the_highest_last_card_of_the_shown_suit_wins()
    {
        var state = Started(ThreeSeats());
        Assert.Equal(0, state.TurnSeat);

        // Round 1: the ace of spades takes it; the others lay a card face down.
        state = state.Up(0, "As").Down(1, "3s").Down(2, "4s");
        Assert.Equal(2, state.RoundNumber);
        Assert.Equal(0, state.TurnSeat);

        // Round 2: 10h beats 9h; seat 2 cannot beat 10h with 8h.
        state = state.Up(0, "9h").Up(1, "10h").Down(2, "5c");
        Assert.Equal(1, state.TurnSeat);

        // Round 3, round 4: seat 2 takes both.
        state = state.Up(1, "Jd").Up(2, "Kd").Down(0, "2c");
        state = state.Up(2, "6d").Down(0, "8c").Down(1, "6c");
        Assert.Equal(Round.ShowRound, state.RoundNumber);
        Assert.Equal(2, state.TurnSeat);
        Assert.Equal([0, 1, 2, 2], state.TrickWinners);
        Assert.Equal((1, 1, 2), (state.SeatOf(0).TricksWon, state.SeatOf(1).TricksWon, state.SeatOf(2).TricksWon));
        Assert.All(state.Seats, seat => Assert.False(seat.ShutOut));

        // Round 5: nobody beats 8h; round 6 is shown by seat 2 first — Qs — and Ks of seat 1 takes the round.
        state = state.Up(2, "8h").Up(0, "4d").Up(1, "5h");
        var outcome = state.Outcome!;
        Assert.Equal(RoundEnding.Showdown, outcome.Ending);
        Assert.Equal(2, outcome.ShowdownLeader);
        Assert.Equal(1, outcome.WinnerSeat);
        Assert.Equal(C("Qs"), outcome.SeatOf(2).LastCard);
        Assert.Equal(C("Ks"), outcome.SeatOf(1).LastCard);
        Assert.Equal(C("7s"), outcome.SeatOf(0).LastCard);

        // A loser of round 6 pays 6 less its tricks of rounds 1 to 4 (Q2).
        Assert.Equal([5, 0, 4], outcome.Seats.Select(seat => seat.Bill));
    }

    [Fact]
    public void A_card_face_up_beats_only_the_highest_of_its_suit_and_the_beaten_card_turns_over()
    {
        var state = Started(ThreeSeats()).Up(0, "As").Down(1, "3s").Down(2, "4s").Up(0, "9h");

        // A higher card of another suit does not beat; a card face down always goes.
        Assert.Equal(MoveRefusal.MustBeat, Round.Check(state, 1, Move.Up(C("Ks"))));
        Assert.Equal(MoveRefusal.MustBeat, Round.Check(state, 1, Move.Up(C("5h"))));
        Assert.Null(Round.Check(state, 1, Move.Down(C("Ks"))));

        state = state.Up(1, "10h");
        Assert.Equal((1, C("10h")), state.Highest);
        Assert.True(state.SeatOf(0).Played[1].Beaten);
        Assert.False(state.SeatOf(0).Played[1].Showing(2));

        // 8h beat 9h but not 10h: the highest is what a card must beat.
        Assert.Equal(MoveRefusal.MustBeat, Round.Check(state, 2, Move.Up(C("8h"))));
    }

    [Fact]
    public void A_seat_may_lay_a_card_face_down_when_it_could_beat()
    {
        // The client lets it (CatteController.ts:693-695); the lead kept it (Q4).
        var state = Started(ThreeSeats()).Up(0, "As").Down(1, "3s").Down(2, "4s").Up(0, "9h");
        Assert.Null(Round.Check(state, 1, Move.Down(C("10h"))));
    }

    [Fact]
    public void The_rules_refuse_what_is_not_a_move_and_leave_the_round_as_it_was()
    {
        var state = Started(ThreeSeats());
        Assert.Equal(MoveRefusal.MustPlayFaceUp, Round.Check(state, 0, Move.Down(C("As"))));
        Assert.Equal(MoveRefusal.NotYourTurn, Round.Check(state, 1, Move.Up(C("Ks"))));
        Assert.Equal(MoveRefusal.NotYourTurn, Round.Check(state, 5, Move.Up(C("Ks"))));
        Assert.Equal(MoveRefusal.NotInHand, Round.Check(state, 0, Move.Up(C("Ks"))));

        var refused = Round.Apply(state, 0, Move.Down(C("As")));
        Assert.Same(state, refused.State);
        Assert.Empty(refused.Events);
    }

    [Fact]
    public void Round_five_takes_every_card_face_up_and_none_face_down()
    {
        var state = Started(ThreeSeats())
            .Up(0, "As").Down(1, "3s").Down(2, "4s")
            .Up(0, "9h").Up(1, "10h").Down(2, "5c")
            .Up(1, "Jd").Up(2, "Kd").Down(0, "2c")
            .Up(2, "6d").Down(0, "8c").Down(1, "6c");

        Assert.Equal(MoveRefusal.MustPlayFaceUp, Round.Check(state, 2, Move.Down(C("8h"))));
        state = state.Up(2, "8h");

        // Any card face up, beating or not; face down never.
        Assert.Null(Round.Check(state, 0, Move.Up(C("7s"))));
        Assert.Equal(MoveRefusal.MustPlayFaceUp, Round.Check(state, 0, Move.Down(C("4d"))));
    }

    [Fact]
    public void The_winner_of_round_five_is_the_highest_card_of_the_suit_it_was_led_in()
    {
        var state = Started(ThreeSeats())
            .Up(0, "As").Down(1, "3s").Down(2, "4s")
            .Up(0, "9h").Up(1, "10h").Down(2, "5c")
            .Up(1, "Jd").Up(2, "Kd").Down(0, "2c")
            .Up(2, "6d").Down(0, "8c").Down(1, "6c");

        // Seat 2 leads Qs; seat 1's Ks "cúp"s it: seat 1 shows first in round 6, its 5h; seat 2's 8h takes the round.
        state = state.Up(2, "Qs").Up(0, "7s").Up(1, "Ks");
        var outcome = state.Outcome!;
        Assert.Equal(1, outcome.ShowdownLeader);
        Assert.Equal(2, outcome.WinnerSeat);
        Assert.Equal([5, 5, 0], outcome.Seats.Select(seat => seat.Bill));
    }

    [Fact]
    public void A_seat_with_no_trick_after_round_four_is_shut_out_and_pays_eight_and_two_an_ace_it_holds()
    {
        var deal = DealOf(0, new Dictionary<int, string>
        {
            [0] = "Ks Qs Js 10s 9h 8h",
            [3] = "Ah Ad 2s 3s 4c 5c",
        });
        var state = Started(deal).Up(0, "Ks").Down(3, "4c").Up(0, "Qs").Down(3, "5c").Up(0, "Js").Down(3, "2s");
        var last = Round.Apply(state, 0, Move.Up(C("10s")));
        last = Round.Apply(last.State, 3, Move.Down(C("3s")));

        var played = Assert.IsType<CardPlayed>(last.Events[0]);
        Assert.Equal([3], played.ShutOut);
        Assert.Null(played.NextSeat);
        var outcome = Assert.IsType<RoundFinished>(last.Events[1]).Outcome;
        Assert.Equal(RoundEnding.LastStanding, outcome.Ending);
        Assert.Equal(0, outcome.WinnerSeat);
        Assert.Null(outcome.ShowdownLeader);
        var shutOut = outcome.SeatOf(3);
        Assert.True(shutOut.ShutOut);
        Assert.Equal(2, shutOut.AcesHeld);
        Assert.Equal(8 + (2 * 2), shutOut.Bill);
    }

    [Fact]
    public void An_ace_laid_face_down_is_not_held_and_costs_nothing_more()
    {
        // The lead's answer, Q1: only the aces still in hand after round 4.
        var deal = DealOf(0, new Dictionary<int, string>
        {
            [0] = "Ks Qs Js 10s 9h 8h",
            [3] = "Ah Ad 2s 3s 4c 5c",
        });
        var state = Started(deal).Up(0, "Ks").Down(3, "Ah").Up(0, "Qs").Down(3, "5c").Up(0, "Js").Down(3, "2s").Up(0, "10s").Down(3, "3s");
        var shutOut = state.Outcome!.SeatOf(3);
        Assert.Equal(1, shutOut.AcesHeld);
        Assert.Equal(8 + 2, shutOut.Bill);
    }

    [Fact]
    public void Seats_shut_out_sit_out_rounds_five_and_six_and_the_others_play_on()
    {
        var deal = DealOf(1, new Dictionary<int, string>
        {
            [1] = "As Ks 9h 4d 8c 2c",
            [2] = "Qh 10h Jd 6c 3s 5h",
            [4] = "Ad 8h 7d 5c 4s 6d",
        });

        // Seat 1 takes rounds 1 and 2, seat 4 rounds 3 and 4: seat 2 has no trick.
        var state = Started(deal)
            .Up(1, "As").Down(2, "3s").Down(4, "4s")
            .Up(1, "Ks").Down(2, "5h").Down(4, "5c")
            .Up(1, "4d").Down(2, "6c").Up(4, "Ad");
        var end = Round.Apply(state.Up(4, "6d").Down(1, "8c"), 2, Move.Down(C("Jd")));
        var played = Assert.IsType<CardPlayed>(Assert.Single(end.Events));
        Assert.Equal([2], played.ShutOut);
        Assert.Equal(4, played.NextSeat);
        Assert.Equal(Round.ShowRound, played.NextRound);

        // Round 5: seat 4 leads, then seat 1; seat 2 never plays again.
        state = end.State.Up(4, "7d");
        Assert.Equal(1, state.TurnSeat);
        state = state.Up(1, "9h");
        var outcome = state.Outcome!;
        Assert.Equal(4, outcome.ShowdownLeader);
        Assert.Equal(4, outcome.WinnerSeat);
        Assert.Null(outcome.SeatOf(2).LastCard);
        Assert.Equal([6 - 2, 8, 0], outcome.Seats.Select(seat => seat.Bill));
    }

    [Fact]
    public void The_seat_that_won_the_last_round_leads_the_next()
    {
        var state = Started(ThreeSeats()).Up(0, "As").Down(1, "3s").Down(2, "4s").Up(0, "9h").Up(1, "10h").Down(2, "5c");
        Assert.Equal(1, state.Leader);
        Assert.Equal(1, state.TurnSeat);
        Assert.Empty(state.Trick);
    }

    [Fact]
    public void Play_goes_round_the_seats_in_ascending_order_from_the_leader()
    {
        var deal = DealOf(4, new Dictionary<int, string>
        {
            [1] = "As Ks 9h 4d 8c 2c",
            [2] = "Qh 10h Jd 6c 3s 5h",
            [4] = "Ad 8h 7d 5c 4s 6d",
        });
        var state = Started(deal);
        Assert.Equal(4, state.TurnSeat);
        state = state.Up(4, "4s");
        Assert.Equal(1, state.TurnSeat);
        state = state.Up(1, "Ks");
        Assert.Equal(2, state.TurnSeat);
    }

    [Fact]
    public void The_machine_leads_its_lowest_card_face_up_and_follows_with_it_face_down()
    {
        var state = Started(ThreeSeats());
        Assert.Equal(Move.Up(C("2c")), Round.TimeoutMove(state));
        state = state.Up(0, "As");
        Assert.Equal(Move.Down(C("3s")), Round.TimeoutMove(state));

        var five = Started(ThreeSeats())
            .Up(0, "As").Down(1, "3s").Down(2, "4s")
            .Up(0, "9h").Up(1, "10h").Down(2, "5c")
            .Up(1, "Jd").Up(2, "Kd").Down(0, "2c")
            .Up(2, "6d").Down(0, "8c").Down(1, "6c")
            .Up(2, "8h");
        Assert.Equal(Move.Up(C("4d")), Round.TimeoutMove(five));
        Assert.Null(Round.Check(five, 0, Round.TimeoutMove(five)));
    }

    [Fact]
    public void A_two_is_the_lowest_card_and_an_ace_the_highest()
    {
        Assert.True(C("As").Beats(C("Ks")));
        Assert.True(C("3s").Beats(C("2s")));
        Assert.False(C("2s").Beats(C("As")));
        Assert.False(C("Ah").Beats(C("2s")));
        Assert.Equal(C("2h"), S("As 2h Kd").LowestRank);
    }

    [Fact]
    public void A_view_holds_its_own_cards_and_no_card_another_seat_laid_face_down()
    {
        var state = Started(ThreeSeats()).Up(0, "As").Down(1, "3s");
        var view = Round.ViewOf(state, 1);
        Assert.Equal(S("Ks 10h Jd 6c 5h"), view.Hand);
        Assert.Equal(C("3s"), view.LastPlayed);

        var seen = Round.PublicOf(state);
        Assert.Equal(new ShownCard(C("As"), Showing: true), seen.SeatOf(0).Played[0]);
        Assert.Equal(new ShownCard(null, Showing: false), seen.SeatOf(1).Played[0]);
        Assert.Equal(5, seen.SeatOf(1).CardsLeft);
        Assert.Equal(6, seen.SeatOf(2).CardsLeft);
    }
}
