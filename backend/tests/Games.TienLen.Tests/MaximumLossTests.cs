using System.Collections.Immutable;
using Platform.Core.Ledger;
using static Games.TienLen.Tests.CardCountWalk;
using static Games.TienLen.Tests.TestCards;
using static Games.TienLen.Tests.TestRounds;

namespace Games.TienLen.Tests;

/// <summary>
/// The most a player can lose in one round — what the server holds at the deal. Proved in two halves: no hand, of the
/// 12.7 million there are by rank counts and by the colour of its twos, is billed more however the round ends (exhaustive);
/// and a round played from a deal through the state machine bills a loser exactly that much (reached), for two, three and
/// four players.
/// <para>
/// Chop money (owner decision 2026-10-10) adds what was chopped out of a seat's hand to what the seat owes, and the
/// maximum stands. Proved the same way, on the same walk: what is left of a hand and what was chopped out of it never
/// cost more than the hand (exhaustive, every family of things that can be chopped out of every shape); the most a seat
/// that was chopped can owe is <see cref="MostAChoppedSeatCanOwe"/> cards (exhaustive, and reached by a round played
/// from a deal); and the seat that owes the maximum never played, so nothing was ever chopped out of its hand.
/// </para>
/// </summary>
public sealed class MaximumLossTests
{
    /// <summary>The most a seat that was chopped can owe, in cards: found by the exhaustive search below, reached by a round.</summary>
    internal const int MostAChoppedSeatCanOwe = 66;

    /// <summary>
    /// The most the WINNER can owe, in cards: it owes nothing but its chops. Found by the exhaustive search below (every
    /// family of things that can be chopped out of twelve cards - its last play is never chopped) and REACHED by a round
    /// played from a deal (<see cref="A_round_played_from_a_deal_has_its_winner_owe_exactly_48_cards"/>): the bound is
    /// exact.
    /// </summary>
    internal const int MostAWinnerCanOwe = 48;

    /// <summary>No hand's twos and bombs cost more: the four twos (18, and 10 as a four of a kind) and two more fours of a kind.</summary>
    private const int MostPenaltiesOfAHand = 48;

    // The bombs of the rounds played below: four fours led, four fives on them.
    private static readonly CardSet FourFours = Cards("4s 4c 4d 4h");
    private static readonly CardSet FourFives = Cards("5s 5c 5d 5h");

    // The walk, on the numbers of LightBombs; a hand that is an "other rounds" instant win by its ranks is left out of
    // the 87 below.
    private static readonly CardCountWalk Walk = new(LightBombsRules.OtherRounds, IsAnOtherRoundsInstantWinByItsRanks);

    /// <summary>
    /// A loser that never played (26), against a winner out on the 3♠ alone (26 more), holding the four twos (6 + 6 + 3 + 3,
    /// and 10 as a four of a kind) and two more fours of a kind (10 + 10): 100 cards.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void The_most_a_player_can_lose_is_100_cards_at_the_stake_whatever_the_number_of_players(int players)
    {
        Assert.Equal(100, LightBombsRules.MaximumBillInCards);
        Assert.Equal(100, LightBombsRules.Prices.MaximumLoss(1, players));
        Assert.Equal(100_000, LightBombsRules.Prices.MaximumLoss(1_000, players));
        Assert.Equal(1_000_000_000, LightBombsRules.Prices.MaximumLoss(10_000_000, players));   // the client's highest stake tile
    }

    /// <summary>
    /// Exhaustive: a bill depends on a hand only through how many cards of each rank it holds and through the colour of
    /// its twos (<see cref="A_bill_does_not_depend_on_the_suits_of_the_cards_below_the_twos"/>), so every hand is one of
    /// 12,737,207 shapes — 0 to 4 cards of each rank from 3 to A, 0 to 2 red twos, 0 to 2 black twos, 1 to 13 cards in
    /// all. Each shape is billed by <see cref="CardCountSettlement.Settle(RoundOutcome, long, int)"/> twice: the winner out on the 3♠ alone (then the loser
    /// cannot hold the 3♠) or not. None is billed more than the maximum, and one is billed exactly that.
    /// </summary>
    [Fact]
    public void No_hand_is_billed_more_than_the_maximum_however_the_round_ends()
    {
        var survey = Walk.EveryShapeBilled;

        Assert.Equal(ShapesByCounting(), survey.Shapes);
        Assert.Equal(Shapes, survey.Shapes);
        Assert.Equal(12_737_207, survey.Shapes);
        Assert.Equal(LightBombsRules.MaximumBillInCards, survey.Most);
        // The costliest shape: thirteen cards, the four twos and two more fours of a kind.
        Assert.Equal(13, survey.Costliest.Count);
        Assert.Equal(4, survey.Costliest.CountOfRank(Card.TwoRank));
        Assert.Equal(new HeldBombs(ThreePairStraights: 0, FoursOfAKind: 3, FourPairStraights: 0), LightBombsRules.Prices.CostliestBombs(survey.Costliest));
    }

    /// <summary>
    /// The maximum is not only a bound: this round, played move by move from a deal of a table's opening round (where four
    /// twos are no instant win), ends with seat 1 owing it. Seat 0 leads every trick with its strongest card and keeps the
    /// 3♠ for last; nobody else ever plays.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_round_played_from_a_deal_bills_a_loser_exactly_the_maximum(int players)
    {
        string[] named = ["3s 4d 5s 6d 7s 8d 9s 10d Js Qd 4s 6s 8s", "2s 2c 2d 2h Ks Kc Kd Kh As Ac Ad Ah 9d", string.Empty, string.Empty];
        var start = Round.Start(DealWith(firstSeat: 0, named[..players]), LightBombsRules.OpeningRound);
        Assert.IsType<RoundStarted>(Assert.Single(start.Events));

        var state = start.State;
        while (!state.IsFinished)
        {
            var seat = state.TurnSeat!.Value;
            var result = seat == 0
                ? Round.Apply(state, seat, Move.Play(CardSet.Of(state.HandOf(seat).Highest)))
                : Round.Pass(state, seat);
            Assert.True(result.Accepted, $"seat {seat}: {result.Refusal}");
            state = result.State;
        }

        var outcome = state.Outcome!;
        Assert.Equal(0, outcome.WinnerSeat);
        Assert.True(outcome.ThreeOfSpadesFinish);

        const long Stake = 1_000;
        var settlement = CardCountSettlement.Settle(outcome, Stake, LightBombsRules.DefaultRakeBasisPoints);
        var bill = settlement.Losers.Single(l => l.Seat == 1);
        Assert.Equal(
            [
                new SettlementLine(SettlementReason.NeverPlayed, 1, 26, 26_000),
                new SettlementLine(SettlementReason.ThreeOfSpadesFinish, 1, 26, 26_000),
                new SettlementLine(SettlementReason.HeldRedTwo, 2, 12, 12_000),
                new SettlementLine(SettlementReason.HeldBlackTwo, 2, 6, 6_000),
                new SettlementLine(SettlementReason.HeldFourOfAKind, 3, 30, 30_000),
            ],
            bill.Lines);
        Assert.Equal(LightBombsRules.MaximumBillInCards, bill.Cards);
        Assert.Equal(LightBombsRules.Prices.MaximumLoss(Stake, players), bill.Amount);
        Assert.All(settlement.Losers, l => Assert.True(l.Amount <= LightBombsRules.Prices.MaximumLoss(Stake, players)));
    }

    /// <summary>
    /// A fact for the owner, not a second maximum: with the sheet's "other rounds" instant wins in force a hand with the
    /// four twos, six pairs, five pair-straights or the dragon straight wins at the deal instead of losing, and the
    /// costliest hand left costs 87 cards — a loser that never played against a winner out on the 3♠ (52), three twos
    /// (6 + 6 + 3) and two fours of a kind (20). The server holds <see cref="LightBombsRules.Prices.MaximumLoss"/> in every round.
    /// </summary>
    [Fact]
    public void With_the_other_rounds_instant_wins_in_force_the_costliest_hand_costs_87_cards()
    {
        var example = Cards("2c 2d 2h Ks Kc Kd Kh As Ac Ad Ah 9d Qs");
        var bill = Assert.Single(CardCountSettlement.Settle(Walk.Outcome(example, threeOfSpadesFinish: true), 1, 0).Losers);

        Assert.Equal(87, Walk.EveryShapeBilled.MostWithoutAnInstantWin);
        Assert.Null(InstantWins.Find(example, LightBombsRules.OtherRounds.InstantWins));
        Assert.Equal(87, bill.Cards);
    }

    /// <summary>
    /// What makes the exhaustive proof exhaustive: move every card below the twos to another suit of its rank, keep the
    /// twos, and the bill is the same. Twenty thousand random hands, each reshuffled rank by rank.
    /// </summary>
    [Fact]
    public void A_bill_does_not_depend_on_the_suits_of_the_cards_below_the_twos()
    {
        Walk.AssertABillDependsOnTheShapeAlone(seed: 20261009);
    }

    /// <summary>
    /// What the search below calls "a thing that can be chopped" is everything the rules can ever record as chopped, at
    /// the rules' own price. Every set of one to four cards there is (294,203), and every choice of two cards from each
    /// of three or four ranks in a row, is classified by the rules; each one that can be chopped - a bomb has four, six
    /// or eight cards, a two is one card, a pair two - has exactly one of the 37 shapes, and costs what that shape costs:
    /// a price depends on the kind of the thing and on the colour of its twos, on nothing else. And each costs, chopped,
    /// exactly what the rules bill a seat that still HOLDS those very cards at the end, beyond their count: "giá chặt =
    /// giá thối của đúng những lá đó", with no exception (four twos: 28).
    /// </summary>
    [Fact]
    public void Everything_that_can_be_chopped_is_one_of_37_shapes_and_costs_what_its_shape_costs()
    {
        Walk.AssertEverythingChoppableCostsItsShape();
    }

    /// <summary>
    /// Chop money and the hold: THE inequality. What a seat owes at the end of a round is the cards it still holds -
    /// counted once, or twice after the 3♠ - plus the PENALTIES of those cards (its twos, its bombs), plus the price of
    /// everything that was chopped out of its hand. Call penalties(H) what the twos and the bombs of a hand H cost.
    /// <para>
    /// Exhaustive, on the walk over the 12,737,207 shapes. Here a shape H stands for "the cards a seat still holds
    /// TOGETHER WITH the cards that were chopped out of its hand" - any part of what it was dealt, the rest having been
    /// played and not chopped. For every H:
    /// </para>
    /// <list type="bullet">
    /// <item>(A) every family of things that can be chopped, taken out of H together - one two, pairs of twos, the four
    ///   twos as a four of a kind, bombs, the same bomb twice when the cards are there: any number of the 37 shapes that
    ///   fits in H, a card in one thing at most - satisfies penalties(what is left of H) + the prices ≤ penalties(H);</item>
    /// <item>(M) taking any one card out of H never raises the penalties: penalties(H less the card) ≤ penalties(H). So
    ///   the thirteen cards a seat was dealt cost at least what any part of them costs;</item>
    /// <item>(48) penalties(H) is 48 at most.</item>
    /// </list>
    /// <para>
    /// Why that is everything: a thing is chopped only after its seat played it, so the things chopped out of a seat's
    /// hand are sets of its own thirteen cards, no card in two of them and none still in its hand; and they are among the
    /// 37 shapes (<see cref="Everything_that_can_be_chopped_is_one_of_37_shapes_and_costs_what_its_shape_costs"/>). The
    /// suits below the twos change neither a bill nor a price. The families walked are MORE than a round can produce (the
    /// search does not ask who held the bomb that chopped): a bound from above, which a played round then reaches.
    /// </para>
    /// <para>
    /// Together: penalties(left) + Σ price(chopped) ≤ penalties(left and chopped) ≤ penalties(the thirteen dealt) ≤ 48.
    /// A seat that was chopped has played: it holds twelve cards at most, 24 when counted twice. 72 cards, under the 100
    /// the server holds - and <see cref="A_seat_that_was_chopped_owes_66_cards_at_most"/> finds the true maximum.
    /// </para>
    /// </summary>
    [Fact]
    public void What_is_left_of_a_hand_and_what_was_chopped_out_of_it_never_cost_more_than_the_hand()
    {
        var chops = Walk.EveryShapeBilled.Chops;

        Assert.Null(chops.Counterexample);
        Assert.Equal(FamiliesByCounting(), chops.Families);
        Assert.Equal(FamiliesInEveryShape, chops.Families);
        Assert.Equal(49_149_194, chops.Families);
        Assert.Equal(CardsTakenOutByCounting(), chops.Removals);
        Assert.Equal(CardsTakenOutOfEveryShape, chops.Removals);
        Assert.Equal(90_376_636, chops.Removals);

        // (48): the four twos and two more fours of a kind, in a hand of twelve cards already.
        Assert.Equal(MostPenaltiesOfAHand, chops.MostPenalties);
        Assert.Equal(4, chops.CostliestToHold.CountOfRank(Card.TwoRank));
        Assert.Equal(new HeldBombs(ThreePairStraights: 0, FoursOfAKind: 3, FourPairStraights: 0), LightBombsRules.Prices.CostliestBombs(chops.CostliestToHold));

        // A seat that was chopped holds twelve cards at most: 24 when counted twice, and 48 of penalties and chops.
        const int MostCardsOfASeatThatPlayed = Deal.HandSize - 1;
        Assert.Equal(72, (2 * MostCardsOfASeatThatPlayed) + chops.MostPenalties);
        Assert.True(72 <= LightBombsRules.MaximumBillInCards);
    }

    /// <summary>
    /// The true maximum, by the same exhaustive walk and without the inequality above: for every shape H and every family
    /// of things chopped out of it, what the seat owes - the cards left counted once, or twice when the winner went out on
    /// the 3♠ alone (then the seat never held the 3♠: H has three threes at most), their penalties, the prices. The most
    /// is 66: a four of a kind was chopped (10), and the seat is left with nine cards (9, and 9 more), the four twos
    /// (18, and 10 as a four of a kind) and one more four of a kind (10). The rules agree on the very cards the search
    /// found. The same 66 the other way round: the four twos were chopped (28) and the nine cards left hold two fours of
    /// a kind (9, 9 more, 20) - a chopped thing costs what it would cost held, so chopping moves the cost, it adds none.
    /// The winner, which owes nothing but its chops, owes 48 at most - reached by play as well, in a round of its own:
    /// the four twos chopped as a four of a kind (28) and two more fours of a kind (20).
    /// </summary>
    [Fact]
    public void A_seat_that_was_chopped_owes_66_cards_at_most()
    {
        var chops = Walk.EveryShapeBilled.Chops;
        var loser = chops.CostliestLoser ?? throw new Xunit.Sdk.XunitException("The search met no seat that was chopped.");
        var winner = chops.CostliestWinner ?? throw new Xunit.Sdk.XunitException("The search met no winner that was chopped.");

        Assert.Equal(66, loser.OwedInCards);
        Assert.Equal(MostAChoppedSeatCanOwe, loser.OwedInCards);
        Assert.True(loser.ThreeOfSpadesFinish);
        Assert.Equal(9, loser.Left.Count);
        Assert.Equal(4, loser.Left.CountOfRank(Card.TwoRank));
        Assert.Equal(new HeldBombs(ThreePairStraights: 0, FoursOfAKind: 2, FourPairStraights: 0), LightBombsRules.Prices.CostliestBombs(loser.Left));
        var chopped = Assert.Single(loser.Chopped);
        Assert.Equal(CombinationKind.FourOfAKind, chopped.Example.Kind);
        Assert.Equal(10, chopped.PriceInCards);

        Assert.Equal(48, winner.OwedInCards);
        Assert.Equal(MostAWinnerCanOwe, winner.OwedInCards);
        Assert.True(winner.Left.IsEmpty);
        Assert.Equal([10, 10, 28], winner.Chopped.Select(thing => thing.PriceInCards).Order());

        // The search's arithmetic is the rules': settle the seats it found, on real cards.
        Assert.Equal(loser.OwedInCards, Walk.SettledOwedInCards(loser));
        Assert.Equal(winner.OwedInCards, Walk.SettledOwedInCards(winner));

        // Below what the server holds, with room: the seat that owes the maximum was never chopped.
        Assert.True(MostAChoppedSeatCanOwe < LightBombsRules.MaximumBillInCards && MostAWinnerCanOwe < MostAChoppedSeatCanOwe);
    }

    /// <summary>
    /// The search takes every family out of a hand, once: the same thing twice when the cards are there, twos one by one
    /// and as a pair. Two hands small enough to list by hand.
    /// </summary>
    [Fact]
    public void The_search_takes_every_family_of_things_out_of_a_hand_once()
    {
        // A red two, a black two and four fours: the twos alone, together, as a pair - each with and without the fours.
        string[] expected =
        [
            "2h", "2s", "2h + 2s", "2s 2h", "4s 4c 4d 4h",
            "2h + 4s 4c 4d 4h", "2s + 4s 4c 4d 4h", "2h + 2s + 4s 4c 4d 4h", "2s 2h + 4s 4c 4d 4h",
        ];
        Assert.Equal(expected.Order(StringComparer.Ordinal), Walk.FamiliesOf(Cards("2h 2s 4s 4c 4d 4h")).Order(StringComparer.Ordinal));

        // Twelve cards in three ranks: any of the three fours of a kind (7 families), or 33-44-55 once, or twice.
        var families = Walk.FamiliesOf(Cards("3s 3c 3d 3h 4s 4c 4d 4h 5s 5c 5d 5h"));
        Assert.Equal(9, families.Count);
        Assert.Contains("3d 3h 4d 4h 5d 5h", families);
        Assert.Contains("3d 3h 4d 4h 5d 5h + 3d 3h 4d 4h 5d 5h", families);
        Assert.Contains("3s 3c 3d 3h + 4s 4c 4d 4h + 5s 5c 5d 5h", families);
        Assert.Equal(families.Count, families.Distinct().Count());

        // Nothing to chop in a hand without twos, fours or pairs in a row.
        Assert.Empty(Walk.FamiliesOf(Cards("3s 4c 5d 7h 7s 9c Jd Kh")));
    }

    /// <summary>
    /// 66 is not only a bound: this round, played move by move from a deal of a table's opening round (where four twos
    /// are no instant win), ends with seat 1 owing it. Seat 1 leads its four fours, seat 0 chops them with four fives and
    /// then leads every trick with its strongest card, keeping the 3♠ for last; seat 1 never plays again and is left with
    /// the four twos, the four kings and a nine.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_round_played_from_a_deal_bills_a_chopped_seat_exactly_66_cards(int players)
    {
        string[] named = ["3s 5s 5c 5d 5h 6s 6d 7s 8d 9s 10d Js Qd", "4s 4c 4d 4h Ks Kc Kd Kh 2s 2c 2d 2h 9d", string.Empty, string.Empty];
        var start = Round.Start(DealWith(firstSeat: 1, named[..players]), LightBombsRules.OpeningRound);
        Assert.IsType<RoundStarted>(Assert.Single(start.Events));

        var outcome = PlayOut(start.State, chopperAndWinner: 0, chopped: 1, FourFours, FourFives);
        Assert.Equal(0, outcome.WinnerSeat);
        Assert.True(outcome.ThreeOfSpadesFinish);
        Assert.Equal([new Chop(ChopperSeat: 0, ChoppedSeat: 1, Combo("4s 4c 4d 4h"), PriceInCards: 10)], outcome.Chops);

        const long Stake = 1_000;
        var settlement = CardCountSettlement.Settle(outcome, Stake, LightBombsRules.DefaultRakeBasisPoints);
        var seat = settlement.Seats.Single(s => s.Seat == 1);
        Assert.Equal(
            [
                new SettlementLine(SettlementReason.CardsLeft, 9, 9, 9_000),
                new SettlementLine(SettlementReason.ThreeOfSpadesFinish, 1, 9, 9_000),
                new SettlementLine(SettlementReason.HeldRedTwo, 2, 12, 12_000),
                new SettlementLine(SettlementReason.HeldBlackTwo, 2, 6, 6_000),
                new SettlementLine(SettlementReason.HeldFourOfAKind, 2, 20, 20_000),
                new SettlementLine(SettlementReason.ChopPaid, 1, 10, 10_000),
            ],
            seat.Owes);
        Assert.Equal(MostAChoppedSeatCanOwe, seat.OwedInCards);
        Assert.Empty(seat.Receives);
        Assert.Equal(-66_000, seat.Net);
        Assert.True(-seat.Net <= LightBombsRules.Prices.MaximumLoss(Stake, players));
        Assert.Equal(new SettlementLine(SettlementReason.ChopReceived, 1, 10, 10_000), settlement.Seats.Single(s => s.Seat == 0).Receives[^1]);
    }

    /// <summary>
    /// The other hand that owes 66, played as well: seat 1 leads its four twos as a four of a kind - nothing but four
    /// pair-straights chops them -, seat 0 chops with 5-6-7-8 in pairs and then leads every trick with its strongest
    /// card, the 3♠ last. The four twos cost seat 1 what they would have cost it in its hand, 28, and its nine cards left
    /// hold two fours of a kind.
    /// </summary>
    [Fact]
    public void A_round_played_from_a_deal_bills_66_cards_to_a_seat_whose_four_twos_were_chopped()
    {
        var start = Round.Start(
            DealWith(firstSeat: 1, "3s 5s 5c 6s 6c 7s 7c 8s 8c 9s 10d Js Qd", "2s 2c 2d 2h Ks Kc Kd Kh As Ac Ad Ah 9d"),
            LightBombsRules.OpeningRound);
        Assert.IsType<RoundStarted>(Assert.Single(start.Events));

        var outcome = PlayOut(start.State, chopperAndWinner: 0, chopped: 1, Cards("2s 2c 2d 2h"), Cards("5s 5c 6s 6c 7s 7c 8s 8c"));
        Assert.True(outcome.ThreeOfSpadesFinish);
        Assert.Equal([new Chop(ChopperSeat: 0, ChoppedSeat: 1, Combo("2s 2c 2d 2h"), PriceInCards: 28)], outcome.Chops);

        const long Stake = 1_000;
        var seat = CardCountSettlement.Settle(outcome, Stake, LightBombsRules.DefaultRakeBasisPoints).Seats.Single(s => s.Seat == 1);
        Assert.Equal(
            [
                new SettlementLine(SettlementReason.CardsLeft, 9, 9, 9_000),
                new SettlementLine(SettlementReason.ThreeOfSpadesFinish, 1, 9, 9_000),
                new SettlementLine(SettlementReason.HeldFourOfAKind, 2, 20, 20_000),
                new SettlementLine(SettlementReason.ChopPaid, 1, 28, 28_000),
            ],
            seat.Owes);
        Assert.Equal(MostAChoppedSeatCanOwe, seat.OwedInCards);
        Assert.Equal(-66_000, seat.Net);
    }

    /// <summary>
    /// 48 is not only a bound either: the WINNER of this round owes it, exactly (the round was built by the reviewer of
    /// chop money, docs/soat/p6/rc1-chop.md CM-1). Four seats, a table's opening round, thirty moves through the state
    /// machine: seat 0's four fours are chopped by four jacks (10), its four twos by four pair-straights (28), its four
    /// fives by four kings (10); it chops twice itself (a four of a kind 10, three pair-straights 6) and goes out on its
    /// last card. It collects 8 cards and ends 24,160 BELOW zero at a table of 1,000: the seat that goes out first is not
    /// "the seat above zero".
    /// </summary>
    [Fact]
    public void A_round_played_from_a_deal_has_its_winner_owe_exactly_48_cards()
    {
        var start = Round.Start(
            DealOf(
                firstSeat: 0,
                "2s 2c 2d 2h 4s 4c 4d 4h 5s 5c 5d 5h Ah",
                "6s 6c 7s 7c 8s 8c 9s 9c 3s 3c 10s 10c As",
                "Js Jc Jd Jh Ks Kc Kd Kh 3d 9d 10d Ac Ad",
                "Qs Qc Qd Qh 6d 6h 7d 7h 8d 8h 3h 9h 10h"),
            LightBombsRules.OpeningRound);
        Assert.IsType<RoundStarted>(Assert.Single(start.Events));

        (int Seat, string Move)[] moves =
        [
            (0, "4s 4c 4d 4h"), (1, Pass), (2, "Js Jc Jd Jh"), (3, Pass), (0, Pass),
            (2, "3d"), (3, "9h"), (0, Pass), (1, Pass), (2, Pass),
            (3, "Qs Qc Qd Qh"), (0, "2s 2c 2d 2h"), (1, "6s 6c 7s 7c 8s 8c 9s 9c"), (2, Pass), (3, Pass), (0, Pass),
            (1, "3s"), (2, Pass), (3, "10h"), (0, Pass), (1, Pass),
            (3, "6d 6h 7d 7h 8d 8h"), (0, "5s 5c 5d 5h"), (1, Pass), (2, "Ks Kc Kd Kh"), (3, Pass), (0, Pass),
            (2, "9d"), (3, Pass), (0, "Ah"),
        ];
        var state = start.State;
        var chops = new List<Chop>();
        foreach (var (seat, move) in moves)
        {
            var result = state.Move(seat, move);
            Assert.True(result.Accepted, $"seat {seat} {move}: {result.Refusal}");
            if (result.Chop is { } chop)
            {
                chops.Add(chop);
            }

            state = result.State;
        }

        var outcome = state.Outcome ?? throw new Xunit.Sdk.XunitException("The thirty moves end the round.");
        Assert.Equal(0, outcome.WinnerSeat);
        Assert.False(outcome.ThreeOfSpadesFinish);
        Assert.Equal(
            [
                new Chop(ChopperSeat: 2, ChoppedSeat: 0, Combo("4s 4c 4d 4h"), PriceInCards: 10),
                new Chop(ChopperSeat: 0, ChoppedSeat: 3, Combo("Qs Qc Qd Qh"), PriceInCards: 10),
                new Chop(ChopperSeat: 1, ChoppedSeat: 0, Combo("2s 2c 2d 2h"), PriceInCards: 28) { ChopsAChop = true },
                new Chop(ChopperSeat: 0, ChoppedSeat: 3, Combo("6d 6h 7d 7h 8d 8h"), PriceInCards: 6),
                new Chop(ChopperSeat: 2, ChoppedSeat: 0, Combo("5s 5c 5d 5h"), PriceInCards: 10) { ChopsAChop = true },
            ],
            outcome.Chops);
        Assert.Equal(chops, outcome.Chops);

        const long Stake = 1_000;
        var settlement = CardCountSettlement.Settle(outcome, Stake, LightBombsRules.DefaultRakeBasisPoints);
        var winner = settlement.Seats.Single(seat => seat.Seat == 0);
        Assert.Equal([new SettlementLine(SettlementReason.ChopPaid, 3, 48, 48_000)], winner.Owes);
        Assert.Equal(
            [new SettlementLine(SettlementReason.Collected, 3, 8, 8_000), new SettlementLine(SettlementReason.ChopReceived, 2, 16, 16_000)],
            winner.Receives);
        Assert.Equal(MostAWinnerCanOwe, winner.OwedInCards);
        Assert.Equal(160, winner.RakePaid);
        Assert.Equal([-24_160, 24_000, 17_000, -17_000], settlement.Seats.Select(seat => seat.Net));
        Assert.Equal(160, settlement.Rake);
        Assert.True(-winner.Net <= LightBombsRules.Prices.MaximumLoss(Stake, players: 4));
    }

    /// <summary>
    /// "Cóng": the seat that owes the maximum never played a card, so nothing was ever on the table from its hand and
    /// nothing of it was chopped - its worst case is what it was before chop money, 100 cards. Here seat 2 is chopped by
    /// seat 0 in the very round where seat 1, holding the costliest hand there is, never plays: seat 1 owes exactly the
    /// maximum and not a card of chop money, and an outcome that names it in a chop is refused.
    /// </summary>
    [Fact]
    public void A_seat_that_never_played_was_never_chopped_and_still_owes_the_maximum_at_most()
    {
        var start = Round.Start(
            DealWith(firstSeat: 2, "3s 5s 5c 5d 5h 6s 6d 7s 8d 9s 10d Js Qd", "2s 2c 2d 2h Ks Kc Kd Kh As Ac Ad Ah 9d", "4s 4c 4d 4h"),
            LightBombsRules.OpeningRound);
        Assert.IsType<RoundStarted>(Assert.Single(start.Events));

        var outcome = PlayOut(start.State, chopperAndWinner: 0, chopped: 2, FourFours, FourFives);
        Assert.True(outcome.ThreeOfSpadesFinish);
        Assert.Equal([new Chop(ChopperSeat: 0, ChoppedSeat: 2, Combo("4s 4c 4d 4h"), PriceInCards: 10)], outcome.Chops);
        Assert.Equal(Deal.HandSize, outcome.Hands.Single(h => h.Seat == 1).Hand.Count);

        const long Stake = 1_000;
        var settlement = CardCountSettlement.Settle(outcome, Stake, LightBombsRules.DefaultRakeBasisPoints);
        var neverPlayed = settlement.Seats.Single(s => s.Seat == 1);
        Assert.DoesNotContain(neverPlayed.Owes, line => line.Reason == SettlementReason.ChopPaid);
        Assert.Equal(new SettlementLine(SettlementReason.NeverPlayed, 1, 26, 26_000), neverPlayed.Owes[0]);
        Assert.Equal(LightBombsRules.MaximumBillInCards, neverPlayed.OwedInCards);
        Assert.Equal(-LightBombsRules.Prices.MaximumLoss(Stake, 3), neverPlayed.Net);

        // The seat that was chopped owes its nine cards twice over and the chop: far below.
        var chopped = settlement.Seats.Single(s => s.Seat == 2);
        Assert.Equal(new SettlementLine(SettlementReason.ChopPaid, 1, 10, 10_000), chopped.Owes[^1]);
        Assert.Equal(9 + 9 + 10, chopped.OwedInCards);

        // A chop that names the seat that never played cannot have happened: it is refused, not billed.
        var impossible = outcome with { Chops = [.. outcome.Chops, new Chop(ChopperSeat: 2, ChoppedSeat: 1, Combo("5s 5c 5d 5h"), PriceInCards: 10)] };
        Assert.Throws<ArgumentException>(() => CardCountSettlement.Settle(impossible, Stake, LightBombsRules.DefaultRakeBasisPoints));
    }

    [Fact]
    public void The_stake_must_be_one_or_more_and_leave_every_bill_of_the_table_javascript_safe()
    {
        const long LargestForFour = MoneyLimits.MaxAbsoluteAmount / (100 * 3);

        Assert.Equal(100 * LargestForFour, LightBombsRules.Prices.MaximumLoss(LargestForFour, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => LightBombsRules.Prices.MaximumLoss(LargestForFour + 1, 4));
        Assert.Equal(100 * (LargestForFour + 1), LightBombsRules.Prices.MaximumLoss(LargestForFour + 1, 2));   // one loser only: a larger stake fits
        Assert.Throws<ArgumentOutOfRangeException>(() => LightBombsRules.Prices.MaximumLoss(0, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => LightBombsRules.Prices.MaximumLoss(-1, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => LightBombsRules.Prices.MaximumLoss(1_000, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => LightBombsRules.Prices.MaximumLoss(1_000, 5));
    }

    // Whether the ranks of a hand alone make it one of the "other rounds" instant wins of the sheet (the four twos, six
    // pairs, five pair-straights, the dragon straight). Cards played from a hand never undo one of these, so the cards of
    // a loser cannot show one in a round where they are in force. (One colour is not of this kind and is left out: the
    // bound holds without it.)
    private static bool IsAnOtherRoundsInstantWinByItsRanks(CardSet hand)
    {
        var pairs = hand.CountOfRank(Card.TwoRank) / 2;
        var ranksHeld = 0;
        var pairRun = 0;
        var longestPairRun = 0;
        for (var rank = Card.LowestRank; rank <= Card.AceRank; rank++)
        {
            var count = hand.CountOfRank(rank);
            pairs += count / 2;
            ranksHeld += count > 0 ? 1 : 0;
            pairRun = count >= 2 ? pairRun + 1 : 0;
            longestPairRun = Math.Max(longestPairRun, pairRun);
        }

        return hand.CountOfRank(Card.TwoRank) == 4 || pairs >= 6 || longestPairRun >= 5 || ranksHeld == Ranks3ToA;
    }
}
