using System.Collections.Immutable;
using Platform.Core.Ledger;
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

    // How many (shape, family of things chopped out of it) and (shape, card taken out of it) pairs there are: a walk
    // that skips some of them does not pass. Both are also counted without walking (FamiliesByCounting,
    // CardsTakenOutByCounting).
    private const long FamiliesInEveryShape = 49_149_194;
    private const long CardsTakenOutOfEveryShape = 90_376_636;

    private const int Ranks3ToA = Card.AceRank - Card.LowestRank + 1;
    private const int MostTwosOfAColour = 2;

    private static readonly string[] RedTwos = ["2h", "2d"];
    private static readonly string[] BlackTwos = ["2c", "2s"];

    // The two ways a round that was played can end: the winner out on the 3♠ alone, or not.
    private static readonly bool[] Endings = [false, true];

    private static readonly Combination ThreeOfSpadesAlone = Combo("3s");
    private static readonly Combination AnotherCardAlone = Combo("3c");

    // For each rank from 3 to A, its 0 to 4 highest cards.
    private static readonly CardSet[][] HighestCards =
    [
        .. Enumerable.Range(Card.LowestRank, Ranks3ToA).Select(rank => Enumerable.Range(0, Card.SuitCount + 1)
            .Select(count => CardSet.Of([.. Enum.GetValues<Suit>().Reverse().Take(count).Select(suit => Card.Of(rank, suit))]))
            .ToArray()),
    ];

    private static readonly CardSet RedTwoCards = Cards(string.Join(' ', RedTwos));
    private static readonly CardSet BlackTwoCards = Cards(string.Join(' ', BlackTwos));

    // The twos of a shape, by how many it holds of each colour: the ones the walk gives it.
    private static readonly CardSet[][] TwosHeld =
    [
        .. Enumerable.Range(0, MostTwosOfAColour + 1).Select(red => Enumerable.Range(0, MostTwosOfAColour + 1)
            .Select(black => CardSet.Of([.. RedTwos.Take(red).Concat(BlackTwos.Take(black)).Select(CardOf)]))
            .ToArray()),
    ];

    // A two alone by its colour, then a pair of twos by its colours.
    private static readonly string[] TwosThatCanBeChopped = ["2h", "2s", "2d 2h", "2s 2h", "2s 2c"];

    // The bombs of the rounds played below: four fours led, four fives on them.
    private static readonly CardSet FourFours = Cards("4s 4c 4d 4h");
    private static readonly CardSet FourFives = Cards("5s 5c 5d 5h");
    private static readonly int[] PairsInARow = [3, 4];

    private static readonly ChoppableShape[] ChoppableShapes = EveryChoppableShape();

    private static readonly Lazy<Survey> EveryShape = new(BillEveryShape);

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
    /// all. Each shape is billed by <see cref="Settlement.Settle"/> twice: the winner out on the 3♠ alone (then the loser
    /// cannot hold the 3♠) or not. None is billed more than the maximum, and one is billed exactly that.
    /// </summary>
    [Fact]
    public void No_hand_is_billed_more_than_the_maximum_however_the_round_ends()
    {
        var survey = EveryShape.Value;

        Assert.Equal(ShapesByCounting(), survey.Shapes);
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
        var bill = Assert.Single(CardCountSettlement.Settle(Outcome(example, threeOfSpadesFinish: true), 1, 0).Losers);

        Assert.Equal(87, EveryShape.Value.MostWithoutAnOtherRoundsInstantWin);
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
        var random = new Random(20261009);
        for (var i = 0; i < 20_000; i++)
        {
            var hand = (i % 2 == 0 ? RandomHands.Loaded(random) : RandomHands.Any(random, random.Next(1, 14))).Except(CardSet.Of(Card.ThreeOfSpades));
            if (hand.IsEmpty)
            {
                continue;
            }

            var reshuffled = hand.Intersect(CardSet.AllOfRank(Card.TwoRank));
            for (var rank = Card.LowestRank; rank <= Card.AceRank; rank++)
            {
                // Never the 3♠: a loser cannot hold it when the winner went out on it.
                var suits = Enum.GetValues<Suit>().Where(suit => rank != Card.LowestRank || suit != Suit.Spades).OrderBy(_ => random.Next());
                reshuffled = reshuffled.Union(CardSet.Of([.. suits.Take(hand.CountOfRank(rank)).Select(suit => Card.Of(rank, suit))]));
            }

            foreach (var threeOfSpadesFinish in Endings)
            {
                var before = Assert.Single(CardCountSettlement.Settle(Outcome(hand, threeOfSpadesFinish), 1, 0).Losers).Cards;
                var after = Assert.Single(CardCountSettlement.Settle(Outcome(reshuffled, threeOfSpadesFinish), 1, 0).Losers).Cards;
                Assert.True(before == after, $"{hand} costs {before}, {reshuffled} costs {after}");
            }
        }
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
        var met = new HashSet<ChoppableShape>();
        var looked = 0;
        var choppable = 0;

        foreach (var cards in UpToFourCards().Concat(PairsFromRanksInARow()))
        {
            looked++;
            if (Combination.Classify(cards) is not { CanBeChopped: true } thing)
            {
                continue;
            }

            choppable++;
            var shape = Assert.Single(ChoppableShapes, s => s.IsShapeOf(cards));
            Assert.True(shape.PriceInCards == LightBombsRules.Prices.ChopPriceInCards(thing), $"{cards} costs {LightBombsRules.Prices.ChopPriceInCards(thing)}, its shape {shape.PriceInCards}");
            met.Add(shape);

            // Held by a loser when the round ends, the same cards are billed their count and this much more.
            var held = CardCountSettlement.Settle(Outcome(cards, threeOfSpadesFinish: false), 1, 0).Seats[1].OwedInCards - cards.Count;
            Assert.True(held == LightBombsRules.Prices.ChopPriceInCards(thing), $"{cards} costs {held} when held and {LightBombsRules.Prices.ChopPriceInCards(thing)} when chopped");
        }

        // 52 + 1,326 + 22,100 + 270,725 sets of up to four cards; 6³ choices on each of 11 runs of three ranks, 6⁴ on each of 10 runs of four.
        Assert.Equal(294_203 + (11 * 216) + (10 * 1_296), looked);
        // 4 twos, 6 pairs of twos, 13 fours of a kind, 10 × 6³ three pair-straights, 9 × 6⁴ four pair-straights.
        Assert.Equal(4 + 6 + 13 + 2_160 + 11_664, choppable);
        Assert.Equal(37, ChoppableShapes.Length);
        Assert.Equal(ChoppableShapes.Length, met.Count);

        IEnumerable<CardSet> UpToFourCards()
        {
            var deck = CardSet.FullDeck.ToArray();
            for (var a = 0; a < deck.Length; a++)
            {
                yield return CardSet.Of(deck[a]);
                for (var b = a + 1; b < deck.Length; b++)
                {
                    yield return CardSet.Of(deck[a], deck[b]);
                    for (var c = b + 1; c < deck.Length; c++)
                    {
                        yield return CardSet.Of(deck[a], deck[b], deck[c]);
                        for (var d = c + 1; d < deck.Length; d++)
                        {
                            yield return CardSet.Of(deck[a], deck[b], deck[c], deck[d]);
                        }
                    }
                }
            }
        }

        // Runs that reach the twos included: the rules must refuse them themselves.
        IEnumerable<CardSet> PairsFromRanksInARow()
        {
            foreach (var pairs in PairsInARow)
            {
                for (var lowest = Card.LowestRank; lowest + pairs - 1 <= Card.TwoRank; lowest++)
                {
                    foreach (var cards in PairsOf(lowest, pairs))
                    {
                        yield return cards;
                    }
                }
            }
        }

        IEnumerable<CardSet> PairsOf(int rank, int ranksLeft)
        {
            if (ranksLeft == 0)
            {
                yield return CardSet.Empty;
                yield break;
            }

            var ofRank = CardSet.AllOfRank(rank).ToArray();
            for (var a = 0; a < ofRank.Length; a++)
            {
                for (var b = a + 1; b < ofRank.Length; b++)
                {
                    foreach (var others in PairsOf(rank + 1, ranksLeft - 1))
                    {
                        yield return others.Union(CardSet.Of(ofRank[a], ofRank[b]));
                    }
                }
            }
        }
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
        var chops = EveryShape.Value.Chops;

        Assert.Null(chops.Counterexample);
        Assert.Equal(FamiliesByCounting(), chops.Families);
        Assert.Equal(FamiliesInEveryShape, chops.Families);
        Assert.Equal(CardsTakenOutByCounting(), chops.Removals);
        Assert.Equal(CardsTakenOutOfEveryShape, chops.Removals);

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
        var chops = EveryShape.Value.Chops;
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
        Assert.Equal(loser.OwedInCards, SettledOwedInCards(loser));
        Assert.Equal(winner.OwedInCards, SettledOwedInCards(winner));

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
        Assert.Equal(expected.Order(StringComparer.Ordinal), FamiliesOf(Cards("2h 2s 4s 4c 4d 4h")).Order(StringComparer.Ordinal));

        // Twelve cards in three ranks: any of the three fours of a kind (7 families), or 33-44-55 once, or twice.
        var families = FamiliesOf(Cards("3s 3c 3d 3h 4s 4c 4d 4h 5s 5c 5d 5h"));
        Assert.Equal(9, families.Count);
        Assert.Contains("3d 3h 4d 4h 5d 5h", families);
        Assert.Contains("3d 3h 4d 4h 5d 5h + 3d 3h 4d 4h 5d 5h", families);
        Assert.Contains("3s 3c 3d 3h + 4s 4c 4d 4h + 5s 5c 5d 5h", families);
        Assert.Equal(families.Count, families.Distinct().Count());

        // Nothing to chop in a hand without twos, fours or pairs in a row.
        Assert.Empty(FamiliesOf(Cards("3s 4c 5d 7h 7s 9c Jd Kh")));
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
                new Chop(ChopperSeat: 1, ChoppedSeat: 0, Combo("2s 2c 2d 2h"), PriceInCards: 28),
                new Chop(ChopperSeat: 0, ChoppedSeat: 3, Combo("6d 6h 7d 7h 8d 8h"), PriceInCards: 6),
                new Chop(ChopperSeat: 2, ChoppedSeat: 0, Combo("5s 5c 5d 5h"), PriceInCards: 10),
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

    // A round that was played: seat 0 won, seat 1 holds the hand.
    private static RoundOutcome Outcome(CardSet hand, bool threeOfSpadesFinish) => new(
        winnerSeat: 0,
        instantWin: null,
        threeOfSpadesFinish ? ThreeOfSpadesAlone : AnotherCardAlone,
        [new SeatHand(0, CardSet.Empty), new SeatHand(1, hand)], LightBombsRules.OtherRounds);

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

    /// <summary>
    /// Bills one hand of every shape, both ways a round can end, and answers how many shapes there are, the largest bill, a
    /// hand that got it, and the largest bill among the hands that are no "other rounds" instant win; and takes out of each
    /// shape every family of things that can be chopped (<see cref="ChopTally"/>). Twelve million hands: spread over the
    /// processors, and walked once for all the tests that need them.
    /// </summary>
    private static Survey BillEveryShape()
    {
        var gate = new object();
        long shapes = 0;
        var most = 0;
        var mostWithoutInstantWin = 0;
        var costliest = CardSet.Empty;

        // What each task finds about chop money, kept by the task's place so that the tasks are put together in one order.
        var chopTallies = new ChopTally[(Card.SuitCount + 1) * (MostTwosOfAColour + 1) * (MostTwosOfAColour + 1)];

        // One task for each number of threes and of red and black twos; the eleven ranks from 4 to A are walked inside.
        var starts =
            from threes in Enumerable.Range(0, Card.SuitCount + 1)
            from redTwos in Enumerable.Range(0, MostTwosOfAColour + 1)
            from blackTwos in Enumerable.Range(0, MostTwosOfAColour + 1)
            select (threes, redTwos, blackTwos);

        // Half the processors: the tests of the other projects run beside this one.
        var half = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };
        Parallel.ForEach(starts, half, start =>
        {
            long localShapes = 0;
            var localMost = 0;
            var localMostWithoutInstantWin = 0;
            var localCostliest = CardSet.Empty;
            var localChops = new ChopTally();
            chopTallies[(((start.threes * (MostTwosOfAColour + 1)) + start.redTwos) * (MostTwosOfAColour + 1)) + start.blackTwos] = localChops;
            var twos = CardSet.Of([.. RedTwos.Take(start.redTwos).Concat(BlackTwos.Take(start.blackTwos)).Select(CardOf)]);

            Walk(Card.LowestRank + 1, HighestOfRank(Card.LowestRank, start.threes).Union(twos));

            lock (gate)
            {
                shapes += localShapes;
                mostWithoutInstantWin = Math.Max(mostWithoutInstantWin, localMostWithoutInstantWin);
                if (localMost > most)
                {
                    (most, costliest) = (localMost, localCostliest);
                }
            }

            void Walk(int rank, CardSet hand)
            {
                if (rank > Card.AceRank)
                {
                    if (hand.IsEmpty)
                    {
                        return;
                    }

                    localShapes++;
                    var instantWin = IsAnOtherRoundsInstantWinByItsRanks(hand);
                    var bill = 0;
                    int? billAfterTheThreeOfSpades = null;
                    foreach (var threeOfSpadesFinish in Endings)
                    {
                        if (threeOfSpadesFinish && hand.Contains(Card.ThreeOfSpades))
                        {
                            continue;
                        }

                        var cards = CardCountSettlement.Settle(Outcome(hand, threeOfSpadesFinish), 1, 0).Losers[0].Cards;
                        localMostWithoutInstantWin = instantWin ? localMostWithoutInstantWin : Math.Max(localMostWithoutInstantWin, cards);
                        if (cards > localMost)
                        {
                            (localMost, localCostliest) = (cards, hand);
                        }

                        if (threeOfSpadesFinish)
                        {
                            billAfterTheThreeOfSpades = cards;
                        }
                        else
                        {
                            bill = cards;
                        }
                    }

                    localChops.Visit(hand, bill, billAfterTheThreeOfSpades);
                    return;
                }

                for (var count = 0; count <= Card.SuitCount && hand.Count + count <= Deal.HandSize; count++)
                {
                    Walk(rank + 1, hand.Union(HighestOfRank(rank, count)));
                }
            }
        });

        var chops = new ChopTally();
        foreach (var tally in chopTallies)
        {
            chops.Add(tally);
        }

        return new Survey(shapes, most, costliest, mostWithoutInstantWin, chops);
    }

    // What a hand costs beyond the count of its cards: its twos, and the bombs it is charged for. The walk checks it
    // against the bill of every shape, both ways a round can end (ChopTally.Visit).
    private static int Penalties(CardSet hand) =>
        (hand.Intersect(RedTwoCards).Count * LightBombsRules.CardsPerHeldRedTwo)
        + (hand.Intersect(BlackTwoCards).Count * LightBombsRules.CardsPerHeldBlackTwo)
        + LightBombsRules.Prices.CardsOf(LightBombsRules.Prices.CostliestBombs(hand));

    // The hand of a shape, as the walk makes it: the highest cards of each rank from 3 to A, and the twos by colour.
    private static CardSet HandOf(ReadOnlySpan<int> cardsOfRank, int redTwos, int blackTwos)
    {
        var hand = TwosHeld[redTwos][blackTwos];
        for (var i = 0; i < cardsOfRank.Length; i++)
        {
            hand = hand.Union(HighestCards[i][cardsOfRank[i]]);
        }

        return hand;
    }

    // The 37 shapes of what can be chopped: a two of either colour, a pair of twos of either colours, the four of a kind
    // of every rank (the twos included), three and four pair-straights from every lowest rank. Each is priced by the
    // rules' own price list, on the cards of an example.
    private static ChoppableShape[] EveryChoppableShape()
    {
        var things = new List<Combination>();
        things.AddRange(TwosThatCanBeChopped.Select(Combo));
        for (var rank = Card.LowestRank; rank <= Card.TwoRank; rank++)
        {
            things.Add(Classified(CardSet.AllOfRank(rank)));
        }

        foreach (var pairs in PairsInARow)
        {
            for (var lowest = Card.LowestRank; lowest + pairs - 1 <= Card.AceRank; lowest++)
            {
                things.Add(Classified(Enumerable.Range(lowest, pairs).Aggregate(CardSet.Empty, (all, rank) => all.Union(HighestOfRank(rank, 2)))));
            }
        }

        return [.. things.Select(thing =>
        {
            var belowTheTwos = thing.Cards.Except(CardSet.AllOfRank(Card.TwoRank));
            var ranks = belowTheTwos.IsEmpty ? 0 : belowTheTwos.HighestRank - belowTheTwos.LowestRank + 1;
            return new ChoppableShape(
                thing,
                FirstRank: belowTheTwos.IsEmpty ? 0 : belowTheTwos.LowestRank - Card.LowestRank,
                Ranks: ranks,
                CardsPerRank: ranks == 0 ? 0 : belowTheTwos.Count / ranks,
                RedTwos: thing.Cards.Intersect(RedTwoCards).Count,
                BlackTwos: thing.Cards.Intersect(BlackTwoCards).Count,
                PriceInCards: LightBombsRules.Prices.ChopPriceInCards(thing));
        })];
    }

    private static Combination Classified(CardSet cards) =>
        Combination.Classify(cards) ?? throw new Xunit.Sdk.XunitException($"{cards} is not a combination.");

    // Every family the search takes out of one hand, each written as its things joined by " + ".
    private static List<string> FamiliesOf(CardSet hand)
    {
        var tally = new ChopTally { Trace = [] };
        var canFollowTheThreeOfSpades = !hand.Contains(Card.ThreeOfSpades);
        tally.Visit(
            hand,
            CardCountSettlement.Settle(Outcome(hand, threeOfSpadesFinish: false), 1, 0).Seats[1].OwedInCards,
            canFollowTheThreeOfSpades ? CardCountSettlement.Settle(Outcome(hand, threeOfSpadesFinish: true), 1, 0).Seats[1].OwedInCards : null);
        Assert.Null(tally.Counterexample);
        Assert.Equal(tally.Trace.Count, tally.Families);
        return tally.Trace;
    }

    // What the rules say a seat of the search owes, on real cards and on an outcome a round can produce. Seat 1 of four
    // is the seat of the search: the cards it holds are the search's; each thing chopped out of its hand takes the highest
    // cards of its ranks that are still free, so the 3♠ is taken last. The three other seats chop in turn - one seat alone
    // would not have had the cards of every bomb - and hold one card each, but the winner.
    private static int SettledOwedInCards(ChoppedSeat seat)
    {
        int[] others = [0, 2, 3];
        var free = CardSet.FullDeck.Except(seat.Left);
        var chops = ImmutableArray.CreateBuilder<Chop>();
        foreach (var shape in seat.Chopped)
        {
            var cards = Highest(free.Intersect(RedTwoCards), shape.RedTwos).Union(Highest(free.Intersect(BlackTwoCards), shape.BlackTwos));
            for (var rank = shape.FirstRank; rank < shape.FirstRank + shape.Ranks; rank++)
            {
                cards = cards.Union(Highest(free.Intersect(CardSet.AllOfRank(Card.LowestRank + rank)), shape.CardsPerRank));
            }

            free = free.Except(cards);
            var thing = Classified(cards);
            chops.Add(new Chop(ChopperSeat: others[chops.Count % others.Length], ChoppedSeat: 1, thing, LightBombsRules.Prices.ChopPriceInCards(thing)));
        }

        // The winner goes out on the 3♠ alone when the search says so (the 3♠ is then still free), on any other card if not.
        var lastCard = CardSet.Of(seat.ThreeOfSpadesFinish ? Card.ThreeOfSpades : free.Highest);
        free = free.Except(lastCard);
        var winner = seat.Left.IsEmpty ? 1 : 0;
        var hands = ImmutableArray.CreateBuilder<SeatHand>();
        for (var other = 0; other <= others[^1]; other++)
        {
            var hand = other == winner ? CardSet.Empty : other == 1 ? seat.Left : CardSet.Of(free.Lowest);
            free = free.Except(hand);
            hands.Add(new SeatHand(other, hand));
        }

        var outcome = new RoundOutcome(winner, instantWin: null, Classified(lastCard), hands.ToImmutable(), LightBombsRules.OtherRounds) { Chops = chops.ToImmutable() };
        Assert.Equal(seat.ThreeOfSpadesFinish, outcome.ThreeOfSpadesFinish);
        return CardCountSettlement.Settle(outcome, 1, 0).Seats[1].OwedInCards;

        static CardSet Highest(CardSet cards, int count) => CardSet.Of([.. cards.Reverse().Take(count)]);
    }

    // Plays a round where one seat leads a bomb on its first turn, another chops it with a bigger bomb and then leads
    // every trick with its strongest card; nobody else ever plays.
    private static RoundOutcome PlayOut(RoundState state, int chopperAndWinner, int chopped, CardSet led, CardSet bomb)
    {
        while (!state.IsFinished)
        {
            var seat = state.TurnSeat!.Value;
            var move =
                seat == chopped && state.OnTable is null ? Move.Play(led)
                : seat == chopperAndWinner && state.OnTable?.Cards == led ? Move.Play(bomb)
                : seat == chopperAndWinner && state.OnTable is null ? Move.Play(CardSet.Of(state.HandOf(seat).Highest))
                : Move.Pass;
            var result = Round.Apply(state, seat, move);
            Assert.True(result.Accepted, $"seat {seat} {move}: {result.Refusal}");
            Assert.Equal(move.Cards == bomb, result.Chop is not null);
            state = result.State;
        }

        return state.Outcome!;
    }

    // The hand's shape needs some cards: the highest suits first, so that the 3♠ is held only with all four threes.
    private static CardSet HighestOfRank(int rank, int count) => HighestCards[rank - Card.LowestRank][count];

    // How many shapes there are, counted without walking them: the ways to hold k cards over twelve ranks of four cards
    // (the coefficients of (1 + x + x² + x³ + x⁴)^12), times the twos that still fit.
    private static long ShapesByCounting()
    {
        var ways = WaysToHold(Ranks3ToA);
        long shapes = 0;
        for (var redTwos = 0; redTwos <= MostTwosOfAColour; redTwos++)
        {
            for (var blackTwos = 0; blackTwos <= MostTwosOfAColour; blackTwos++)
            {
                for (var others = 0; others + redTwos + blackTwos <= Deal.HandSize; others++)
                {
                    shapes += others + redTwos + blackTwos == 0 ? 0 : ways[others];
                }
            }
        }

        return shapes;
    }

    // The ways to hold k cards over so many ranks of four cards, for every k: the coefficients of (1 + x + x² + x³ + x⁴)^ranks.
    private static long[] WaysToHold(int ranks)
    {
        long[] ways = [1];
        for (var rank = 0; rank < ranks; rank++)
        {
            var next = new long[ways.Length + Card.SuitCount];
            for (var cards = 0; cards < ways.Length; cards++)
            {
                for (var more = 0; more <= Card.SuitCount; more++)
                {
                    next[cards + more] += ways[cards];
                }
            }

            ways = next;
        }

        return ways;
    }

    // How many (shape, card taken out of it) pairs there are, counted without walking: for each of the twelve ranks the
    // shapes that hold a card of it, and for each colour the shapes that hold a two of it.
    private static long CardsTakenOutByCounting()
    {
        var otherRanks = WaysToHold(Ranks3ToA - 1);
        var everyRank = WaysToHold(Ranks3ToA);
        long holdingOneRank = 0;
        long holdingOneColour = 0;
        for (var twosOfTheColour = 0; twosOfTheColour <= MostTwosOfAColour; twosOfTheColour++)
        {
            for (var otherTwos = 0; otherTwos <= MostTwosOfAColour; otherTwos++)
            {
                var twos = twosOfTheColour + otherTwos;
                for (var ofTheRank = 1; ofTheRank <= Card.SuitCount; ofTheRank++)
                {
                    for (var others = 0; ofTheRank + others + twos <= Deal.HandSize; others++)
                    {
                        holdingOneRank += otherRanks[others];
                    }
                }

                for (var others = 0; twosOfTheColour > 0 && others + twos <= Deal.HandSize; others++)
                {
                    holdingOneColour += everyRank[others];
                }
            }
        }

        return (Ranks3ToA * holdingOneRank) + (2 * holdingOneColour);
    }

    // How many (shape, family) pairs there are, counted another way than by taking the families one by one: a family is
    // a family of the shape's twos and a family of its bombs below the twos, chosen apart, and how many of the second
    // there are depends on the cards of a rank only by the pairs they make - none, one, or two (a four of a kind).
    private static long FamiliesByCounting()
    {
        // What can be chopped, written out once more: (lowest rank from the 3, ranks in a row, cards of each rank) below
        // the twos, and (red, black) for the twos - one, a pair, the four.
        (int First, int Ranks, int CardsEach)[] bombs =
        [
            .. Enumerable.Range(0, Ranks3ToA).Select(rank => (rank, 1, 4)),
            .. Enumerable.Range(0, Ranks3ToA - 2).Select(rank => (rank, 3, 2)),
            .. Enumerable.Range(0, Ranks3ToA - 3).Select(rank => (rank, 4, 2)),
        ];
        (int Red, int Black)[] twos = [(1, 0), (0, 1), (2, 0), (1, 1), (0, 2), (2, 2)];

        var bombFamiliesOf = new Dictionary<int, long>();
        var pairCards = new int[Ranks3ToA];
        long pairs = 0;
        for (var red = 0; red <= MostTwosOfAColour; red++)
        {
            for (var black = 0; black <= MostTwosOfAColour; black++)
            {
                Walk(rank: 0, cards: red + black, key: 0, TwoFamilies(red, black, first: 0));
            }
        }

        return pairs;

        // Every shape: the cards of each rank in turn. The key reads the pairs of the ranks so far, in base 3.
        void Walk(int rank, int cards, int key, long twoFamilies)
        {
            if (rank == Ranks3ToA)
            {
                if (cards == 0)
                {
                    return;
                }

                if (!bombFamiliesOf.TryGetValue(key, out var bombFamilies))
                {
                    bombFamilies = BombFamilies(first: 0);
                    bombFamiliesOf[key] = bombFamilies;
                }

                // Every choice of the two, less the one that chops nothing.
                pairs += (twoFamilies * bombFamilies) - 1;
                return;
            }

            for (var count = 0; count <= Card.SuitCount && cards + count <= Deal.HandSize; count++)
            {
                pairCards[rank] = count - (count % 2);
                Walk(rank + 1, cards + count, (key * 3) + (count / 2), twoFamilies);
            }

            pairCards[rank] = 0;
        }

        // The families of bombs that fit in the pairs of the ranks, the empty one included.
        long BombFamilies(int first)
        {
            long families = 1;
            for (var bomb = first; bomb < bombs.Length; bomb++)
            {
                var (firstRank, ranks, cardsEach) = bombs[bomb];
                if (Enumerable.Range(firstRank, ranks).All(rank => pairCards[rank] >= cardsEach))
                {
                    for (var rank = firstRank; rank < firstRank + ranks; rank++)
                    {
                        pairCards[rank] -= cardsEach;
                    }

                    families += BombFamilies(bomb);
                    for (var rank = firstRank; rank < firstRank + ranks; rank++)
                    {
                        pairCards[rank] += cardsEach;
                    }
                }
            }

            return families;
        }

        // The families of twos that fit in so many red and black twos, the empty one included.
        long TwoFamilies(int red, int black, int first)
        {
            long families = 1;
            for (var thing = first; thing < twos.Length; thing++)
            {
                if (twos[thing].Red <= red && twos[thing].Black <= black)
                {
                    families += TwoFamilies(red - twos[thing].Red, black - twos[thing].Black, thing);
                }
            }

            return families;
        }
    }

    private sealed record Survey(long Shapes, int Most, CardSet Costliest, int MostWithoutAnOtherRoundsInstantWin, ChopTally Chops);

    /// <summary>
    /// The penalties of every shape, kept so that the walk looks them up instead of working each one out a dozen times.
    /// The bombs of a hand depend on the cards of a rank only by whether they make no pair (no card, or one), one pair
    /// (two, three) or two pairs and a four of a kind (four): the table has an entry for each such reading of the twelve
    /// ranks that thirteen cards can make, with each number of red and black twos, worked out by the rules on one hand.
    /// Nothing in it is taken on trust: the walk compares the entry of EVERY shape with what the rules say of that very
    /// shape (<see cref="ChopTally.Visit"/>), so the entry looked up for a part of a hand - a shape like any other - is
    /// what the rules say of that part.
    /// </summary>
    private static class PenaltiesOfShapes
    {
        private const int Readings = 3;
        private const int TwoCounts = MostTwosOfAColour + 1;
        private const byte NoShape = byte.MaxValue;

        // The fewest cards of a rank that read as no pair, one pair, two pairs.
        private static readonly int[] FewestCards = [0, 2, 4];
        private static readonly byte[] Entries = Fill();

        public static int Of(ReadOnlySpan<int> cardsOfRank, int redTwos, int blackTwos)
        {
            var reading = 0;
            for (var rank = cardsOfRank.Length - 1; rank >= 0; rank--)
            {
                reading = (reading * Readings) + (cardsOfRank[rank] / 2);
            }

            var entry = Entries[(((reading * TwoCounts) + redTwos) * TwoCounts) + blackTwos];
            return entry != NoShape ? entry : throw new InvalidOperationException("No hand of thirteen cards or fewer reads like this.");
        }

        private static byte[] Fill()
        {
            var readings = 1;
            for (var rank = 0; rank < Ranks3ToA; rank++)
            {
                readings *= Readings;
            }

            var entries = new byte[readings * TwoCounts * TwoCounts];
            Array.Fill(entries, NoShape);
            var cardsOfRank = new int[Ranks3ToA];
            Read(Ranks3ToA - 1, reading: 0, cards: 0);
            return entries;

            void Read(int rank, int reading, int cards)
            {
                if (rank < 0)
                {
                    for (var red = 0; red < TwoCounts; red++)
                    {
                        for (var black = 0; black < TwoCounts; black++)
                        {
                            entries[(((reading * TwoCounts) + red) * TwoCounts) + black] = checked((byte)Penalties(HandOf(cardsOfRank, red, black)));
                        }
                    }

                    return;
                }

                for (var pairs = 0; pairs < Readings && cards + FewestCards[pairs] <= Deal.HandSize; pairs++)
                {
                    cardsOfRank[rank] = FewestCards[pairs];
                    Read(rank - 1, (reading * Readings) + pairs, cards + FewestCards[pairs]);
                }

                cardsOfRank[rank] = 0;
            }
        }
    }

    /// <summary>
    /// One thing that can be chopped, as the search sees it: the cards it takes - so many of each of some ranks in a row
    /// from 3 to A, so many red and black twos - and its price by the rules' own list.
    /// </summary>
    /// <param name="FirstRank">The lowest rank it takes cards of, counted from the 3 (0); meaningless when it takes only twos.</param>
    /// <param name="Ranks">How many ranks in a row below the two it takes cards of; 0 for twos.</param>
    private sealed record ChoppableShape(Combination Example, int FirstRank, int Ranks, int CardsPerRank, int RedTwos, int BlackTwos, int PriceInCards)
    {
        public string Name => Text(Example.Cards);

        public int Cards => Example.Length;

        public bool IsShapeOf(CardSet cards)
        {
            for (var rank = 0; rank < Ranks3ToA; rank++)
            {
                if (cards.CountOfRank(Card.LowestRank + rank) != (rank >= FirstRank && rank < FirstRank + Ranks ? CardsPerRank : 0))
                {
                    return false;
                }
            }

            return cards.Intersect(RedTwoCards).Count == RedTwos && cards.Intersect(BlackTwoCards).Count == BlackTwos;
        }
    }

    /// <summary>A seat of the search: the cards it holds at the end, what was chopped out of its hand, how the round ended, what it owes.</summary>
    private sealed record ChoppedSeat(CardSet Left, ImmutableArray<ChoppableShape> Chopped, bool ThreeOfSpadesFinish, int OwedInCards);

    /// <summary>
    /// What the walk finds about chop money, shape by shape. A shape is the cards a seat holds at the end together with
    /// the cards chopped out of its hand; the tally takes every family of things that can be chopped out of it.
    /// </summary>
    private sealed class ChopTally
    {
        private readonly int[] _cardsOfRank = new int[Ranks3ToA];
        private readonly List<ChoppableShape> _family = [];

        /// <summary>How many (shape, family) pairs were checked for (A).</summary>
        public long Families { get; private set; }

        /// <summary>How many (shape, card taken out) pairs were checked for (M).</summary>
        public long Removals { get; private set; }

        public int MostPenalties { get; private set; }

        public CardSet CostliestToHold { get; private set; }

        /// <summary>The seat that owes most among those that were chopped and did not win.</summary>
        public ChoppedSeat? CostliestLoser { get; private set; }

        /// <summary>The winner that owes most: every card it had left its hand, and at least one was not chopped.</summary>
        public ChoppedSeat? CostliestWinner { get; private set; }

        /// <summary>The first thing found that should not be: a bill that is not count and penalties, or a break of (A) or (M).</summary>
        public string? Counterexample { get; private set; }

        /// <summary>When set, every family taken is written here.</summary>
        public List<string>? Trace { get; init; }

        /// <param name="bill">What the rules bill the hand when the winner did not go out on the 3♠ alone.</param>
        /// <param name="billAfterTheThreeOfSpades">And when it did; null when the hand holds the 3♠ itself.</param>
        public void Visit(CardSet hand, int bill, int? billAfterTheThreeOfSpades)
        {
            var redTwos = hand.Intersect(RedTwoCards).Count;
            var blackTwos = hand.Intersect(BlackTwoCards).Count;
            for (var rank = 0; rank < _cardsOfRank.Length; rank++)
            {
                _cardsOfRank[rank] = hand.CountOfRank(Card.LowestRank + rank);
            }

            // A bill is the count of the cards - once, or twice - and their penalties: the search may reason on the parts.
            var penalties = Penalties(hand);
            var count = hand.Count == Deal.HandSize ? LightBombsRules.NeverPlayedCards : hand.Count;
            if (bill != count + penalties || (billAfterTheThreeOfSpades is { } doubled && doubled != count + count + penalties))
            {
                Counterexample ??= $"{hand} is billed {bill} (and {billAfterTheThreeOfSpades} after the 3♠): not {count} for its cards and {penalties} of penalties";
            }

            // From here on the penalties of a shape are looked up: the table must say what the rules say, of this shape as
            // of every other.
            if (PenaltiesOfShapes.Of(_cardsOfRank, redTwos, blackTwos) != penalties)
            {
                Counterexample ??= $"{hand} costs {penalties} in penalties, and the table says {PenaltiesOfShapes.Of(_cardsOfRank, redTwos, blackTwos)}";
            }

            if (penalties > MostPenalties)
            {
                (MostPenalties, CostliestToHold) = (penalties, hand);
            }

            // (M) One card fewer never costs more in penalties.
            for (var rank = 0; rank < _cardsOfRank.Length; rank++)
            {
                if (_cardsOfRank[rank] > 0)
                {
                    _cardsOfRank[rank]--;
                    TakeOneCard(hand, penalties, redTwos, blackTwos);
                    _cardsOfRank[rank]++;
                }
            }

            if (redTwos > 0)
            {
                TakeOneCard(hand, penalties, redTwos - 1, blackTwos);
            }

            if (blackTwos > 0)
            {
                TakeOneCard(hand, penalties, redTwos, blackTwos - 1);
            }

            // (A) Every family of things chopped out of it, and what its seat then owes.
            TakeFamilies(hand, penalties, redTwos, blackTwos, hand.Count, firstShape: 0, priceSoFar: 0, canFollowTheThreeOfSpades: billAfterTheThreeOfSpades is not null);
        }

        /// <summary>Puts another task's findings after this one's: the first of two equal maxima stays.</summary>
        public void Add(ChopTally other)
        {
            Families += other.Families;
            Removals += other.Removals;
            Counterexample ??= other.Counterexample;
            if (other.MostPenalties > MostPenalties)
            {
                (MostPenalties, CostliestToHold) = (other.MostPenalties, other.CostliestToHold);
            }

            CostliestLoser = other.CostliestLoser is { } loser && loser.OwedInCards > (CostliestLoser?.OwedInCards ?? 0) ? loser : CostliestLoser;
            CostliestWinner = other.CostliestWinner is { } winner && winner.OwedInCards > (CostliestWinner?.OwedInCards ?? 0) ? winner : CostliestWinner;
        }

        private void TakeOneCard(CardSet hand, int penalties, int redTwos, int blackTwos)
        {
            Removals++;
            var penaltiesOfTheRest = PenaltiesOfShapes.Of(_cardsOfRank, redTwos, blackTwos);
            if (penaltiesOfTheRest > penalties)
            {
                Counterexample ??= $"{HandOf(_cardsOfRank, redTwos, blackTwos)} costs {penaltiesOfTheRest} in penalties, more than {hand} with one card more ({penalties})";
            }
        }

        // Every family once: its things are taken in the order of the shapes, the same shape again as long as it fits.
        private void TakeFamilies(
            CardSet hand, int penalties, int redTwos, int blackTwos, int cards, int firstShape, int priceSoFar, bool canFollowTheThreeOfSpades)
        {
            for (var index = firstShape; index < ChoppableShapes.Length; index++)
            {
                var thing = ChoppableShapes[index];
                if (thing.RedTwos > redTwos || thing.BlackTwos > blackTwos || !Take(thing))
                {
                    continue;
                }

                _family.Add(thing);
                Families++;
                Trace?.Add(string.Join(" + ", _family.Select(member => member.Name)));

                var redLeft = redTwos - thing.RedTwos;
                var blackLeft = blackTwos - thing.BlackTwos;
                var cardsLeft = cards - thing.Cards;
                var penaltiesLeft = PenaltiesOfShapes.Of(_cardsOfRank, redLeft, blackLeft);
                var price = priceSoFar + thing.PriceInCards;
                if (penaltiesLeft + price > penalties)
                {
                    Counterexample ??= $"{hand}: {string.Join(" + ", _family.Select(member => member.Name))} chopped costs {price} and what is left costs "
                        + $"{penaltiesLeft} in penalties, more than the {penalties} of the whole";
                }

                Owe(hand, redLeft, blackLeft, cardsLeft, penaltiesLeft, price, canFollowTheThreeOfSpades);
                TakeFamilies(hand, penalties, redLeft, blackLeft, cardsLeft, index, price, canFollowTheThreeOfSpades);

                _family.RemoveAt(_family.Count - 1);
                PutBack(thing);
            }
        }

        // What the seat owes: the cards it is left with, once or twice, their penalties, and its chops.
        private void Owe(CardSet hand, int redLeft, int blackLeft, int cardsLeft, int penaltiesLeft, int price, bool canFollowTheThreeOfSpades)
        {
            if (cardsLeft == 0)
            {
                // Nothing left: it went out, it is the winner, and it owes its chops alone. The play it went out with was
                // not chopped - nothing is played after it - so the things chopped are twelve cards at most.
                if (hand.Count < Deal.HandSize && price > (CostliestWinner?.OwedInCards ?? 0))
                {
                    CostliestWinner = new ChoppedSeat(CardSet.Empty, [.. _family], ThreeOfSpadesFinish: false, price);
                }

                return;
            }

            // A loser, and the worse of the two endings it can meet: counted twice when it never held the 3♠.
            var owed = (cardsLeft * (canFollowTheThreeOfSpades ? 2 : 1)) + penaltiesLeft + price;
            if (owed > (CostliestLoser?.OwedInCards ?? 0))
            {
                CostliestLoser = new ChoppedSeat(HandOf(_cardsOfRank, redLeft, blackLeft), [.. _family], canFollowTheThreeOfSpades, owed);
            }
        }

        // Takes the thing's cards below the twos out of the counts, or leaves them and answers false when they are not all there.
        private bool Take(ChoppableShape thing)
        {
            for (var rank = thing.FirstRank; rank < thing.FirstRank + thing.Ranks; rank++)
            {
                if (_cardsOfRank[rank] < thing.CardsPerRank)
                {
                    return false;
                }
            }

            for (var rank = thing.FirstRank; rank < thing.FirstRank + thing.Ranks; rank++)
            {
                _cardsOfRank[rank] -= thing.CardsPerRank;
            }

            return true;
        }

        private void PutBack(ChoppableShape thing)
        {
            for (var rank = thing.FirstRank; rank < thing.FirstRank + thing.Ranks; rank++)
            {
                _cardsOfRank[rank] += thing.CardsPerRank;
            }
        }
    }
}
