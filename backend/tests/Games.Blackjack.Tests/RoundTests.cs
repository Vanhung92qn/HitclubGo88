using static Games.Blackjack.Tests.Cards;

namespace Games.Blackjack.Tests;

/// <summary>Each rule of docs/THIET-KE-BLACKJACK.md §3, on a stacked deal.</summary>
public sealed class RoundTests
{
    private static readonly PairBet[] NoPairs = [];

    private static Round Dealt(Stacked source, long bet = 1_000) => Round.Deal([Bet(0, Alice, bet)], NoPairs, source).Round;

    private static Round Playing(Stacked source, long bet = 1_000) => Dealt(source, bet).EndChecking();

    [Fact]
    public void A_deal_gives_every_seat_and_the_dealer_two_cards_in_turn()
    {
        var source = new Stacked([C(2), C(3), C(4), C(5), C(6), C(7)]);
        var round = Round.Deal([Bet(1, Bob), Bet(0, Alice)], NoPairs, source).Round;

        Assert.Equal(RoundPhase.Checking, round.Phase);
        Assert.Equal([C(2), C(5)], round.Seats[0].Hands[0].Cards);
        Assert.Equal([C(3), C(6)], round.Seats[1].Hands[0].Cards);
        Assert.Equal([C(4), C(7)], round.Dealer);
        Assert.Equal(C(4), round.DealerUp);
        Assert.Equal(Alice, round.Seats[0].PlayerId);
    }

    [Fact]
    public void Only_seats_with_a_bet_are_dealt_and_each_once()
    {
        var source = new Stacked([]);
        Assert.Throws<ArgumentException>(() => Round.Deal([], NoPairs, source));
        Assert.Throws<ArgumentException>(() => Round.Deal([Bet(0, Alice), Bet(1, Alice)], NoPairs, source));
        Assert.Throws<ArgumentException>(() => Round.Deal([Bet(0, Alice), Bet(0, Bob)], NoPairs, source));
        Assert.Throws<ArgumentException>(() => Round.Deal([Bet(0, Alice, 0)], NoPairs, source));
    }

    [Fact]
    public void A_dealer_blackjack_under_an_up_ten_ends_the_round_at_the_deal()
    {
        var round = Dealt(Deal(C(9), C(9, 1), C(13), C(1)));

        Assert.Equal(RoundPhase.Finished, round.Phase);
        var settled = Settlement.Of(round);
        Assert.Equal(0, settled.Returned);
        Assert.Equal(1_000, settled.HouseNet);
    }

    [Fact]
    public void A_dealer_blackjack_under_an_up_ace_waits_for_the_insurance()
    {
        var round = Dealt(Deal(C(9), C(9, 1), C(1), C(13)));

        Assert.Equal(RoundPhase.Checking, round.Phase);
        var insured = round.Apply(Alice, MoveKind.Insurance, new Stacked([]));
        Assert.Null(insured.Refusal);
        Assert.Equal(500, insured.Charged);

        var ended = insured.Round.EndChecking();
        Assert.Equal(RoundPhase.Finished, ended.Phase);
        var seat = Assert.Single(Settlement.Of(ended).Seats);
        Assert.Equal(1_500, seat.InsuranceReturned);
        Assert.Equal(0, seat.HandsReturned);
        Assert.Equal(1_500, seat.Returned);
        Assert.Equal(1_500, seat.Staked);
    }

    [Fact]
    public void An_insurance_is_lost_when_the_dealer_has_no_blackjack_and_the_hands_play_on()
    {
        var round = Dealt(Deal(C(10), C(9), C(1), C(8)))
            .Apply(Alice, MoveKind.Insurance, new Stacked([])).Round
            .EndChecking();

        Assert.Equal(RoundPhase.Playing, round.Phase);
        var dealt = round.Apply(Alice, MoveKind.Stand, new Stacked([])).Round;
        Assert.Equal(RoundPhase.DealerTurn, dealt.Phase);
        var seat = Assert.Single(Settlement.Of(dealt.PlayDealer(new Stacked([]))).Seats);
        Assert.Equal(0, seat.InsuranceReturned);
        Assert.Equal(500, seat.Insurance);
        Assert.Equal(HandResult.Pushed, seat.Hands[0].Result); // 19 against a soft 19.
        Assert.Equal(1_000, seat.Returned);
    }

    [Fact]
    public void Insurance_needs_an_up_ace_no_blackjack_and_is_bought_once()
    {
        Assert.Equal(MoveRefusal.NotAllowed, Dealt(Deal(C(9), C(9, 1), C(10), C(8))).Apply(Alice, MoveKind.Insurance, new Stacked([])).Refusal);
        Assert.Equal(MoveRefusal.NotAllowed, Dealt(Deal(C(1), C(13), C(1, 1), C(8))).Apply(Alice, MoveKind.Insurance, new Stacked([])).Refusal);

        var bought = Dealt(Deal(C(9), C(9, 1), C(1), C(8))).Apply(Alice, MoveKind.Insurance, new Stacked([]));
        Assert.Equal(MoveRefusal.NotAllowed, bought.Round.Apply(Alice, MoveKind.Insurance, new Stacked([])).Refusal);
        Assert.Equal(0, bought.Round.Apply(Alice, MoveKind.Insurance, new Stacked([])).Charged);
    }

    [Fact]
    public void Even_money_pays_one_to_one_at_once_and_leaves_the_round()
    {
        var round = Dealt(Deal(C(1), C(13), C(1, 1), C(13, 1)));
        var taken = round.Apply(Alice, MoveKind.EvenMoney, new Stacked([]));

        Assert.Null(taken.Refusal);
        Assert.Equal(1_000, taken.Released);
        Assert.Equal(2_000, taken.Paid);
        Assert.Equal(SeatExit.EvenMoney, taken.Round.Seats[0].Exit);
        Assert.True(taken.Round.CheckingIsOver);
        Assert.Equal(0, taken.Round.OpenStake);
        Assert.Empty(Settlement.Of(taken.Round.EndChecking()).Seats);
    }

    [Fact]
    public void Even_money_needs_a_blackjack_against_an_up_ace()
    {
        Assert.Equal(MoveRefusal.NotAllowed, Dealt(Deal(C(1), C(13), C(10), C(8))).Apply(Alice, MoveKind.EvenMoney, new Stacked([])).Refusal);
        Assert.Equal(MoveRefusal.NotAllowed, Dealt(Deal(C(9), C(9, 1), C(1), C(8))).Apply(Alice, MoveKind.EvenMoney, new Stacked([])).Refusal);
    }

    [Fact]
    public void A_surrender_gives_half_back_and_the_rest_to_the_house()
    {
        var round = Dealt(Deal(C(9), C(7), C(10), C(8)), bet: 1_100);
        var gone = round.Apply(Alice, MoveKind.Surrender, new Stacked([]));

        Assert.Null(gone.Refusal);
        Assert.Equal(1_100, gone.Released);
        Assert.Equal(550, gone.Paid);
        Assert.Equal(SeatExit.Surrendered, gone.Round.Seats[0].Exit);
        Assert.Equal(0, gone.Round.OpenStake);
    }

    [Fact]
    public void An_odd_surrender_rounds_down_and_nothing_is_lost()
    {
        var gone = Dealt(Deal(C(9), C(7), C(10), C(8)), bet: 1_001).Apply(Alice, MoveKind.Surrender, new Stacked([]));
        Assert.Equal(500, gone.Paid);
        Assert.Equal(1_001, gone.Released); // 501 of it is the house's.
    }

    [Fact]
    public void A_surrender_needs_a_dealer_not_on_an_ace_and_a_hand_not_on_21()
    {
        Assert.Equal(MoveRefusal.NotAllowed, Dealt(Deal(C(9), C(7), C(1), C(8))).Apply(Alice, MoveKind.Surrender, new Stacked([])).Refusal);
        Assert.Equal(MoveRefusal.NotAllowed, Dealt(Deal(C(1), C(13), C(10), C(8))).Apply(Alice, MoveKind.Surrender, new Stacked([])).Refusal);
    }

    [Fact]
    public void The_moves_of_checking_are_refused_in_a_turn_and_the_moves_of_a_turn_in_checking()
    {
        var checking = Dealt(Deal(C(9), C(7), C(1), C(8)));
        var playing = Playing(Deal(C(9), C(7), C(1), C(8)));

        Assert.Equal(MoveRefusal.WrongPhase, checking.Apply(Alice, MoveKind.Hit, new Stacked([])).Refusal);
        Assert.Equal(MoveRefusal.WrongPhase, playing.Apply(Alice, MoveKind.Insurance, new Stacked([])).Refusal);
        Assert.Equal(MoveRefusal.NotInRound, playing.Apply(Bob, MoveKind.Hit, new Stacked([])).Refusal);
    }

    [Fact]
    public void A_refused_move_changes_nothing_and_draws_nothing()
    {
        var source = new Stacked([]);
        var checking = Dealt(Deal(C(9), C(7), C(1), C(8)));
        var refused = checking.Apply(Alice, MoveKind.Hit, source);
        Assert.Same(checking, refused.Round);
        Assert.Equal(0, source.Drawn);
        Assert.Equal((0L, 0L, 0L), (refused.Charged, refused.Released, refused.Paid));
    }

    [Fact]
    public void The_turns_go_seat_by_seat_and_only_the_seat_on_its_turn_moves()
    {
        var source = new Stacked([C(9), C(8), C(10), C(9, 1), C(8, 1), C(7)]);
        var round = Round.Deal([Bet(0, Alice), Bet(1, Bob)], NoPairs, source).Round.EndChecking();

        Assert.Equal(Alice, round.TurnPlayer);
        Assert.Equal(MoveRefusal.NotYourTurn, round.Apply(Bob, MoveKind.Stand, source).Refusal);

        round = round.Apply(Alice, MoveKind.Stand, source).Round;
        Assert.Equal(Bob, round.TurnPlayer);
        round = round.Apply(Bob, MoveKind.Stand, source).Round;
        Assert.Equal(RoundPhase.DealerTurn, round.Phase);
        Assert.Null(round.TurnPlayer);
    }

    [Fact]
    public void A_blackjack_gets_no_turn_and_is_paid_three_to_two()
    {
        var source = new Stacked([C(1), C(9), C(10), C(13), C(9, 1), C(8)]);
        var round = Round.Deal([Bet(0, Alice), Bet(1, Bob)], NoPairs, source).Round.EndChecking();

        Assert.Equal(Bob, round.TurnPlayer);
        var ended = round.Apply(Bob, MoveKind.Stand, source).Round.PlayDealer(source);
        var settled = Settlement.Of(ended);
        Assert.Equal(HandResult.Blackjack, settled.Seats[0].Hands[0].Result);
        Assert.Equal(2_500, settled.Seats[0].Returned);
        Assert.Equal(HandResult.Pushed, settled.Seats[1].Hands[0].Result); // 18 against the dealer's 18.
    }

    [Fact]
    public void An_odd_blackjack_rounds_down_and_the_house_keeps_the_remainder()
    {
        var ended = Playing(Deal(C(1), C(13), C(10), C(8)), bet: 1_001).PlayDealer(new Stacked([]));
        Assert.Equal(1_001 + 1_501, Settlement.Of(ended).Seats[0].Returned);
    }

    [Fact]
    public void Blackjack_against_blackjack_is_a_push()
    {
        var ended = Dealt(Deal(C(1), C(13), C(13, 1), C(1, 1)));
        Assert.Equal(RoundPhase.Finished, ended.Phase);
        Assert.Equal(HandResult.Pushed, Settlement.Of(ended).Seats[0].Hands[0].Result);
        Assert.Equal(1_000, Settlement.Of(ended).Returned);
    }

    [Fact]
    public void A_blackjack_beats_a_dealer_21_of_three_cards()
    {
        var source = new Stacked([C(1), C(9), C(13), C(13, 1), C(9, 1), C(5), C(6)]);
        var round = Round.Deal([Bet(0, Alice), Bet(1, Bob)], NoPairs, source).Round.EndChecking();
        var ended = round.Apply(Bob, MoveKind.Stand, source).Round.PlayDealer(source);

        Assert.Equal(21, Hand.Points(ended.Dealer));
        var settled = Settlement.Of(ended);
        Assert.Equal(HandResult.Blackjack, settled.Seats[0].Hands[0].Result);
        Assert.Equal(HandResult.Lost, settled.Seats[1].Hands[0].Result);
    }

    [Fact]
    public void A_hit_to_21_or_past_it_ends_the_hand()
    {
        var to21Source = Deal(C(5), C(6), C(10), C(8), C(10, 1));
        var to21 = Dealt(to21Source).EndChecking().Apply(Alice, MoveKind.Hit, to21Source);
        Assert.Equal(RoundPhase.DealerTurn, to21.Round.Phase);

        var source = Deal(C(10), C(6), C(10, 1), C(8), C(13));
        var bust = Dealt(source).EndChecking().Apply(Alice, MoveKind.Hit, source).Round;
        Assert.True(bust.Seats[0].Hands[0].Done);
        Assert.Equal(RoundPhase.DealerTurn, bust.Phase);
        Assert.Equal(HandResult.Lost, Settlement.Of(bust.PlayDealer(source)).Seats[0].Hands[0].Result);
    }

    [Fact]
    public void A_hit_below_21_keeps_the_turn()
    {
        var source = Deal(C(2), C(3), C(10), C(8), C(4));
        var round = Dealt(source).EndChecking().Apply(Alice, MoveKind.Hit, source).Round;
        Assert.Equal(Alice, round.TurnPlayer);
        Assert.Equal(3, round.Seats[0].Hands[0].Cards.Length);
        Assert.False(round.Seats[0].Hands[0].Done);
    }

    [Fact]
    public void A_double_down_charges_the_bet_draws_one_card_and_ends_the_hand()
    {
        var source = Deal(C(5), C(6), C(10), C(8), C(10, 1));
        var doubled = Dealt(source).EndChecking().Apply(Alice, MoveKind.DoubleDown, source);

        Assert.Equal(1_000, doubled.Charged);
        var hand = doubled.Round.Seats[0].Hands[0];
        Assert.Equal(2_000, hand.Bet);
        Assert.True(hand.Doubled);
        Assert.True(hand.Done);
        Assert.Equal(3, hand.Cards.Length);

        var settled = Settlement.Of(doubled.Round.PlayDealer(source));
        Assert.Equal(4_000, settled.Returned);
        Assert.Equal(2_000, settled.Seats[0].Staked);
    }

    [Fact]
    public void A_double_down_needs_two_cards()
    {
        var source = Deal(C(2), C(3), C(10), C(8), C(4));
        var round = Dealt(source).EndChecking().Apply(Alice, MoveKind.Hit, source).Round;
        Assert.Equal(MoveRefusal.NotAllowed, round.Apply(Alice, MoveKind.DoubleDown, new Stacked([])).Refusal);
    }

    [Fact]
    public void A_split_keeps_the_clients_order_charges_the_bet_and_draws_one_card_each()
    {
        // The first hand on the wire holds the SECOND card of the pair (docs/HOP-DONG-BLACKJACK.md §6).
        var source = Deal(C(10), C(13), C(9), C(8), C(5), C(6));
        var split = Dealt(source).EndChecking().Apply(Alice, MoveKind.Split, source);

        Assert.Equal(1_000, split.Charged);
        var seat = split.Round.Seats[0];
        Assert.True(seat.IsSplit);
        Assert.Equal([C(13), C(6)], seat.Hands[0].Cards);
        Assert.Equal([C(10), C(5)], seat.Hands[1].Cards);
        Assert.Equal(1_000, seat.Hands[0].Bet);
        Assert.Equal(1_000, seat.Hands[1].Bet);
        Assert.Equal(new TurnAt(0, 0), split.Round.Turn);
    }

    [Fact]
    public void A_seat_splits_once_and_only_a_pair()
    {
        var source = Deal(C(8), C(8, 1), C(9), C(8, 2), C(8, 3), C(8));
        var split = Dealt(source).EndChecking().Apply(Alice, MoveKind.Split, source).Round;
        Assert.Equal(MoveRefusal.NotAllowed, split.Apply(Alice, MoveKind.Split, new Stacked([])).Refusal);

        var notPair = Playing(Deal(C(9), C(10), C(9), C(8)));
        Assert.Equal(MoveRefusal.NotAllowed, notPair.Apply(Alice, MoveKind.Split, new Stacked([])).Refusal);
    }

    [Fact]
    public void Split_hands_play_in_turn_and_may_double()
    {
        var source = Deal(C(8), C(8, 1), C(10), C(8, 2), C(3), C(3, 1), C(10, 1), C(2));
        var round = Dealt(source).EndChecking().Apply(Alice, MoveKind.Split, source).Round;
        Assert.Equal(new TurnAt(0, 0), round.Turn);

        var doubled = round.Apply(Alice, MoveKind.DoubleDown, source);
        Assert.Equal(1_000, doubled.Charged);
        Assert.True(doubled.Round.Seats[0].Hands[0].Done);
        Assert.Equal(new TurnAt(0, 1), doubled.Round.Turn);

        var next = doubled.Round.Apply(Alice, MoveKind.Hit, source).Round;
        Assert.Equal(new TurnAt(0, 1), next.Turn);
        Assert.Equal(RoundPhase.DealerTurn, next.Apply(Alice, MoveKind.Stand, source).Round.Phase);
    }

    [Fact]
    public void Two_cards_of_21_after_a_split_are_done_and_paid_as_a_win_not_a_blackjack()
    {
        var source = Deal(C(1), C(1, 1), C(9), C(8), C(13), C(13, 1));
        var round = Dealt(source).EndChecking().Apply(Alice, MoveKind.Split, source).Round;

        Assert.True(round.Seats[0].Hands.All(hand => hand.Done));
        Assert.Equal(RoundPhase.DealerTurn, round.Phase);
        var settled = Settlement.Of(round.PlayDealer(source));
        Assert.All(settled.Seats[0].Hands, hand => Assert.Equal(HandResult.Won, hand.Result));
        Assert.Equal(4_000, settled.Returned);
    }

    [Fact]
    public void A_split_ace_may_draw_on_as_any_pair()
    {
        var source = Deal(C(1), C(1, 1), C(9), C(8), C(2), C(3), C(4));
        var round = Dealt(source).EndChecking().Apply(Alice, MoveKind.Split, source).Round;
        Assert.Equal(new TurnAt(0, 0), round.Turn);
        Assert.Null(round.Apply(Alice, MoveKind.Hit, source).Refusal);
    }

    [Fact]
    public void A_turn_that_runs_out_stands()
    {
        var round = Playing(Deal(C(9), C(7), C(10), C(8)));
        var stood = round.StandForTurn();
        Assert.Null(stood.Refusal);
        Assert.Equal(RoundPhase.DealerTurn, stood.Round.Phase);
        Assert.Equal(2, stood.Round.Seats[0].Hands[0].Cards.Length);
    }

    [Fact]
    public void The_dealer_draws_under_17_and_stands_on_a_soft_17()
    {
        var source = Deal(C(9), C(9, 1), C(2), C(3), C(4), C(5), C(3, 1));
        var drew = Dealt(source).EndChecking().Apply(Alice, MoveKind.Stand, source).Round.PlayDealer(source);
        Assert.Equal(17, Hand.Points(drew.Dealer));
        Assert.Equal(5, drew.Dealer.Length);

        var soft = Dealt(Deal(C(9), C(9, 1), C(1), C(6))).EndChecking();
        var stood = soft.Apply(Alice, MoveKind.Stand, new Stacked([])).Round.PlayDealer(new Stacked([]));
        Assert.Equal(2, stood.Dealer.Length);
    }

    [Fact]
    public void The_dealer_does_not_draw_when_no_hand_can_change()
    {
        var bustSource = Deal(C(10), C(6), C(5), C(6, 1), C(13));
        var bust = Dealt(bustSource).EndChecking().Apply(Alice, MoveKind.Hit, bustSource).Round.PlayDealer(new Stacked([]));
        Assert.Equal(2, bust.Dealer.Length);

        var blackjack = Dealt(Deal(C(1), C(13), C(5), C(6))).EndChecking().PlayDealer(new Stacked([]));
        Assert.Equal(2, blackjack.Dealer.Length);

        var gone = Dealt(Deal(C(9), C(7), C(5), C(6))).Apply(Alice, MoveKind.Surrender, new Stacked([])).Round.EndChecking().PlayDealer(new Stacked([]));
        Assert.Equal(2, gone.Dealer.Length);
    }

    [Fact]
    public void The_dealer_busting_pays_every_hand_left()
    {
        var source = Deal(C(2), C(3), C(10), C(6), C(13));
        var ended = Dealt(source).EndChecking().Apply(Alice, MoveKind.Stand, source).Round.PlayDealer(source);
        Assert.True(Hand.IsBust(ended.Dealer));
        Assert.Equal(HandResult.Won, Settlement.Of(ended).Seats[0].Hands[0].Result);
    }

    [Fact]
    public void A_pair_hits_on_one_rank_only_and_pays_eleven_to_one()
    {
        var source = new Stacked([C(8), C(10), C(9), C(8, 1), C(13), C(8, 2)]);
        var dealt = Round.Deal(
            [Bet(0, Alice), Bet(1, Bob)],
            [new PairBet(Bob, Alice, 100), new PairBet(Alice, Bob, 200)],
            source);

        var hit = dealt.Pairs.Single(pair => pair.TargetId == Alice);
        Assert.True(hit.Won);
        Assert.Equal(1_200, hit.Returned);
        var miss = dealt.Pairs.Single(pair => pair.TargetId == Bob); // A ten and a king.
        Assert.False(miss.Won);
        Assert.Equal(0, miss.Returned);
    }

    [Fact]
    public void A_pair_bet_needs_both_seats_dealt()
    {
        Assert.Throws<ArgumentException>(() => Round.Deal([Bet(0, Alice)], [new PairBet(Alice, Bob, 100)], Deal(C(2), C(3), C(4), C(5))));
        Assert.Throws<ArgumentException>(() => Round.Deal([Bet(0, Alice)], [new PairBet(Bob, Alice, 100)], Deal(C(2), C(3), C(4), C(5))));
    }

    [Fact]
    public void The_wrong_step_of_a_round_throws()
    {
        var checking = Dealt(Deal(C(9), C(7), C(10), C(8)));
        Assert.Throws<InvalidOperationException>(() => Settlement.Of(checking));
        Assert.Throws<InvalidOperationException>(() => checking.PlayDealer(new Stacked([])));
        Assert.Throws<InvalidOperationException>(() => checking.EndChecking().EndChecking());
    }
}
