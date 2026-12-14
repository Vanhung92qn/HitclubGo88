using Games.Phom.FlatEats;
using Games.Phom.RisingEats;
using static Games.Phom.Tests.TestCards;

namespace Games.Phom.Tests;

/// <summary>
/// Hitclub's and Go88's Phỏm (<see cref="RisingEatsRules"/>, docs/cong/SO-LUAT-NHOM-A.md §17.1: F1 the price of an eat, F2 a win
/// by a lay or a send, F3 who covers) beside Sunwin's (<see cref="FlatEatsRules"/>): each round is played under both on the same
/// moves, and the money of each is worked out by hand. Settled without rake, so the nets are the bills.
/// </summary>
public sealed class RisingEatsTests
{
    private static readonly PhomRuleSet Flat = FlatEatsRules.Rules;
    private static readonly PhomRuleSet Rising = RisingEatsRules.Rules;

    [Fact]
    public void A_card_eaten_costs_by_what_its_eater_ate_before_and_a_win_by_its_kind()
    {
        // F1: the first card a seat eats 1, every later one 2, the final card 4. Sunwin: 1, and 4 for the final card.
        int[] eats(PhomRuleSet rules) => [rules.EatPriceInStakes(0, false), rules.EatPriceInStakes(1, false), rules.EatPriceInStakes(2, false), rules.EatPriceInStakes(0, true), rules.EatPriceInStakes(2, true)];
        Assert.Equal([1, 2, 2, 4, 4], eats(Rising));
        Assert.Equal([1, 1, 1, 4, 4], eats(Flat));

        // A full win 10, every other win 5. Sunwin: 5 for both, and no win by a lay or a send.
        Assert.Equal(
            [5, 10, 5, 5, 5],
            new[]
            {
                Rising.WinPriceInStakes(RoundEnding.Win, false), Rising.WinPriceInStakes(RoundEnding.Win, true), Rising.WinPriceInStakes(RoundEnding.DryWin, false),
                Rising.WinPriceInStakes(RoundEnding.LaidWin, false), Rising.WinPriceInStakes(RoundEnding.SentWin, false),
            });
        Assert.Equal([5, 5, 5], new[] { Flat.WinPriceInStakes(RoundEnding.Win, false), Flat.WinPriceInStakes(RoundEnding.Win, true), Flat.WinPriceInStakes(RoundEnding.DryWin, false) });
        Assert.Throws<ArgumentOutOfRangeException>(() => Flat.WinPriceInStakes(RoundEnding.LaidWin, false));
        Assert.Throws<ArgumentOutOfRangeException>(() => Flat.WinPriceInStakes(RoundEnding.SentWin, false));
        Assert.Throws<ArgumentOutOfRangeException>(() => Rising.WinPriceInStakes(RoundEnding.Played, false));
        Assert.Throws<ArgumentOutOfRangeException>(() => Rising.EatPriceInStakes(-1, false));
        Assert.True(Rising.WinsWithOneCardLeft);
        Assert.False(Flat.WinsWithOneCardLeft);
    }

    [Fact]
    public void Three_cards_eaten_before_the_laying_turn_cost_one_two_two_and_only_Sunwin_makes_their_owner_cover()
    {
        var flat = ThreePlainEats(Flat).Do(1, Move.Declare).Outcome!;
        var rising = ThreePlainEats(Rising).Do(1, Move.Declare).Outcome!;
        Assert.Equal([1, 1, 1], flat.Eats.Select(eat => eat.PriceInStakes));
        Assert.Equal([1, 2, 2], rising.Eats.Select(eat => eat.PriceInStakes));

        // Sunwin: seat 0 lost three cards to the winner and covers, 1 + 1 + 1 + 5. Here nobody ate a final card, so nobody covers
        // (F3): 1 + 2 + 2 + 5.
        Assert.Equal(((int?)0, ResultPlace.CoveredWin, ResultPlace.CoversTable), (flat.CoveringSeat, flat.SeatOf(1).Place, flat.SeatOf(0).Place));
        Assert.Equal(((int?)null, ResultPlace.Win, ResultPlace.None), (rising.CoveringSeat, rising.SeatOf(1).Place, rising.SeatOf(0).Place));
        Assert.Equal([-8, 8], Nets(flat, 1));
        Assert.Equal([-10, 10], Nets(rising, 1));
    }

    [Fact]
    public void A_winner_that_ate_the_last_final_card_is_paid_by_every_seat_and_three_eats_make_nobody_cover()
    {
        // MaximumLossTests' round: seat 1 eats three cards of seat 0, K♦ as its final card, and declares with A♣ out of a meld.
        var flat = MaximumLossTests.ThreeEatsOfSeatZero(Flat, "Ac").Do(1, Move.Declare).Outcome!;
        var rising = MaximumLossTests.ThreeEatsOfSeatZero(Rising, "Ac").Do(1, Move.Declare).Outcome!;
        Assert.Equal([1, 1, 4], flat.Eats.Select(eat => eat.PriceInStakes));
        Assert.Equal([1, 2, 4], rising.Eats.Select(eat => eat.PriceInStakes));

        // Sunwin: seat 0 covers for its three cards, 1 + 1 + 4 + 5. Here the winner ate the last final card itself: nobody covers
        // (F3 iii), 1 + 2 + 4 + 5.
        Assert.Equal(((int?)0, ResultPlace.CoveredWin), (flat.CoveringSeat, flat.SeatOf(1).Place));
        Assert.Equal(((int?)null, ResultPlace.Win), (rising.CoveringSeat, rising.SeatOf(1).Place));
        Assert.Equal([-11, 11], Nets(flat, 1));
        Assert.Equal([-12, 12], Nets(rising, 1));
    }

    [Fact]
    public void The_seat_that_ate_the_last_final_card_covers_a_win_in_the_winners_laying_turn()
    {
        // §17.1's example, four seats at 100: in the laying turns B eats A's K♠ as its final card, then D draws K♣ and wins.
        var flat = FourSeats(Flat, "9h", "10c", "9s Kc Ad").Do(2, Move.Draw).Do(2, Move.Discard(C("9s"))).Do(3, Move.Draw).Do(3, Move.Declare).Outcome!;
        var rising = FourSeats(Rising, "9h", "10c", "9s Kc Ad").Do(2, Move.Draw).Do(2, Move.Discard(C("9s"))).Do(3, Move.Draw).Do(3, Move.Declare).Outcome!;

        // Here B covers, 5 × 3 = 1,500; A and C pay nothing for the win, A pays B its final card (4).
        Assert.Equal((RoundEnding.Win, 3, (int?)1), (rising.Ending, rising.WinnerSeat, rising.CoveringSeat));
        Assert.Equal([ResultPlace.None, ResultPlace.CoversTable, ResultPlace.None, ResultPlace.CoveredWin], rising.Seats.Select(seat => seat.Place));
        Assert.Equal([-400, -1_100, 0, 1_500], Nets(rising, 100));

        // Sunwin: D ate no card, nobody covers; every seat pays 5.
        Assert.Equal((int?)null, flat.CoveringSeat);
        Assert.Equal([-900, -100, -500, 1_500], Nets(flat, 100));
    }

    [Fact]
    public void Nobody_covers_when_the_winner_ate_the_last_final_card()
    {
        // The same round, but C draws K♣ and throws it in its laying turn, and D eats it as its final card and wins: D ate the last final card,
        // so nobody covers (F3 iii) though B ate one before — A, B and C pay 500 each, A and C their final cards to B and D.
        var rising = FourSeats(Rising, "9h", "10c", "Kc 9s Ad").Do(2, Move.Draw).Do(2, Move.Discard(C("Kc"))).Do(3, Move.Eat).Do(3, Move.Declare).Outcome!;
        var flat = FourSeats(Flat, "9h", "10c", "Kc 9s Ad").Do(2, Move.Draw).Do(2, Move.Discard(C("Kc"))).Do(3, Move.Eat).Do(3, Move.Declare).Outcome!;

        Assert.Equal((RoundEnding.Win, 3, (int?)null), (rising.Ending, rising.WinnerSeat, rising.CoveringSeat));
        Assert.Equal([ResultPlace.None, ResultPlace.None, ResultPlace.None, ResultPlace.Win], rising.Seats.Select(seat => seat.Place));
        Assert.Equal([-900, -100, -900, 1_900], Nets(rising, 100));
        Assert.Equal([-900, -100, -900, 1_900], Nets(flat, 100));
    }

    [Fact]
    public void A_full_win_covered_costs_the_covering_seat_ten_for_every_other_seat()
    {
        // D holds three melds and draws 10♣ onto J♣ Q♣ K♣: every card in a meld. B ate the last final card: it pays 10 × 3.
        var rising = FourSeats(Rising, "Kc", "9h", "9s 10c Ad").Do(2, Move.Draw).Do(2, Move.Discard(C("9s"))).Do(3, Move.Draw).Do(3, Move.Declare).Outcome!;
        var flat = FourSeats(Flat, "Kc", "9h", "9s 10c Ad").Do(2, Move.Draw).Do(2, Move.Discard(C("9s"))).Do(3, Move.Draw).Do(3, Move.Declare).Outcome!;

        Assert.Equal(((int?)1, ResultPlace.CoveredFullWin, ResultPlace.CoversTable), (rising.CoveringSeat, rising.SeatOf(3).Place, rising.SeatOf(1).Place));
        Assert.Equal([-4, -26, 0, 30], Nets(rising, 1));

        // Sunwin: a full win is paid 5, and nobody covers.
        Assert.Equal(((int?)null, ResultPlace.FullWin), (flat.CoveringSeat, flat.SeatOf(3).Place));
        Assert.Equal([-9, -1, -5, 15], Nets(flat, 1));
    }

    [Fact]
    public void A_win_outside_the_winners_laying_turn_is_not_covered()
    {
        // Seat 0 eats seat 1's K♥ as its final card and lays. Seat 1, one discard short, plays a turn that is not its laying turn,
        // draws K♣ and wins: the last final eat was seat 0's, but the win is not in the laying turn — nobody covers.
        foreach (var rules in new[] { Flat, Rising })
        {
            var deal = DealOf(0, new Dictionary<int, string> { [0] = "Ks Kd 4c 7d 10s 2h 5c 8d Jh Ah", [1] = "2s 2c 2d 5h 6h 7h Jc Qc 9h" }, "3s 8s 9c 4d Kh Kc");
            var state = Round.Start(deal, rules).State
                .Do(0, Move.Discard(C("10s")))
                .Do(1, Move.Draw).Do(1, Move.Discard(C("3s")))
                .Do(0, Move.Draw).Do(0, Move.Discard(C("8s")))
                .Do(1, Move.Draw).Do(1, Move.Discard(C("9c")))
                .Do(0, Move.Draw).Do(0, Move.Discard(C("4d")))
                .Do(1, Move.Draw).Do(1, Move.Discard(C("Kh")))
                .Do(0, Move.Eat).Do(0, Move.Lay(CardSet.Empty)).Do(0, Move.Discard(C("Ah")))
                .Do(1, Move.Draw);
            Assert.False(state.IsLayingTurn);
            var outcome = state.Do(1, Move.Declare).Outcome!;

            Assert.Equal(((int?)null, ResultPlace.Win, ResultPlace.None), (outcome.CoveringSeat, outcome.SeatOf(1).Place, outcome.SeatOf(0).Place));
            Assert.Equal([4], outcome.Eats.Select(eat => eat.PriceInStakes));
            Assert.Equal([-1, 1], Nets(outcome, 1));
        }
    }

    [Fact]
    public void A_card_eaten_out_of_the_laying_turn_does_not_make_its_eater_cover()
    {
        // Seat 1 eats seat 0's K♥ in its first turn (1); seat 0 then draws K♣ in its own laying turn and wins. Nobody ate a final
        // card, so nobody covers: the eat that counts is the last FINAL eat, not the last eat (§17.1, "vòng cuối").
        foreach (var rules in new[] { Flat, Rising })
        {
            var deal = DealOf(0, new Dictionary<int, string> { [0] = "2s 2c 2d 5h 6h 7h Jc Qc 9h Kh", [1] = "Ks Kd 3c 4d 8s 10s Ad Qs 6d" }, "As 3s 8c Jd 10d 5s Kc");
            var state = Round.Start(deal, rules).State
                .Do(0, Move.Discard(C("Kh")))
                .Do(1, Move.Eat).Do(1, Move.Discard(C("3c")))
                .Do(0, Move.Draw).Do(0, Move.Discard(C("As")))
                .Do(1, Move.Draw).Do(1, Move.Discard(C("3s")))
                .Do(0, Move.Draw).Do(0, Move.Discard(C("8c")))
                .Do(1, Move.Draw).Do(1, Move.Discard(C("Jd")))
                .Do(0, Move.Draw).Do(0, Move.Discard(C("10d")))
                .Do(1, Move.Draw).Do(1, Move.Lay(CardSet.Empty)).Do(1, Move.Discard(C("5s")))
                .Do(0, Move.Draw);
            Assert.True(state.IsLayingTurn);
            var outcome = state.Do(0, Move.Declare).Outcome!;

            Assert.Equal(((int?)null, ResultPlace.Win, ResultPlace.None), (outcome.CoveringSeat, outcome.SeatOf(0).Place, outcome.SeatOf(1).Place));
            Assert.Equal([1], outcome.Eats.Select(eat => eat.PriceInStakes));
            Assert.Equal([4, -4], Nets(outcome, 1));
        }
    }

    [Fact]
    public void A_lay_down_to_one_card_in_the_laying_turn_wins_here_and_the_round_goes_on_at_Sunwin()
    {
        var melds = S("5s 6s 7s 9h 9d 9c Jd Qd Kd");
        var before = ThreePlainEats(Rising);

        // A hand laid down to one card could have declared (F2: "hạ còn một lá" is a win of the same hand).
        Assert.NotNull(Round.Wins(before.HandOf(1), before.SeatOf(1).Eaten));
        var won = Round.Apply(before, 1, Move.Lay(melds));
        Assert.True(won.Accepted);
        Assert.Collection(won.Events, told => Assert.IsType<MeldsLaid>(told), told => Assert.IsType<RoundFinished>(told));
        var outcome = won.State.Outcome!;
        Assert.Equal((RoundEnding.LaidWin, 1, 1, (int?)null), (outcome.Ending, outcome.WinnerSeat, outcome.FinishingSeat, outcome.CoveringSeat));
        Assert.Equal((ResultPlace.Win, ResultPlace.None), (outcome.SeatOf(1).Place, outcome.SeatOf(0).Place));
        Assert.Empty(outcome.WinningMelds);
        Assert.Equal(melds, CardSet.Of([.. outcome.Table.Where(meld => meld.Seat == 1).SelectMany(meld => meld.Meld.Cards)]));
        Assert.Equal(S("8c"), outcome.SeatOf(1).Hand);
        Assert.Equal([-10, 10], Nets(outcome, 1));
        NoTurnLeft(won.State);

        // Sunwin: the lay is all; the seat throws its last card.
        var flat = Round.Apply(ThreePlainEats(Flat), 1, Move.Lay(melds));
        Assert.IsType<MeldsLaid>(Assert.Single(flat.Events));
        Assert.Equal((1, TurnStep.Act, false), (flat.State.TurnSeat, flat.State.Step, flat.State.IsFinished));
    }

    [Fact]
    public void A_send_down_to_one_card_in_the_laying_turn_wins_here_and_the_round_goes_on_at_Sunwin()
    {
        // Seat 0 lays 4♣ 5♣ 6♣; seat 1 lays two melds in its laying turn, keeps K♦ 7♣ and sends 7♣ ("ù gửi", F2): paid as a win, 5.
        var flat = Round.Apply(SendingSeat(Flat), 1, Move.Send(S("7c")));
        var rising = Round.Apply(SendingSeat(Rising), 1, Move.Send(S("7c")));

        Assert.Collection(rising.Events, told => Assert.IsType<CardsSent>(told), told => Assert.IsType<RoundFinished>(told));
        var outcome = rising.State.Outcome!;
        Assert.Equal((RoundEnding.SentWin, 1, (int?)null), (outcome.Ending, outcome.WinnerSeat, outcome.CoveringSeat));
        Assert.Equal((ResultPlace.Win, ResultPlace.None), (outcome.SeatOf(1).Place, outcome.SeatOf(0).Place));
        Assert.Empty(outcome.WinningMelds);
        Assert.Equal(S("Kd"), outcome.SeatOf(1).Hand);
        Assert.Equal([-5, 5], Nets(outcome, 1));
        NoTurnLeft(rising.State);

        Assert.IsType<CardsSent>(Assert.Single(flat.Events));
        Assert.Equal((1, false), (flat.State.TurnSeat, flat.State.IsFinished));

        // Sending the whole hand is still refused.
        SendingSeat(Rising).Refuses(1, Move.Send(S("7c Kd")), MoveRefusal.CannotSend);
    }

    [Fact]
    public void A_win_by_a_send_after_a_final_eat_is_covered_by_the_eater()
    {
        // Seat 0 eats seat 1's K♥ as its final card and lays. Seat 1, one discard short, plays a turn more, then lays in its laying
        // turn and sends 7♣ onto 4♣ 5♣ 6♣ down to Q♦: a win by a send in the laying turn, so seat 0 covers (F3).
        var deal = DealOf(0, new Dictionary<int, string> { [0] = "4c 5c 6c Ks Kd 10s 2h Jh Ah 3d", [1] = "9s 9c 9d 9h 5h 6h 7h Qd 7c" }, "As 8s 3s 10d Kh Jc 8h");
        var state = Round.Start(deal, Rising).State
            .Do(0, Move.Discard(C("10s")))
            .Do(1, Move.Draw).Do(1, Move.Discard(C("As")))
            .Do(0, Move.Draw).Do(0, Move.Discard(C("8s")))
            .Do(1, Move.Draw).Do(1, Move.Discard(C("3s")))
            .Do(0, Move.Draw).Do(0, Move.Discard(C("10d")))
            .Do(1, Move.Draw).Do(1, Move.Discard(C("Kh")))
            .Do(0, Move.Eat).Do(0, Move.Lay(CardSet.Empty)).Do(0, Move.Discard(C("3d")))
            .Do(1, Move.Draw).Do(1, Move.Discard(C("Jc")))
            .Do(1, Move.Draw).Do(1, Move.Lay(S("9s 9c 9d 9h 5h 6h 7h 8h")));
        Assert.True(state.IsLayingTurn);

        var won = Round.Apply(state, 1, Move.Send(S("7c")));
        var outcome = won.State.Outcome!;
        Assert.Equal((RoundEnding.SentWin, (int?)0), (outcome.Ending, outcome.CoveringSeat));
        Assert.Equal((ResultPlace.CoveredWin, ResultPlace.CoversTable), (outcome.SeatOf(1).Place, outcome.SeatOf(0).Place));

        // Seat 0 is paid its final card (4) and covers the win (5 × 1).
        Assert.Equal([-1, 1], Nets(outcome, 1));
        NoTurnLeft(won.State);
    }

    [Fact]
    public void A_send_down_to_one_card_after_the_laying_turn_does_not_win()
    {
        // Seat 0 lays two melds and throws 2♥, which seat 1 eats as its final card: seat 0 plays a turn more, not a laying turn. It
        // draws 2♣ and sends it onto 2♠ 2♦ 2♥, down to Q♥ — no win: the round goes on, and seat 0 throws its last card.
        var deal = DealOf(0, new Dictionary<int, string> { [0] = "4c 5c 6c 7c 9s 9c 9d 9h Ks 2h", [1] = "2s 2d 5h 6h 7h Jd Qd 10s 3c" }, "As 8s 3s 10d Jc Qh 2c");
        var state = Round.Start(deal, Rising).State
            .Do(0, Move.Discard(C("Ks")))
            .Do(1, Move.Draw).Do(1, Move.Discard(C("As")))
            .Do(0, Move.Draw).Do(0, Move.Discard(C("8s")))
            .Do(1, Move.Draw).Do(1, Move.Discard(C("3s")))
            .Do(0, Move.Draw).Do(0, Move.Discard(C("10d")))
            .Do(1, Move.Draw).Do(1, Move.Discard(C("Jc")))
            .Do(0, Move.Draw).Do(0, Move.Lay(S("4c 5c 6c 7c 9s 9c 9d 9h"))).Do(0, Move.Discard(C("2h")))
            .Do(1, Move.Eat).Do(1, Move.Lay(CardSet.Empty)).Do(1, Move.Discard(C("10s")))
            .Do(0, Move.Draw);
        Assert.False(state.IsLayingTurn);

        var sent = Round.Apply(state, 0, Move.Send(S("2c")));
        Assert.IsType<CardsSent>(Assert.Single(sent.Events));
        Assert.Equal((S("Qh"), false), (sent.State.HandOf(0), sent.State.IsFinished));
        Assert.Equal(RoundEnding.Played, sent.State.Do(0, Move.Discard(C("Qh"))).Outcome!.Ending);
    }

    [Fact]
    public void Three_seats_a_lay_or_a_send_down_to_one_card_is_covered_by_the_last_final_eater_for_the_whole_table()
    {
        // ThreeSeats: B (1) ate A's K♠ as its final card; C (2) draws 10♥ in its laying turn. Laying all nine of its melded cards
        // leaves K♣ (a lay down to one card); laying 2♠ 2♣ 2♦ · 5♥…9♥ and sending K♣ onto K♦ K♥ K♠ leaves 10♥ (a sent win).
        var drawn = ThreeSeats(Rising, "10h").Do(2, Move.Draw);
        var byLay = drawn.Do(2, Move.Lay(S("2s 2c 2d 5h 6h 7h 8h 9h 10h")));
        var bySend = drawn.Do(2, Move.Lay(S("2s 2c 2d 5h 6h 7h 8h 9h"))).Do(2, Move.Send(S("Kc")));
        Assert.Equal((RoundEnding.LaidWin, 2, (int?)1), (byLay.Outcome!.Ending, byLay.Outcome.WinnerSeat, byLay.Outcome.CoveringSeat));
        Assert.Equal((RoundEnding.SentWin, 2, (int?)1), (bySend.Outcome!.Ending, bySend.Outcome.WinnerSeat, bySend.Outcome.CoveringSeat));

        // A pays B its final card (4); B covers the win for the whole table, 5 × 2; A pays nothing for it.
        foreach (var state in new[] { byLay, bySend })
        {
            Assert.Equal([ResultPlace.None, ResultPlace.CoversTable, ResultPlace.CoveredWin], state.Outcome!.Seats.Select(seat => seat.Place));
            Assert.Equal([-4, -6, 10], Nets(state.Outcome, 1));
            NoTurnLeft(state);
        }
    }

    [Fact]
    public void The_machine_never_lays_down_to_one_card_it_declares_and_a_send_it_makes_down_to_one_card_wins()
    {
        // C's turn runs out in its laying turn. With 10♥ the machine draws a hand that wins: it declares (Round.TimeoutMove), so a
        // lay of the machine always leaves two cards or more — the machine never wins by a lay.
        var wins = ThreeSeats(Rising, "10h");
        Assert.Equal(Move.Draw, Round.TimeoutMove(wins));
        wins = wins.Do(2, Move.Draw);
        Assert.Equal(Move.Declare, Round.TimeoutMove(wins));
        var declared = wins.Do(2, Move.Declare).Outcome!;
        Assert.Equal((RoundEnding.Win, (int?)1), (declared.Ending, declared.CoveringSeat));

        // With Q♦ it does not win: the machine lays its melds, two cards left, then sends K♣ onto B's kings — one card left in the
        // laying turn, a sent win as a player's send would be, covered by B. The same moves under Sunwin's rules play on.
        foreach (var rules in new[] { Rising, Flat })
        {
            var state = ThreeSeats(rules, "Qd");
            var moves = new List<Move>();
            while (!state.IsFinished && state.TurnSeat == 2)
            {
                var move = Round.TimeoutMove(state);
                moves.Add(move);
                state = state.Do(2, move);
            }

            if (rules == Rising)
            {
                Assert.Equal([Move.Draw, Move.Lay(S("2s 2c 2d 5h 6h 7h 8h 9h")), Move.Send(S("Kc"))], moves);
                var outcome = state.Outcome!;
                Assert.Equal((RoundEnding.SentWin, 2, (int?)1), (outcome.Ending, outcome.WinnerSeat, outcome.CoveringSeat));
                Assert.Equal(S("Qd"), outcome.SeatOf(2).Hand);
                Assert.Equal([-4, -6, 10], Nets(outcome, 1));
                NoTurnLeft(state);
            }
            else
            {
                Assert.Equal([Move.Draw, Move.Lay(S("2s 2c 2d 5h 6h 7h 8h 9h")), Move.Send(S("Kc")), Move.Discard(C("Qd"))], moves);
                // C throws its last card and the round goes on: A, one discard short (B ate its K♠), plays a turn more.
                Assert.Equal((false, (int?)0), (state.IsFinished, state.TurnSeat));
            }
        }
    }

    /// <summary>
    /// Seat 1 eats 7♠, 9♣ and K♦ of seat 0 before its laying turn — K♦ in its third turn, not a final card — then draws 8♣ in its
    /// laying turn: 5♠ 6♠ 7♠ · 9♥ 9♦ 9♣ · J♦ Q♦ K♦ and 8♣ out of a meld. The state is seat 1's, after the draw.
    /// </summary>
    private static RoundState ThreePlainEats(PhomRuleSet rules)
    {
        var deal = DealOf(0, new Dictionary<int, string> { [0] = "7s 9c Kd 2h 3c 8h 10c Qs Jh 6d", [1] = "5s 6s 9h 9d Jd Qd Ac 2d 4s" }, "10h 3d 5c 8c");
        var state = Round.Start(deal, rules).State
            .Do(0, Move.Discard(C("7s")))
            .Do(1, Move.Eat).Do(1, Move.Discard(C("2d")))
            .Do(0, Move.Draw).Do(0, Move.Discard(C("9c")))
            .Do(1, Move.Eat).Do(1, Move.Discard(C("4s")))
            .Do(0, Move.Draw).Do(0, Move.Discard(C("Kd")))
            .Do(1, Move.Eat).Do(1, Move.Discard(C("Ac")))
            .Do(0, Move.Draw).Do(0, Move.Discard(C("5c")))
            .Do(1, Move.Draw);
        Assert.True(state.IsLayingTurn && state.Eats.All(eat => !eat.IsFinal));
        return state;
    }

    /// <summary>
    /// Four seats — A (0) first, B (1), C (2), D (3) — none eaten before the laying turns: every seat throws the card it draws, A its
    /// 10♠ first. D holds 2♠ 2♣ 2♦ · 5♥ 6♥ 7♥ · J♣ Q♣ and <paramref name="dNinth"/>. In the laying turns A draws
    /// <paramref name="aFourth"/> and throws K♠; B eats it as its final card next to J♠ Q♠, lays and throws A♣. C is to draw;
    /// the stock left is <paramref name="stockLeft"/>.
    /// </summary>
    private static RoundState FourSeats(PhomRuleSet rules, string dNinth, string aFourth, string stockLeft)
    {
        var deal = DealOf(
            0,
            new Dictionary<int, string>
            {
                [0] = "Ks 4c 7d 10s 2h 5c 8d Jh Ah 6s",
                [1] = "Js Qs 3h 3d 8c 9d 4s 10h Ac",
                [2] = "3c 6d 10d Qh 4h 7s 5d 8h Kd",
                [3] = $"2s 2c 2d 5h 6h 7h Jc Qc {dNinth}",
            },
            $"As 3s 5s 8s 6c 7c 9c 4d Jd Qd Kh {aFourth} {stockLeft}");
        var state = Round.Start(deal, rules).State.Do(0, Move.Discard(C("10s")));
        foreach (var card in new[] { "As", "3s", "5s", "8s", "6c", "7c", "9c", "4d", "Jd", "Qd", "Kh" })
        {
            var seat = state.TurnSeat!.Value;
            state = state.Do(seat, Move.Draw).Do(seat, Move.Discard(C(card)));
        }

        state = state.Do(0, Move.Draw).Do(0, Move.Discard(C("Ks")))
            .Do(1, Move.Eat).Do(1, Move.Lay(CardSet.Empty)).Do(1, Move.Discard(C("Ac")));
        Assert.True(state.TurnSeat == 2 && state.IsLayingTurn && state.Eats.Single() is { EaterSeat: 1, VictimSeat: 0, IsFinal: true, PriceInStakes: 4 });
        return state;
    }

    /// <summary>
    /// Two seats, nobody eats. Seat 0 lays 4♣ 5♣ 6♣ in its laying turn; seat 1 draws 8♥ in its own and lays 9♠ 9♣ 9♦ 9♥ and
    /// 5♥ 6♥ 7♥ 8♥, keeping K♦ 7♣. The state is seat 1's, after the lay.
    /// </summary>
    private static RoundState SendingSeat(PhomRuleSet rules)
    {
        var deal = DealOf(0, new Dictionary<int, string> { [0] = "4c 5c 6c Ks 10s 2h Jh Ah 3d Qs", [1] = "9s 9c 9d 9h 5h 6h 7h Kd 7c" }, "As 8s 3s 10d Jc Kc 8h");
        var state = Round.Start(deal, rules).State
            .Do(0, Move.Discard(C("Ks")))
            .Do(1, Move.Draw).Do(1, Move.Discard(C("As")))
            .Do(0, Move.Draw).Do(0, Move.Discard(C("8s")))
            .Do(1, Move.Draw).Do(1, Move.Discard(C("3s")))
            .Do(0, Move.Draw).Do(0, Move.Discard(C("10d")))
            .Do(1, Move.Draw).Do(1, Move.Discard(C("Jc")))
            .Do(0, Move.Draw).Do(0, Move.Lay(CardSet.Empty)).Do(0, Move.Discard(C("Kc")))
            .Do(1, Move.Draw).Do(1, Move.Lay(S("9s 9c 9d 9h 5h 6h 7h 8h")));
        Assert.True(state.IsLayingTurn && state.HandOf(1) == S("Kd 7c"));
        return state;
    }

    /// <summary>
    /// Three seats — A (0) first, B (1), C (2) — every seat throws the card it draws until the laying turns, A its 10♠ first. In the
    /// laying turns A draws J♠ and throws K♠; B eats it as its final card next to K♦ K♥, lays them and throws A♣. C holds 2♠ 2♣ 2♦ ·
    /// 5♥ 6♥ 7♥ 8♥ 9♥ and K♣, and is to draw <paramref name="lastCard"/>.
    /// </summary>
    internal static RoundState ThreeSeats(PhomRuleSet rules, string lastCard)
    {
        var deal = DealOf(
            0,
            new Dictionary<int, string>
            {
                [0] = "Ks 4c 7d 10s 2h 5c 8d Jh Ah 6s",
                [1] = "Kd Kh 3h 3d 8c 9d 4s Jc Ac",
                [2] = "2s 2c 2d 5h 6h 7h 8h 9h Kc",
            },
            $"As 3s 5s 8s 6c 7c 9c 4d Js {lastCard}");
        var state = Round.Start(deal, rules).State.Do(0, Move.Discard(C("10s")));
        foreach (var card in new[] { "As", "3s", "5s", "8s", "6c", "7c", "9c", "4d" })
        {
            var seat = state.TurnSeat!.Value;
            state = state.Do(seat, Move.Draw).Do(seat, Move.Discard(C(card)));
        }

        state = state.Do(0, Move.Draw).Do(0, Move.Discard(C("Ks")))
            .Do(1, Move.Eat).Do(1, Move.Lay(CardSet.Empty)).Do(1, Move.Discard(C("Ac")));
        Assert.True(state.TurnSeat == 2 && state.IsLayingTurn && state.Step == TurnStep.Take);
        Assert.True(state.Eats.Single() is { EaterSeat: 1, VictimSeat: 0, IsFinal: true, PriceInStakes: 4 });
        Assert.Equal(S("Kd Kh Ks"), CardSet.Of([.. state.Table.Single(meld => meld.Seat == 1).Meld.Cards]));
        return state;
    }

    // The rules ended the round: no seat is to act, the machine has no move to make for anybody, and every move is refused.
    private static void NoTurnLeft(RoundState state)
    {
        Assert.True(state.IsFinished);
        Assert.Null(state.TurnSeat);
        Assert.Throws<InvalidOperationException>(() => Round.TimeoutMove(state));
        foreach (var seat in state.Seats)
        {
            state.Refuses(seat.Seat, Move.Draw, MoveRefusal.RoundFinished);
            state.Refuses(seat.Seat, Move.Discard(seat.Hand.Lowest), MoveRefusal.RoundFinished);
        }
    }

    private static long[] Nets(RoundOutcome outcome, long stake) => [.. Settlement.Settle(outcome, stake, 0).Seats.Select(seat => seat.Net)];
}
