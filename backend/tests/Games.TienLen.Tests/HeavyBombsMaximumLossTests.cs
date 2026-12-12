using Games.TienLen.HeavyBombs;
using Platform.Core.Ledger;
using static Games.TienLen.Tests.CardCountWalk;
using static Games.TienLen.Tests.TestCards;
using static Games.TienLen.Tests.TestRounds;

namespace Games.TienLen.Tests;

/// <summary>
/// The most a player can lose in one round of HeavyBombs (Hitclub/Go88 "Đếm Lá") — what the server holds at the deal —
/// proved as LightBombs' is (<see cref="MaximumLossTests"/>), on the same exhaustive walk run on the heavy numbers: no
/// hand of the 12.7 million shapes is billed more than <see cref="HeavyBombsRules.MaximumBillInCards"/> however the round
/// ends, and a round played from a deal bills a loser exactly that.
/// <para>
/// Chop money: a seat pays for its OWN cards that were chopped and for nothing else — a chain of chops too, which is paid
/// to its last chopper ("A không hoàn", owner decision 2026-12-12) without anybody paying for another seat's cards. So
/// the argument of LightBombs carries over word for word: what is left of a hand and what was chopped out of it never
/// cost more than the hand (exhaustive, at the heavy prices), and the seat that owes the maximum never played.
/// </para>
/// <para>
/// The maxima are reached by rounds played with the prices alone and no instant win in force: under the eleven instant
/// wins of <see cref="HeavyBombsRules.Rules"/> the costliest hands win at the deal, and the costliest hand left costs 86
/// cards (<see cref="With_the_eleven_instant_wins_in_force_the_costliest_hand_costs_86_cards"/>). The hold stays 112: it
/// does not rest on the list.
/// </para>
/// </summary>
public sealed class HeavyBombsMaximumLossTests
{
    /// <summary>The most a seat that was chopped can owe, in cards: found by the exhaustive search below, reached by a round.</summary>
    internal const int MostAChoppedSeatCanOwe = 78;

    /// <summary>The most the WINNER can owe, in cards — its chops alone: found by the search, reached by a round.</summary>
    internal const int MostAWinnerCanOwe = 60;

    /// <summary>No hand's twos and bombs cost more: the four twos (18, and 14 as a four of a kind) and two more fours of a kind.</summary>
    private const int MostPenaltiesOfAHand = 60;

    private const long Stake = 1_000;

    /// <summary>The heavy prices and chain rule with no instant win in force: for the rounds that reach a bound.</summary>
    internal static readonly TienLenRules PricesAlone = new([], HeavyBombsRules.Prices, ChainedChopPayee.LastChopper);

    private static readonly CardSet FourFours = Cards("4s 4c 4d 4h");
    private static readonly CardSet FourFives = Cards("5s 5c 5d 5h");

    private static readonly CardCountWalk Walk = new(HeavyBombsRules.Rules, IsAnInstantWinByItsRanks);

    /// <summary>
    /// A loser that never played (26), against a winner out on the 3♠ alone (26 more), holding the four twos (6 + 6 + 3 + 3,
    /// and 14 as a four of a kind) and two more fours of a kind (14 + 14): 112 cards.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void The_most_a_player_can_lose_is_112_cards_at_the_stake_whatever_the_number_of_players(int players)
    {
        Assert.Equal(112, HeavyBombsRules.MaximumBillInCards);
        Assert.Same(HeavyBombsRules.Prices, HeavyBombsRules.Rules.Prices);
        Assert.Equal(112, HeavyBombsRules.Prices.MaximumLoss(1, players));
        Assert.Equal(112_000, HeavyBombsRules.Prices.MaximumLoss(1_000, players));
    }

    /// <summary>
    /// Exhaustive, at the heavy prices: every one of the 12,737,207 shapes billed both ways a round can end. None is billed
    /// more than 112, and one is billed exactly that.
    /// </summary>
    [Fact]
    public void No_hand_is_billed_more_than_the_maximum_however_the_round_ends()
    {
        var survey = Walk.EveryShapeBilled;

        Assert.Equal(ShapesByCounting(), survey.Shapes);
        Assert.Equal(Shapes, survey.Shapes);
        Assert.Equal(HeavyBombsRules.MaximumBillInCards, survey.Most);
        Assert.Equal(13, survey.Costliest.Count);
        Assert.Equal(4, survey.Costliest.CountOfRank(Card.TwoRank));
        Assert.Equal(new HeldBombs(ThreePairStraights: 0, FoursOfAKind: 3, FourPairStraights: 0), HeavyBombsRules.Prices.CostliestBombs(survey.Costliest));
    }

    /// <summary>
    /// The maximum is reached: the round of <see cref="MaximumLossTests.A_round_played_from_a_deal_bills_a_loser_exactly_the_maximum"/>,
    /// at the heavy prices with no instant win in force. Under <see cref="HeavyBombsRules.Rules"/> the same deal never
    /// gets played: seat 1's three fours of a kind are six pairs, an instant win.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_round_played_from_a_deal_bills_a_loser_exactly_the_maximum(int players)
    {
        string[] named = ["3s 4d 5s 6d 7s 8d 9s 10d Js Qd 4s 6s 8s", "2s 2c 2d 2h Ks Kc Kd Kh As Ac Ad Ah 9d", string.Empty, string.Empty];
        var deal = DealWith(firstSeat: 0, named[..players]);
        var start = Round.Start(deal, PricesAlone);
        Assert.IsType<RoundStarted>(Assert.Single(start.Events));

        var state = start.State;
        while (!state.IsFinished)
        {
            var seat = state.TurnSeat!.Value;
            var result = seat == 0 ? Round.Apply(state, seat, Move.Play(CardSet.Of(state.HandOf(seat).Highest))) : Round.Pass(state, seat);
            Assert.True(result.Accepted, $"seat {seat}: {result.Refusal}");
            state = result.State;
        }

        var outcome = state.Outcome!;
        Assert.True(outcome.WinnerSeat == 0 && outcome.ThreeOfSpadesFinish);
        var settlement = CardCountSettlement.Settle(outcome, Stake, HeavyBombsRules.DefaultRakeBasisPoints, HeavyBombsRules.Prices.MaximumLoss(Stake, players));
        var bill = settlement.Losers.Single(l => l.Seat == 1);
        Assert.Equal(
            [
                new SettlementLine(SettlementReason.NeverPlayed, 1, 26, 26_000),
                new SettlementLine(SettlementReason.ThreeOfSpadesFinish, 1, 26, 26_000),
                new SettlementLine(SettlementReason.HeldRedTwo, 2, 12, 12_000),
                new SettlementLine(SettlementReason.HeldBlackTwo, 2, 6, 6_000),
                new SettlementLine(SettlementReason.HeldFourOfAKind, 3, 42, 42_000),
            ],
            bill.Lines);
        Assert.Equal(HeavyBombsRules.MaximumBillInCards, bill.Cards);
        Assert.Equal(HeavyBombsRules.Prices.MaximumLoss(Stake, players), bill.Amount);

        Assert.Equal(InstantWinKind.SixPairs, InstantWins.Find(deal.Hands.Single(h => h.Seat == 1).Hand, HeavyBombsRules.Rules.InstantWins));
        Assert.True(Round.Start(deal, HeavyBombsRules.Rules).State.IsFinished);
    }

    /// <summary>
    /// A fact for the owner, not a second maximum: with the eleven instant wins in force the costliest hand that is no
    /// instant win costs 86 cards — never played against a winner out on the 3♠ (52), a red two (6), three pair-straights
    /// (14) and a four of a kind (14): five pairs, one short of "6 đôi" — and a round played under
    /// <see cref="HeavyBombsRules.Rules"/> bills it. The hold is 112 all the same (owner decision 2026-12-12): it does not
    /// rest on which hands win at the deal.
    /// </summary>
    [Fact]
    public void With_the_eleven_instant_wins_in_force_the_costliest_hand_costs_86_cards()
    {
        const string Example = "2h 5c 5h 6c 6h 7c 7h Ks Kc Kd Kh 9c Ad";
        Assert.Equal(86, Walk.EveryShapeBilled.MostWithoutAnInstantWin);
        Assert.Null(InstantWins.Find(Cards(Example), HeavyBombsRules.Rules.InstantWins));

        var start = Round.Start(DealOf(firstSeat: 0, "3s 4d 5s 6d 7s 8d 9s 10d Js Qd 4s 6s 8s", Example), HeavyBombsRules.Rules);
        Assert.IsType<RoundStarted>(Assert.Single(start.Events));
        var state = start.State;
        while (!state.IsFinished)
        {
            var seat = state.TurnSeat!.Value;
            state = (seat == 0 ? Round.Apply(state, seat, Move.Play(CardSet.Of(state.HandOf(seat).Highest))) : Round.Pass(state, seat)).State;
        }

        var bill = Assert.Single(CardCountSettlement.Settle(state.Outcome!, 1, 0).Losers);
        Assert.Equal(86, bill.Cards);
        Assert.True(bill.Cards < HeavyBombsRules.MaximumBillInCards);
    }

    [Fact]
    public void A_bill_does_not_depend_on_the_suits_of_the_cards_below_the_twos() => Walk.AssertABillDependsOnTheShapeAlone(seed: 20261212);

    /// <summary>"Bằng giá thối" (owner decision 2026-12-12): at the heavy prices too, what is chopped costs what the same cards cost held.</summary>
    [Fact]
    public void Everything_that_can_be_chopped_is_one_of_37_shapes_and_costs_what_its_shape_costs() => Walk.AssertEverythingChoppableCostsItsShape();

    /// <summary>
    /// THE inequality, at the heavy prices, on the walk: (A) penalties(what is left of H) + Σ price(chopped out of H) ≤
    /// penalties(H) for every family of things chopped out of every shape H; (M) one card fewer never costs more in
    /// penalties; and penalties(H) ≤ 60. A seat that was chopped has played: 2 × 12 + 60 = 84 cards at most, under 112 —
    /// and <see cref="A_seat_that_was_chopped_owes_78_cards_at_most"/> finds the true maximum. A seat pays for nothing but
    /// its own cards, in a chain of chops as anywhere: the families walked are every set of things its own hand can lose.
    /// </summary>
    [Fact]
    public void What_is_left_of_a_hand_and_what_was_chopped_out_of_it_never_cost_more_than_the_hand()
    {
        var chops = Walk.EveryShapeBilled.Chops;

        Assert.Null(chops.Counterexample);
        Assert.Equal(FamiliesByCounting(), chops.Families);
        Assert.Equal(FamiliesInEveryShape, chops.Families);
        Assert.Equal(CardsTakenOutByCounting(), chops.Removals);
        Assert.Equal(CardsTakenOutOfEveryShape, chops.Removals);

        Assert.Equal(MostPenaltiesOfAHand, chops.MostPenalties);
        Assert.Equal(4, chops.CostliestToHold.CountOfRank(Card.TwoRank));
        Assert.Equal(new HeldBombs(ThreePairStraights: 0, FoursOfAKind: 3, FourPairStraights: 0), HeavyBombsRules.Prices.CostliestBombs(chops.CostliestToHold));

        const int MostCardsOfASeatThatPlayed = Deal.HandSize - 1;
        Assert.Equal(84, (2 * MostCardsOfASeatThatPlayed) + chops.MostPenalties);
        Assert.True(84 <= HeavyBombsRules.MaximumBillInCards);
    }

    /// <summary>
    /// The true maxima, by the same walk: a seat that was chopped owes 78 at most — a four of a kind chopped (14) and nine
    /// cards left (9, and 9 more) that hold the four twos (18, and 14) and a four of a kind (14); the winner owes 60 at
    /// most — the four twos chopped as a four of a kind (32) and two more fours of a kind (28). Both settled on real cards.
    /// </summary>
    [Fact]
    public void A_seat_that_was_chopped_owes_78_cards_at_most()
    {
        var chops = Walk.EveryShapeBilled.Chops;
        var loser = chops.CostliestLoser ?? throw new Xunit.Sdk.XunitException("The search met no seat that was chopped.");
        var winner = chops.CostliestWinner ?? throw new Xunit.Sdk.XunitException("The search met no winner that was chopped.");

        Assert.Equal(MostAChoppedSeatCanOwe, loser.OwedInCards);
        Assert.True(loser.ThreeOfSpadesFinish);
        Assert.Equal(MostAWinnerCanOwe, winner.OwedInCards);
        Assert.True(winner.Left.IsEmpty);
        Assert.Equal(loser.OwedInCards, Walk.SettledOwedInCards(loser));
        Assert.Equal(winner.OwedInCards, Walk.SettledOwedInCards(winner));
        Assert.True(MostAChoppedSeatCanOwe < HeavyBombsRules.MaximumBillInCards && MostAWinnerCanOwe < MostAChoppedSeatCanOwe);
    }

    /// <summary>
    /// 78 reached: seat 1 leads its four fours, seat 0 chops them with four fives and then leads every trick with its
    /// strongest card, the 3♠ last; seat 1 is left with the four twos, the four kings and a nine.
    /// </summary>
    [Fact]
    public void A_round_played_from_a_deal_bills_a_chopped_seat_exactly_78_cards()
    {
        var start = Round.Start(
            DealOf(firstSeat: 1, "3s 5s 5c 5d 5h 6s 6d 7s 8d 9s 10d Js Qd", "4s 4c 4d 4h Ks Kc Kd Kh 2s 2c 2d 2h 9d"),
            PricesAlone);

        var outcome = PlayOut(start.State, chopperAndWinner: 0, chopped: 1, FourFours, FourFives);
        Assert.True(outcome.ThreeOfSpadesFinish);
        Assert.Equal([new Chop(ChopperSeat: 0, ChoppedSeat: 1, Combo("4s 4c 4d 4h"), PriceInCards: 14)], outcome.Chops);

        var seat = CardCountSettlement.Settle(outcome, Stake, HeavyBombsRules.DefaultRakeBasisPoints).Seats.Single(s => s.Seat == 1);
        Assert.Equal(
            [
                new SettlementLine(SettlementReason.CardsLeft, 9, 9, 9_000),
                new SettlementLine(SettlementReason.ThreeOfSpadesFinish, 1, 9, 9_000),
                new SettlementLine(SettlementReason.HeldRedTwo, 2, 12, 12_000),
                new SettlementLine(SettlementReason.HeldBlackTwo, 2, 6, 6_000),
                new SettlementLine(SettlementReason.HeldFourOfAKind, 2, 28, 28_000),
                new SettlementLine(SettlementReason.ChopPaid, 1, 14, 14_000),
            ],
            seat.Owes);
        Assert.Equal(MostAChoppedSeatCanOwe, seat.OwedInCards);
    }

    /// <summary>
    /// 60 reached, by the WINNER, in the thirty moves of
    /// <see cref="MaximumLossTests.A_round_played_from_a_deal_has_its_winner_owe_exactly_48_cards"/> at the heavy prices:
    /// seat 0's four fours (14), four twos (32) and four fives (14) are chopped. The chain rule shows as well: both of seat
    /// 0's own chops were chopped in turn, so their money goes on to the chain's last chopper — seat 0 receives no chop
    /// money at all, where under LightBombs it is paid 16 cards.
    /// </summary>
    [Fact]
    public void A_round_played_from_a_deal_has_its_winner_owe_exactly_60_cards_and_pays_its_chains_on()
    {
        var start = Round.Start(
            DealOf(
                firstSeat: 0,
                "2s 2c 2d 2h 4s 4c 4d 4h 5s 5c 5d 5h Ah",
                "6s 6c 7s 7c 8s 8c 9s 9c 3s 3c 10s 10c As",
                "Js Jc Jd Jh Ks Kc Kd Kh 3d 9d 10d Ac Ad",
                "Qs Qc Qd Qh 6d 6h 7d 7h 8d 8h 3h 9h 10h"),
            PricesAlone);
        var state = start.State.After(
            (0, "4s 4c 4d 4h"), (1, Pass), (2, "Js Jc Jd Jh"), (3, Pass), (0, Pass),
            (2, "3d"), (3, "9h"), (0, Pass), (1, Pass), (2, Pass),
            (3, "Qs Qc Qd Qh"), (0, "2s 2c 2d 2h"), (1, "6s 6c 7s 7c 8s 8c 9s 9c"), (2, Pass), (3, Pass), (0, Pass),
            (1, "3s"), (2, Pass), (3, "10h"), (0, Pass), (1, Pass),
            (3, "6d 6h 7d 7h 8d 8h"), (0, "5s 5c 5d 5h"), (1, Pass), (2, "Ks Kc Kd Kh"), (3, Pass), (0, Pass),
            (2, "9d"), (3, Pass), (0, "Ah"));

        var outcome = state.Outcome ?? throw new Xunit.Sdk.XunitException("The thirty moves end the round.");
        Assert.Equal(
            [
                new Chop(ChopperSeat: 2, ChoppedSeat: 0, Combo("4s 4c 4d 4h"), PriceInCards: 14),
                new Chop(ChopperSeat: 0, ChoppedSeat: 3, Combo("Qs Qc Qd Qh"), PriceInCards: 14),
                new Chop(ChopperSeat: 1, ChoppedSeat: 0, Combo("2s 2c 2d 2h"), PriceInCards: 32) { ChopsAChop = true },
                new Chop(ChopperSeat: 0, ChoppedSeat: 3, Combo("6d 6h 7d 7h 8d 8h"), PriceInCards: 14),
                new Chop(ChopperSeat: 2, ChoppedSeat: 0, Combo("5s 5c 5d 5h"), PriceInCards: 14) { ChopsAChop = true },
            ],
            outcome.Chops);

        var settlement = CardCountSettlement.Settle(outcome, Stake, HeavyBombsRules.DefaultRakeBasisPoints, HeavyBombsRules.Prices.MaximumLoss(Stake, 4));
        var winner = settlement.Seats.Single(seat => seat.Seat == 0);
        Assert.Equal([new SettlementLine(SettlementReason.ChopPaid, 3, 60, 60_000)], winner.Owes);
        Assert.Equal([new SettlementLine(SettlementReason.Collected, 3, 8, 8_000)], winner.Receives);
        Assert.Equal(MostAWinnerCanOwe, winner.OwedInCards);

        // Seat 1 is paid seat 3's four queens and seat 0's four twos; seat 2 its own chop of the four fours, and seat 3's
        // three pair-straights with seat 0's four fives.
        Assert.Equal(new SettlementLine(SettlementReason.ChopReceived, 2, 46, 46_000), settlement.Seats.Single(s => s.Seat == 1).Receives[^1]);
        Assert.Equal(new SettlementLine(SettlementReason.ChopReceived, 3, 42, 42_000), settlement.Seats.Single(s => s.Seat == 2).Receives[^1]);
        Assert.Equal(new SettlementLine(SettlementReason.ChopPaid, 2, 28, 28_000), settlement.Seats.Single(s => s.Seat == 3).Owes[^1]);
        Assert.Equal([-52_160, 42_000, 39_000, -29_000], settlement.Seats.Select(seat => seat.Net));
        Assert.Equal(160, settlement.Rake);
    }

    [Fact]
    public void The_stake_must_be_one_or_more_and_leave_every_bill_of_the_table_javascript_safe()
    {
        const long LargestForFour = MoneyLimits.MaxAbsoluteAmount / (112 * 3);

        Assert.Equal(112 * LargestForFour, HeavyBombsRules.Prices.MaximumLoss(LargestForFour, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => HeavyBombsRules.Prices.MaximumLoss(LargestForFour + 1, 4));
        Assert.Equal(112 * (LargestForFour + 1), HeavyBombsRules.Prices.MaximumLoss(LargestForFour + 1, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => HeavyBombsRules.Prices.MaximumLoss(0, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => HeavyBombsRules.Prices.MaximumLoss(1_000, 5));

        // The settlement asks the same of the stake, by the round's own rules: a two-seat round of HeavyBombs too large for
        // JavaScript is refused before anything is billed.
        const long LargestForTwo = MoneyLimits.MaxAbsoluteAmount / 112;
        var outcome = Walk.Outcome(Cards("4s"), threeOfSpadesFinish: false);
        Assert.Throws<ArgumentOutOfRangeException>(() => CardCountSettlement.Settle(outcome, LargestForTwo + 1, 0));
        Assert.Equal(-LargestForTwo, CardCountSettlement.Settle(outcome, LargestForTwo, 0).Seats[1].Net);
    }

    // Whether the ranks of a hand alone make it one of the eleven instant wins: the four twos or two fours of a kind (the
    // twos counting), the four threes, six pairs, five pair-straights (six included), the dragon straight. Cards played
    // from a hand never undo one of these. The kinds that rest on suits - one colour, the pair-straights with the 3♠ - are
    // left out: the 86 found is then a bound from above, and the round above reaches it.
    private static bool IsAnInstantWinByItsRanks(CardSet hand)
    {
        var fours = 0;
        var pairs = 0;
        var ranksHeld = 0;
        var pairRun = 0;
        var longestPairRun = 0;
        for (var rank = Card.LowestRank; rank <= Card.TwoRank; rank++)
        {
            var count = hand.CountOfRank(rank);
            fours += count == Card.SuitCount ? 1 : 0;
            pairs += count / 2;
            if (rank <= Card.AceRank)
            {
                ranksHeld += count > 0 ? 1 : 0;
                pairRun = count >= 2 ? pairRun + 1 : 0;
                longestPairRun = Math.Max(longestPairRun, pairRun);
            }
        }

        return fours >= 2 || hand.CountOfRank(Card.TwoRank) == 4 || hand.CountOfRank(Card.LowestRank) == 4
            || pairs >= 6 || longestPairRun >= 5 || ranksHeld == Ranks3ToA;
    }
}
