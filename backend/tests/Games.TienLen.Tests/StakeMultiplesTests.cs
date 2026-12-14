using System.Collections.Immutable;
using Games.TienLen.HeavyBombs;
using Games.TienLen.LightBombs;
using Games.TienLen.StakeMultiples;
using static Games.TienLen.Tests.TestCards;
using static Games.TienLen.Tests.TestRounds;

namespace Games.TienLen.Tests;

/// <summary>
/// StakeMultiples (Hitclub/Go88 Tiến Lên Miền Nam, gid 11): the sheet's numbers and rules, a round played until every place
/// is taken — seats going out, seats knocked out for never playing ("cóng"), who leads after a seat went out — and the
/// places paid by the owner's table (docs/cong/SO-LUAT-NHOM-A.md §11), at two, three and four players.
/// <para>
/// Most rounds here are dealt one suit a seat — 3 to A and the two of that suit — so that every trick is easy to follow:
/// a straight of four to ace beats another by its ace's suit, hearts highest. Such hands are all instant wins, so these
/// rounds are played with no instant win in force (<see cref="PlacesAlone"/>); the instant wins have their own deal.
/// </para>
/// </summary>
public sealed class StakeMultiplesTests
{
    private const long Stake = 1_000;

    private static readonly string[] FourToAce = ["4", "5", "6", "7", "8", "9", "10", "J", "Q", "K", "A"];

    /// <summary>StakeMultiples with no instant win in force: for rounds that are about play and places.</summary>
    internal static readonly TienLenRules PlacesAlone =
        new([], StakeMultiplesRules.Prices, ChainedChopPayee.LastChopper) { FourPairStraightMayLead = false };

    [Fact]
    public void The_rules_are_the_sheets_with_the_owners_table()
    {
        var prices = StakeMultiplesRules.Prices;
        Assert.Equal((2, 1, 3, 6, 6), (prices.RedTwo, prices.BlackTwo, prices.ThreePairStraight, prices.FourOfAKind, prices.FourPairStraight));
        Assert.Equal((2, 2, 4, 4), (prices.LastPlace, prices.ThirdPlace, prices.NeverPlayed, prices.InstantWin));
        Assert.Equal(2, prices.UnitsPerStake);
        Assert.Equal(200, StakeMultiplesRules.DefaultRakeBasisPoints);

        var rules = StakeMultiplesRules.Rules;
        Assert.Same(prices, rules.Prices);
        Assert.Equal(RoundEnding.AllPlaced, rules.RoundEnding);
        Assert.False(rules.FourPairStraightMayLead);
        Assert.Equal(ChainedChopPayee.LastChopper, rules.ChainedChops);
        Assert.Equal(HeavyBombsRules.Rules.InstantWins, rules.InstantWins);
        Assert.Equal(11, rules.InstantWins.Length);
    }

    [Fact]
    public void The_card_count_variants_end_at_the_first_seat_out_and_may_lead_four_pair_straights()
    {
        foreach (var rules in new[] { LightBombsRules.OpeningRound, LightBombsRules.OtherRounds, HeavyBombsRules.Rules })
        {
            Assert.Equal(RoundEnding.FirstOut, rules.RoundEnding);
            Assert.True(rules.FourPairStraightMayLead);
        }

        // The ending comes with the prices: a table of places is played until every place is taken, whatever else is set.
        Assert.Equal(RoundEnding.AllPlaced, new TienLenRules([], StakeMultiplesRules.Prices, ChainedChopPayee.EachChopper).RoundEnding);
        Assert.Equal(RoundEnding.FirstOut, new TienLenRules([], HeavyBombsRules.Prices, ChainedChopPayee.LastChopper).RoundEnding);
    }

    /// <summary>"Lưu ý: 4 Đôi Thông không vô vòng tự do": never led; and they still chop.</summary>
    [Fact]
    public void Four_pair_straights_may_not_lead_a_free_trick_and_still_chop()
    {
        const string FourPairStraight = "5s 5c 6s 6c 7s 7c 8s 8c";
        var deal = DealWith(firstSeat: 0, FourPairStraight + " 4s", "2h", string.Empty, string.Empty);
        var state = Round.Start(deal, PlacesAlone).State;

        Assert.Equal(MoveRefusal.FourPairStraightLead, Round.Check(state, 0, Play(FourPairStraight)));
        var refused = state.Move(0, FourPairStraight);
        Assert.Equal(MoveRefusal.FourPairStraightLead, refused.Refusal);
        Assert.Same(state, refused.State);
        Assert.Empty(refused.Events);

        // On a two it is a chop like any other: the two's seat owes a red two.
        state = state.After((0, "4s"), (1, "2h"), (2, Pass), (3, Pass));
        var chop = state.Move(0, FourPairStraight);
        Assert.True(chop.Accepted);
        Assert.Equal(new Chop(ChopperSeat: 0, ChoppedSeat: 1, Combo("2h"), PriceInUnits: 2), chop.Chop);

        // The card-count variants lead them.
        foreach (var rules in new[] { NoInstantWins, new TienLenRules([], HeavyBombsRules.Prices, ChainedChopPayee.LastChopper) })
        {
            var led = Round.Apply(Round.Start(deal, rules).State, 0, Play(FourPairStraight));
            Assert.True(led.Accepted, $"{led.Refusal}");
            Assert.Null(led.Chop);
        }
    }

    /// <summary>
    /// Four seats, every one plays: seat 0 goes out first and the round goes on — its last play can be beaten — seat 3
    /// second; seat 0 is out when the trick is won by seat 3, so the next seat still PLAYING after seat 3 leads: seat 1.
    /// Seat 1 third, seat 2 last. Last place pays first place one stake and its thối (a red two, one stake) to third place;
    /// third place pays second place one stake. The rake is 2% of what each seat is paid.
    /// </summary>
    [Fact]
    public void A_round_of_four_is_played_until_every_place_is_taken()
    {
        var state = Round.Start(DealOf(firstSeat: 0, Suit('s'), Suit('c'), Suit('d'), Suit('h')), PlacesAlone).State
            .After((0, "3s"), (1, "3c"), (2, "3d"), (3, "3h"), (0, "2s"), (1, Pass), (2, Pass), (3, Pass));

        var first = state.Move(0, Straight('s'));
        Assert.Equal(["CardsPlayed 0 0 >1", "PlaceTaken 0 1"], Told(first.Events));
        Assert.Equal([0], first.State.Placed);
        Assert.Empty(first.State.KnockedOut);
        Assert.False(first.State.IsPlaying(0));
        Assert.Equal(Combo(Straight('s')), first.State.OnTable);

        state = first.State.After((1, Straight('c')), (2, Straight('d')), (3, Straight('h')), (1, Pass), (2, Pass));
        Assert.Equal(3, state.TurnSeat);
        Assert.Null(state.OnTable);

        var second = state.Move(3, "2h");
        Assert.Equal(["CardsPlayed 3 0 >1", "PlaceTaken 3 2"], Told(second.Events));
        var reset = second.State.After((1, Pass)).Move(2, Pass);
        Assert.Equal(["TurnPassed 2 >1", "TrickReset 1"], Told(reset.Events));

        var last = reset.State.Move(1, "2c");
        var outcome = Assert.IsType<RoundFinished>(Assert.Single(last.Events)).Outcome;
        Assert.Equal([0, 3, 1, 2], outcome.Places);
        Assert.Empty(outcome.NeverPlayed);
        Assert.Equal(0, outcome.WinnerSeat);
        Assert.Equal(Combo(Straight('s')), outcome.FinishingPlay);
        Assert.False(outcome.ThreeOfSpadesFinish);
        Assert.Equal(Cards("2d"), outcome.Hands.Single(h => h.Seat == 2).Hand);

        var settlement = Settle(outcome, Stake);
        Assert.Equal([Line(SettlementReason.LastPlace, 1, 2), Line(SettlementReason.HeldRedTwo, 1, 2)], SeatOf(settlement, 2).Owes);
        Assert.Equal([Line(SettlementReason.ThirdPlace, 1, 2)], SeatOf(settlement, 1).Owes);
        Assert.Equal([Line(SettlementReason.Collected, 1, 2)], SeatOf(settlement, 0).Receives);
        Assert.Equal([Line(SettlementReason.Collected, 1, 2)], SeatOf(settlement, 3).Receives);
        Assert.Equal([Line(SettlementReason.Collected, 1, 2)], SeatOf(settlement, 1).Receives);
        Assert.Equal([980, -20, -2_000, 980], settlement.Seats.Select(seat => seat.Net));
        Assert.Equal(60, settlement.Rake);
        Assert.Equal(3_000, settlement.Collected);

        // Rounded down seat by seat: 2% of 74 is 1 for each of the three seats paid - 3, where 2% of their 222 would be 4.
        var small = Settle(outcome, 74);
        Assert.Equal(3, small.Rake);
        Assert.Equal([73, -1, -148, 73], small.Seats.Select(seat => seat.Net));
    }

    /// <summary>
    /// "Đút 3♠": seat 0 goes out on the 3♠ alone. Last place pays first place twice its stake; its thối (a black two) is not
    /// doubled, and is paid to third place; third place pays second place one stake, not doubled.
    /// </summary>
    [Fact]
    public void Going_out_on_the_three_of_spades_doubles_what_first_place_is_paid_for_a_place()
    {
        var state = Round.Start(DealOf(firstSeat: 0, Suit('s'), Suit('c'), Suit('d'), Suit('h')), PlacesAlone).State
            .After((0, Straight('s')), (1, Straight('c')), (2, Straight('d')), (3, Pass), (0, Pass), (1, Pass))
            .After((2, "3d"), (3, "3h"), (0, "2s"), (1, Pass), (2, Pass), (3, Pass))
            .After((0, "3s"), (1, "3c"), (2, "2d"), (3, "2h"), (1, Pass), (3, Straight('h')));

        var outcome = state.Outcome ?? throw new Xunit.Sdk.XunitException("Seat 3 went out third: the round is over.");
        Assert.True(outcome.ThreeOfSpadesFinish);
        Assert.Equal([0, 2, 3, 1], outcome.Places);

        var settlement = Settle(outcome, Stake);
        Assert.Equal(
            [Line(SettlementReason.LastPlace, 1, 2), Line(SettlementReason.ThreeOfSpadesFinish, 1, 2), Line(SettlementReason.HeldBlackTwo, 1, 1)],
            SeatOf(settlement, 1).Owes);
        Assert.Equal([Line(SettlementReason.ThirdPlace, 1, 2)], SeatOf(settlement, 3).Owes);
        Assert.Equal([1_960, -2_500, 980, -510], settlement.Seats.Select(seat => seat.Net));
        Assert.Equal(70, settlement.Rake);
    }

    /// <summary>
    /// Seat 1 never plays: when seat 0 goes out it is knocked out ("cóng"), below every place. It pays first place two
    /// stakes and the thối of its thirteen cards (a black two), instead of a place's payment; seat 2 is third ("D bét, C
    /// ba", owner decision 2026-12-13) and pays second place one stake, and no thối. The seat knocked out is skipped: seat 2
    /// answers seat 0's last play, and leads when nobody beats it.
    /// </summary>
    [Fact]
    public void A_seat_that_never_played_is_knocked_out_when_the_first_seat_goes_out()
    {
        var state = Round.Start(DealOf(firstSeat: 0, Suit('s'), Suit('c'), Suit('d'), Suit('h')), PlacesAlone).State
            .After((0, "3s"), (1, Pass), (2, "3d"), (3, "3h"), (0, "2s"), (2, Pass), (3, Pass));

        var first = state.Move(0, Straight('s'));
        Assert.Equal(["CardsPlayed 0 0 >2", "PlaceTaken 0 1", "NeverPlayedOut 1"], Told(first.Events));
        Assert.Equal([1], first.State.KnockedOut);
        Assert.False(first.State.IsPlaying(1));
        Assert.Equal(13, first.State.HandOf(1).Count);

        var reset = first.State.After((2, Pass)).Move(3, Pass);
        Assert.Equal(["TurnPassed 3 >2", "TrickReset 2"], Told(reset.Events));
        Assert.Equal(MoveRefusal.NotYourTurn, Round.Check(reset.State, 1, Play("3c")));

        var end = reset.State.After((2, Straight('d')), (3, Straight('h')), (2, Pass), (3, "2h"));
        var outcome = end.Outcome ?? throw new Xunit.Sdk.XunitException("Seat 3 went out second: the round is over.");
        Assert.Equal([0, 3, 2], outcome.Places);
        Assert.Equal([1], outcome.NeverPlayed);

        var settlement = Settle(outcome, Stake);
        Assert.Equal([Line(SettlementReason.NeverPlayed, 1, 4), Line(SettlementReason.HeldBlackTwo, 1, 1)], SeatOf(settlement, 1).Owes);
        Assert.Equal([Line(SettlementReason.ThirdPlace, 1, 2)], SeatOf(settlement, 2).Owes);
        Assert.Equal([2_450, -2_500, -1_000, 980], settlement.Seats.Select(seat => seat.Net));
    }

    /// <summary>Two seats of four knocked out: one seat still plays, so the round ends at the first seat out; second place pays nobody.</summary>
    [Fact]
    public void Two_seats_of_four_knocked_out_end_the_round_and_second_place_pays_nobody()
    {
        var state = Round.Start(DealOf(firstSeat: 0, Suit('s'), Suit('c'), Suit('d'), Suit('h')), PlacesAlone).State
            .After((0, "3s"), (1, "3c"), (2, Pass), (3, Pass), (0, "2s"), (1, Pass));

        var outcome = Assert.IsType<RoundFinished>(Assert.Single(state.Move(0, Straight('s')).Events)).Outcome;
        Assert.Equal([0, 1], outcome.Places);
        Assert.Equal([2, 3], outcome.NeverPlayed);

        var settlement = Settle(outcome, Stake);
        Assert.Equal([Line(SettlementReason.NeverPlayed, 1, 4), Line(SettlementReason.HeldRedTwo, 1, 2)], SeatOf(settlement, 2).Owes);
        Assert.Equal([Line(SettlementReason.Collected, 2, 12)], SeatOf(settlement, 0).Receives);
        Assert.True(SeatOf(settlement, 1).Owes.IsEmpty && SeatOf(settlement, 1).Receives.IsEmpty);
        Assert.Equal([5_880, 0, -3_000, -3_000], settlement.Seats.Select(seat => seat.Net));
    }

    [Fact]
    public void At_three_players_second_place_neither_pays_nor_is_paid_and_knocked_out_seats_pay_first_place()
    {
        string[] hands = [Suit('s'), Suit('c'), Suit('d')];

        // One seat knocked out: the round ends at the first seat out.
        var one = Round.Start(DealOf(firstSeat: 0, hands), PlacesAlone).State
            .After((0, "3s"), (1, "3c"), (2, Pass), (0, "2s"), (1, Pass), (0, Straight('s')));
        Assert.Equal([0, 1], one.Outcome!.Places);
        Assert.Equal([2], one.Outcome.NeverPlayed);
        Assert.Equal([2_940, 0, -3_000], Settle(one.Outcome, Stake).Seats.Select(seat => seat.Net));

        // Two: first place alone.
        var two = Round.Start(DealOf(firstSeat: 0, hands), PlacesAlone).State
            .After((0, "3s"), (1, Pass), (2, Pass), (0, "2s"), (1, Pass), (2, Pass), (0, Straight('s')));
        Assert.Equal([0], two.Outcome!.Places);
        Assert.Equal([1, 2], two.Outcome.NeverPlayed);
        Assert.Equal([5_390, -2_500, -3_000], Settle(two.Outcome, Stake).Seats.Select(seat => seat.Net));

        // Nobody knocked out: last place pays first place and its thối to second place.
        var played = Round.Start(DealOf(firstSeat: 0, hands), PlacesAlone).State
            .After((0, "3s"), (1, "3c"), (2, "3d"), (0, "2s"), (1, Pass), (2, Pass), (0, Straight('s')))
            .After((1, Straight('c')), (2, Straight('d')), (1, Pass), (2, "2d"));
        Assert.Equal([0, 2, 1], played.Outcome!.Places);
        var settlement = Settle(played.Outcome, Stake);
        Assert.Equal([Line(SettlementReason.LastPlace, 1, 2), Line(SettlementReason.HeldBlackTwo, 1, 1)], SeatOf(settlement, 1).Owes);
        Assert.Equal([980, -1_500, 490], settlement.Seats.Select(seat => seat.Net));
    }

    [Fact]
    public void At_two_players_last_place_pays_first_place_and_a_seat_that_never_played_pays_twice_on_the_three_of_spades()
    {
        string[] hands = [Suit('s'), Suit('c')];

        var played = Round.Start(DealOf(firstSeat: 0, hands), PlacesAlone).State
            .After((0, "3s"), (1, "3c"), (0, "2s"), (1, Pass), (0, Straight('s')));
        Assert.Equal([0, 1], played.Outcome!.Places);
        var settlement = Settle(played.Outcome, Stake);
        Assert.Equal([Line(SettlementReason.LastPlace, 1, 2), Line(SettlementReason.HeldBlackTwo, 1, 1)], SeatOf(settlement, 1).Owes);
        Assert.Equal([Line(SettlementReason.Collected, 1, 3)], SeatOf(settlement, 0).Receives);
        Assert.Equal([1_470, -1_500], settlement.Seats.Select(seat => seat.Net));

        var neverPlayed = Round.Start(DealOf(firstSeat: 0, hands), PlacesAlone).State
            .After((0, Straight('s')), (1, Pass), (0, "2s"), (1, Pass), (0, "3s"));
        Assert.True(neverPlayed.Outcome!.ThreeOfSpadesFinish);
        Assert.Equal([0], neverPlayed.Outcome.Places);
        Assert.Equal([1], neverPlayed.Outcome.NeverPlayed);
        var doubled = Settle(neverPlayed.Outcome, Stake);
        Assert.Equal(
            [Line(SettlementReason.NeverPlayed, 1, 4), Line(SettlementReason.ThreeOfSpadesFinish, 1, 4), Line(SettlementReason.HeldBlackTwo, 1, 1)],
            SeatOf(doubled, 1).Owes);
        Assert.Equal([4_410, -4_500], doubled.Seats.Select(seat => seat.Net));
    }

    /// <summary>
    /// "Tới trắng": seat 1 holds the four threes, an instant win of the list (the lowest), and no other seat holds one.
    /// Every other seat pays two stakes and the thối of its thirteen cards: seat 0 a red two and three pair-straights,
    /// seat 2 two black twos, seat 3 a red two.
    /// </summary>
    [Theory]
    [InlineData(2, new long[] { -4_500, 4_410 })]
    [InlineData(3, new long[] { -4_500, 7_350, -3_000 })]
    [InlineData(4, new long[] { -4_500, 10_290, -3_000, -3_000 })]
    public void An_instant_win_is_paid_two_stakes_and_thoi_by_every_other_seat(int players, long[] nets)
    {
        string[] hands =
        [
            "4s 4c 5s 5c 6s 6d 2h 7s 8d 9s 10d Js Qd",
            "3s 3c 3d 3h 6h 7h 8h 9h 10h Jh Qh Kh Ad",
            "2s 2c 7c 8s 9c 10s Jc Qs Kc Kd Ah 4d 5d",
            "2d 4h 5h 6c 7d 8c 9d 10c Jd Qc Ks As Ac",
        ];
        var start = Round.Start(DealOf(firstSeat: 0, hands[..players]), StakeMultiplesRules.Rules);
        var outcome = Assert.IsType<RoundFinished>(Assert.Single(start.Events)).Outcome;
        Assert.Equal(1, outcome.WinnerSeat);
        Assert.Equal(InstantWinKind.FourThrees, outcome.InstantWin);
        Assert.True(outcome.Places.IsEmpty && outcome.NeverPlayed.IsEmpty);

        var settlement = TienLenSettlement.Settle(outcome, Stake, StakeMultiplesRules.DefaultRakeBasisPoints, StakeMultiplesRules.Rules.MaximumLoss(Stake, players));
        Assert.Equal(
            [Line(SettlementReason.InstantWin, 1, 4), Line(SettlementReason.HeldRedTwo, 1, 2), Line(SettlementReason.HeldThreePairStraight, 1, 3)],
            SeatOf(settlement, 0).Owes);
        Assert.Equal(nets, settlement.Seats.Select(seat => seat.Net));
    }

    /// <summary>
    /// The last play of a seat that goes out can be chopped, and that seat pays (owner decision 2026-12-13): seat 0 goes out
    /// on the 2♥, seat 1 chops it with four queens and seat 2 chops those with four kings. The chain is paid to its last
    /// chopper ("A không hoàn"): seat 0 pays its red two to seat 2, seat 1 its four queens.
    /// </summary>
    [Fact]
    public void The_last_play_of_a_seat_that_goes_out_can_be_chopped_and_that_seat_pays_the_chains_last_chopper()
    {
        var deal = DealOf(
            firstSeat: 0,
            "3s 2s 2h 4s 5s 6s 7s 8s 9s 10s Js 4c 5c",
            "3c Qc Qd Qh Qs 6c 7c 8c 9c 10c Jc Ac 2c",
            "3d Kc Kd Kh Ks 4d 5d 6d 7d 8d 9d 10d Jd");
        var state = Round.Start(deal, PlacesAlone).State
            .After((0, "3s"), (1, "3c"), (2, "3d"), (0, "2s"), (1, Pass), (2, Pass))
            .After((0, "4s 5s 6s 7s 8s 9s 10s Js"), (1, Pass), (2, Pass), (0, "4c"), (1, Pass), (2, Pass), (0, "5c"), (1, Pass), (2, Pass));

        var wentOut = state.Move(0, "2h");
        Assert.Equal(["CardsPlayed 0 0 >1", "PlaceTaken 0 1"], Told(wentOut.Events));
        var chopped = wentOut.State.Move(1, "Qc Qd Qh Qs");
        Assert.Equal(new Chop(ChopperSeat: 1, ChoppedSeat: 0, Combo("2h"), PriceInUnits: 2), chopped.Chop);
        var chain = chopped.State.Move(2, "Kc Kd Kh Ks");
        Assert.Equal(new Chop(ChopperSeat: 2, ChoppedSeat: 1, Combo("Qc Qd Qh Qs"), PriceInUnits: 6) { ChopsAChop = true }, chain.Chop);
        Assert.Equal(8, TienLenSettlement.TransferInUnits(PlacesAlone, chain.State.Chops, 1));

        var outcome = chain.State.After((1, Pass), (2, "4d 5d 6d 7d 8d 9d 10d Jd")).Outcome
            ?? throw new Xunit.Sdk.XunitException("Seat 2 went out second: the round is over.");
        Assert.Equal([0, 2, 1], outcome.Places);
        Assert.Equal(Combo("2h"), outcome.FinishingPlay);

        var settlement = Settle(outcome, Stake);
        Assert.Equal([Line(SettlementReason.ChopPaid, 1, 2)], SeatOf(settlement, 0).Owes);
        Assert.Equal(
            [Line(SettlementReason.LastPlace, 1, 2), Line(SettlementReason.HeldBlackTwo, 1, 1), Line(SettlementReason.ChopPaid, 1, 6)],
            SeatOf(settlement, 1).Owes);
        Assert.Equal([Line(SettlementReason.Collected, 1, 1), Line(SettlementReason.ChopReceived, 2, 8)], SeatOf(settlement, 2).Receives);
        Assert.Equal([-20, -4_500, 4_490], settlement.Seats.Select(seat => seat.Net));
    }

    /// <summary>
    /// The play that ended a round, and its seat (<see cref="RoundOutcome.LastPlay"/>): what the Miền Nam client's result shows as the
    /// last play. Played until every place is taken, it is the last seat out's — not first place's, which <see cref="RoundOutcome.
    /// FinishingPlay"/> keeps; a round that ends at the first seat out names one play twice; an instant win names none.
    /// </summary>
    [Fact]
    public void The_outcome_names_the_play_that_ended_the_round()
    {
        // Every place taken: seat 0 went out first on its straight, seat 1 ended the round third on its 2♣.
        var placed = Round.Start(DealOf(firstSeat: 0, Suit('s'), Suit('c'), Suit('d'), Suit('h')), PlacesAlone).State
            .After((0, "3s"), (1, "3c"), (2, "3d"), (3, "3h"), (0, "2s"), (1, Pass), (2, Pass), (3, Pass))
            .After((0, Straight('s')), (1, Straight('c')), (2, Straight('d')), (3, Straight('h')), (1, Pass), (2, Pass))
            .After((3, "2h"), (1, Pass), (2, Pass), (1, "2c")).Outcome!;
        Assert.Equal([0, 3, 1, 2], placed.Places);
        Assert.Equal((Combo(Straight('s')), 0), (placed.FinishingPlay, placed.WinnerSeat));
        Assert.Equal((Combo("2c"), 1), (placed.LastPlay, placed.LastPlaySeat));

        // Every place taken, and the first seat out ends it: the others never played. One play, named twice.
        var knockedOut = Round.Start(DealOf(firstSeat: 0, Suit('s'), Suit('c'), Suit('d')), PlacesAlone).State
            .After((0, Straight('s')), (1, Pass), (2, Pass), (0, "2s"), (1, Pass), (2, Pass), (0, "3s")).Outcome!;
        Assert.Equal([1, 2], knockedOut.NeverPlayed);
        Assert.Equal((Combo("3s"), 0), (knockedOut.FinishingPlay, knockedOut.WinnerSeat));
        Assert.Equal((Combo("3s"), 0), (knockedOut.LastPlay, knockedOut.LastPlaySeat));

        // Ended at the first seat out (card counting): the same.
        foreach (var rules in new[] { NoInstantWins, new TienLenRules([], HeavyBombsRules.Prices, ChainedChopPayee.LastChopper) })
        {
            var counted = Round.Start(DealOf(firstSeat: 0, Suit('s'), Suit('c')), rules).State
                .After((0, "3s"), (1, "3c"), (0, "2s"), (1, Pass), (0, Straight('s'))).Outcome!;
            Assert.Equal((Combo(Straight('s')), 0), (counted.FinishingPlay, counted.WinnerSeat));
            Assert.Equal((Combo(Straight('s')), 0), (counted.LastPlay, counted.LastPlaySeat));
        }

        // Won at the deal: nothing was played.
        var instant = Assert.IsType<RoundFinished>(Assert.Single(Round.Start(
            DealOf(firstSeat: 0, "4s 4c 5s 5c 6s 6d 2h 7s 8d 9s 10d Js Qd", "3s 3c 3d 3h 6h 7h 8h 9h 10h Jh Qh Kh Ad"),
            StakeMultiplesRules.Rules).Events)).Outcome;
        Assert.Equal(InstantWinKind.FourThrees, instant.InstantWin);
        Assert.Null(instant.LastPlay);
        Assert.Null(instant.LastPlaySeat);
    }

    [Fact]
    public void The_stake_is_even_and_the_hold_is_the_rounds_own()
    {
        var outcome = Round.Start(DealOf(firstSeat: 0, Suit('s'), Suit('c')), PlacesAlone).State
            .After((0, "3s"), (1, "3c"), (0, "2s"), (1, Pass), (0, Straight('s'))).Outcome!;

        Assert.Throws<ArgumentOutOfRangeException>(() => StakeMultiplesRules.Rules.MaximumLoss(1_001, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlaceSettlement.Settle(outcome, 1_001, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => StakeMultiplesRules.Prices.AmountOf(1, 1_001));
        Assert.Equal(500, StakeMultiplesRules.Prices.AmountOf(1, 1_000));

        Assert.Throws<ArgumentException>(() => TienLenSettlement.Settle(outcome, Stake, 200, HeavyBombsRules.Prices.MaximumLoss(Stake, 2)));
        Assert.Throws<ArgumentException>(() => TienLenSettlement.Settle(outcome, Stake, 200, StakeMultiplesRules.Rules.MaximumLoss(Stake, 2) - 500));
        Assert.Equal(-1_500, TienLenSettlement.Settle(outcome, Stake, 200, StakeMultiplesRules.Rules.MaximumLoss(Stake, 2)).Seats[1].Net);

        // Each algorithm settles its own kind of round only.
        Assert.Throws<ArgumentException>(() => CardCountSettlement.Settle(outcome, Stake, 200));
        var counted = Round.Start(DealOf(firstSeat: 0, Suit('s'), Suit('c')), NoInstantWins).State
            .After((0, "3s"), (1, "3c"), (0, "2s"), (1, Pass), (0, Straight('s'))).Outcome!;
        Assert.Throws<ArgumentException>(() => PlaceSettlement.Settle(counted, Stake, 200));
    }

    /// <summary>
    /// The hold is guarded where a seat's result is built, for places as for card counting: under prices whose stated
    /// maximum is one short, the seat that owes it cannot be settled, and no money moves.
    /// </summary>
    [Fact]
    public void A_seat_that_would_owe_more_than_the_stated_maximum_cannot_be_settled()
    {
        RoundOutcome NeverPlayedOnTheThreeOfSpades(int maximumBillInUnits)
        {
            var prices = new PlacePrices(2, 1, 3, 6, 6, lastPlace: 2, thirdPlace: 2, neverPlayed: 4, instantWin: 4, maximumBillInUnits);
            return Round.Start(DealOf(firstSeat: 0, Suit('s'), Suit('c')), new TienLenRules([], prices, ChainedChopPayee.LastChopper)).State
                .After((0, Straight('s')), (1, Pass), (0, "2s"), (1, Pass), (0, "3s")).Outcome!;
        }

        Assert.Equal(-4_500, PlaceSettlement.Settle(NeverPlayedOnTheThreeOfSpades(9), Stake, 200).Seats[1].Net);
        var error = Assert.Throws<InvalidOperationException>(() => PlaceSettlement.Settle(NeverPlayedOnTheThreeOfSpades(8), Stake, 200));
        Assert.Contains("Seat 1 owes 9 units", error.Message, StringComparison.Ordinal);
    }

    /// <summary>The thirteen cards of a suit: 3 to A and the two.</summary>
    internal static string Suit(char suit) => $"3{suit} {Straight(suit)} 2{suit}";

    /// <summary>The straight of a suit from 4 to A: eleven cards.</summary>
    internal static string Straight(char suit) => string.Join(' ', FourToAce.Select(rank => rank + suit));

    private static RoundSettlement Settle(RoundOutcome outcome, long stake) =>
        TienLenSettlement.Settle(outcome, stake, StakeMultiplesRules.DefaultRakeBasisPoints, outcome.Rules.MaximumLoss(stake, outcome.Hands.Length));

    private static SeatSettlement SeatOf(RoundSettlement settlement, int seat) => settlement.Seats.Single(s => s.Seat == seat);

    private static SettlementLine Line(SettlementReason reason, int count, int units) => new(reason, count, units, units * (Stake / 2));

    /// <summary>The events as text, the cards left out: who, how many cards left, whose turn.</summary>
    private static string[] Told(ImmutableArray<RoundEvent> events) =>
    [
        .. events.Select(told => told switch
        {
            CardsPlayed played => $"CardsPlayed {played.Seat} {played.CardsLeft} >{played.NextSeat}",
            PlaceTaken place => $"PlaceTaken {place.Seat} {place.Place}",
            NeverPlayedOut knocked => $"NeverPlayedOut {string.Join(',', knocked.Seats)}",
            TurnPassed passed => $"TurnPassed {passed.Seat} >{passed.NextSeat}",
            TrickReset reset => $"TrickReset {reset.LeaderSeat}",
            _ => told.GetType().Name,
        }),
    ];
}
