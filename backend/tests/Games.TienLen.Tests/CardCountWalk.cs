using System.Collections.Immutable;
using static Games.TienLen.Tests.TestCards;

namespace Games.TienLen.Tests;

/// <summary>
/// The exhaustive walk the maximum-loss proofs of the card-count variants stand on, run on ONE variant's rules: every
/// hand there is by its shape — how many cards of each rank from 3 to A, how many red and black twos, 12,737,207 shapes —
/// billed by the settlement both ways a round can end, and every family of things that can be chopped taken out of each
/// (<see cref="ChopTally"/>). The counts do not depend on the prices; what is found does. Each variant's tests state what
/// it must find (MaximumLossTests for LightBombs, HeavyBombsMaximumLossTests for HeavyBombs).
/// </summary>
internal sealed class CardCountWalk
{
    /// <summary>How many (shape, family of things chopped out of it) pairs there are: a walk that skips some does not pass.</summary>
    public const long FamiliesInEveryShape = 49_149_194;

    /// <summary>How many (shape, card taken out of it) pairs there are.</summary>
    public const long CardsTakenOutOfEveryShape = 90_376_636;

    /// <summary>How many shapes there are.</summary>
    public const long Shapes = 12_737_207;

    public const int Ranks3ToA = Card.AceRank - Card.LowestRank + 1;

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

    private static readonly int[] PairsInARow = [3, 4];

    private readonly Func<CardSet, bool> _isAnInstantWinByItsRanks;
    private readonly Lazy<Survey> _survey;
    private readonly Lazy<PenaltiesOfShapes> _penaltiesOfShapes;

    /// <param name="rules">The variant: the prices the walk bills by; a round of the walk is settled under these rules.</param>
    /// <param name="isAnInstantWinByItsRanks">
    /// Whether the ranks of a hand alone make it an instant win of the variant's list: such a hand is dealt as a win, never
    /// lost, and <see cref="Survey.MostWithoutAnInstantWin"/> leaves it out. A kind that rests on suits may be left out of
    /// it: the number found is then a bound from above.
    /// </param>
    public CardCountWalk(TienLenRules rules, Func<CardSet, bool> isAnInstantWinByItsRanks)
    {
        Rules = rules;
        _isAnInstantWinByItsRanks = isAnInstantWinByItsRanks;
        ChoppableShapes = EveryChoppableShape();
        _survey = new(BillEveryShape);
        _penaltiesOfShapes = new(() => new PenaltiesOfShapes(this));
    }

    public TienLenRules Rules { get; }

    public CardCountPrices Prices => (CardCountPrices)Rules.Prices;

    /// <summary>The 37 shapes of what can be chopped, each at the variant's price.</summary>
    public ChoppableShape[] ChoppableShapes { get; }

    /// <summary>The walk over every shape: twelve million hands, walked once for all the tests that need them.</summary>
    public Survey EveryShapeBilled => _survey.Value;

    /// <summary>
    /// What makes the exhaustive proof exhaustive: move every card below the twos to another suit of its rank, keep the
    /// twos, and the bill is the same. Twenty thousand random hands, each reshuffled rank by rank.
    /// </summary>
    public void AssertABillDependsOnTheShapeAlone(int seed)
    {
        var random = new Random(seed);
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
    /// What the search calls "a thing that can be chopped" is everything the rules can ever record as chopped, at the
    /// variant's price: every set of one to four cards, and every choice of two cards from each of three or four ranks in a
    /// row, classified by the rules; each one that can be chopped has exactly one of the 37 shapes and costs what that
    /// shape costs; and each costs, chopped, exactly what the rules bill a seat that still HOLDS those very cards at the
    /// end, beyond their count: "giá chặt = giá thối của đúng những lá đó".
    /// </summary>
    public void AssertEverythingChoppableCostsItsShape()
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
            Assert.True(shape.PriceInUnits == Prices.ChopPriceInUnits(thing), $"{cards} costs {Prices.ChopPriceInUnits(thing)}, its shape {shape.PriceInUnits}");
            met.Add(shape);

            // Held by a loser when the round ends, the same cards are billed their count and this much more.
            var held = CardCountSettlement.Settle(Outcome(cards, threeOfSpadesFinish: false), 1, 0).Seats[1].OwedInUnits - cards.Count;
            Assert.True(held == Prices.ChopPriceInUnits(thing), $"{cards} costs {held} when held and {Prices.ChopPriceInUnits(thing)} when chopped");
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

    /// <summary>A round that was played under the walk's rules: seat 0 won, seat 1 holds the hand.</summary>
    public RoundOutcome Outcome(CardSet hand, bool threeOfSpadesFinish) => new(
        winnerSeat: 0,
        instantWin: null,
        threeOfSpadesFinish ? ThreeOfSpadesAlone : AnotherCardAlone,
        [new SeatHand(0, CardSet.Empty), new SeatHand(1, hand)], Rules);

    /// <summary>
    /// Bills one hand of every shape, both ways a round can end, and answers how many shapes there are, the largest bill, a
    /// hand that got it, and the largest bill among the hands that are no instant win by their ranks; and takes out of each
    /// shape every family of things that can be chopped (<see cref="ChopTally"/>). Twelve million hands: spread over the
    /// processors, and walked once for all the tests that need them.
    /// </summary>
    private Survey BillEveryShape()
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
            var localChops = new ChopTally(this);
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
                    var instantWin = _isAnInstantWinByItsRanks(hand);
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

        var chops = new ChopTally(this);
        foreach (var tally in chopTallies)
        {
            chops.Add(tally);
        }

        return new Survey(shapes, most, costliest, mostWithoutInstantWin, chops);
    }

    /// <summary>
    /// What a hand costs beyond the count of its cards: its twos, and the bombs it is charged for. The walk checks it
    /// against the bill of every shape, both ways a round can end (ChopTally.Visit).
    /// </summary>
    public int Penalties(CardSet hand) =>
        (hand.Intersect(RedTwoCards).Count * Prices.RedTwo)
        + (hand.Intersect(BlackTwoCards).Count * Prices.BlackTwo)
        + Prices.UnitsOf(Prices.CostliestBombs(hand));

    // The hand of a shape, as the walk makes it: the highest cards of each rank from 3 to A, and the twos by colour.
    public static CardSet HandOf(ReadOnlySpan<int> cardsOfRank, int redTwos, int blackTwos)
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
    private ChoppableShape[] EveryChoppableShape()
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
                PriceInUnits: Prices.ChopPriceInUnits(thing));
        })];
    }

    public static Combination Classified(CardSet cards) =>
        Combination.Classify(cards) ?? throw new Xunit.Sdk.XunitException($"{cards} is not a combination.");

    /// <summary>Every family the search takes out of one hand, each written as its things joined by " + ".</summary>
    public List<string> FamiliesOf(CardSet hand)
    {
        var tally = new ChopTally(this) { Trace = [] };
        var canFollowTheThreeOfSpades = !hand.Contains(Card.ThreeOfSpades);
        tally.Visit(
            hand,
            CardCountSettlement.Settle(Outcome(hand, threeOfSpadesFinish: false), 1, 0).Seats[1].OwedInUnits,
            canFollowTheThreeOfSpades ? CardCountSettlement.Settle(Outcome(hand, threeOfSpadesFinish: true), 1, 0).Seats[1].OwedInUnits : null);
        Assert.Null(tally.Counterexample);
        Assert.Equal(tally.Trace.Count, tally.Families);
        return tally.Trace;
    }

    /// <summary>
    /// What the rules say a seat of the search owes, on real cards and on an outcome a round can produce. Seat 1 of four
    /// is the seat of the search: the cards it holds are the search's; each thing chopped out of its hand takes the highest
    /// cards of its ranks that are still free, so the 3♠ is taken last. The three other seats chop in turn - one seat alone
    /// would not have had the cards of every bomb - and hold one card each, but the winner.
    /// </summary>
    public int SettledOwedInUnits(ChoppedSeat seat)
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
            chops.Add(new Chop(ChopperSeat: others[chops.Count % others.Length], ChoppedSeat: 1, thing, Prices.ChopPriceInUnits(thing)));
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

        var outcome = new RoundOutcome(winner, instantWin: null, Classified(lastCard), hands.ToImmutable(), Rules) { Chops = chops.ToImmutable() };
        Assert.Equal(seat.ThreeOfSpadesFinish, outcome.ThreeOfSpadesFinish);
        return CardCountSettlement.Settle(outcome, 1, 0).Seats[1].OwedInUnits;

        static CardSet Highest(CardSet cards, int count) => CardSet.Of([.. cards.Reverse().Take(count)]);
    }

    /// <summary>
    /// Plays a round where one seat leads a bomb on its first turn, another chops it with a bigger bomb and then leads
    /// every trick with its strongest card; nobody else ever plays.
    /// </summary>
    public static RoundOutcome PlayOut(RoundState state, int chopperAndWinner, int chopped, CardSet led, CardSet bomb)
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

    /// <summary>The hand's shape needs some cards: the highest suits first, so that the 3♠ is held only with all four threes.</summary>
    public static CardSet HighestOfRank(int rank, int count) => HighestCards[rank - Card.LowestRank][count];

    /// <summary>
    /// How many shapes there are, counted without walking them: the ways to hold k cards over twelve ranks of four cards
    /// (the coefficients of (1 + x + x² + x³ + x⁴)^12), times the twos that still fit.
    /// </summary>
    public static long ShapesByCounting()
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

    /// <summary>
    /// How many (shape, card taken out of it) pairs there are, counted without walking: for each of the twelve ranks the
    /// shapes that hold a card of it, and for each colour the shapes that hold a two of it.
    /// </summary>
    public static long CardsTakenOutByCounting()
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

    /// <summary>
    /// How many (shape, family) pairs there are, counted another way than by taking the families one by one: a family is
    /// a family of the shape's twos and a family of its bombs below the twos, chosen apart, and how many of the second
    /// there are depends on the cards of a rank only by the pairs they make - none, one, or two (a four of a kind).
    /// </summary>
    public static long FamiliesByCounting()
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

    public sealed record Survey(long Shapes, int Most, CardSet Costliest, int MostWithoutAnInstantWin, ChopTally Chops);

    /// <summary>
    /// The penalties of every shape, kept so that the walk looks them up instead of working each one out a dozen times.
    /// The bombs of a hand depend on the cards of a rank only by whether they make no pair (no card, or one), one pair
    /// (two, three) or two pairs and a four of a kind (four): the table has an entry for each such reading of the twelve
    /// ranks that thirteen cards can make, with each number of red and black twos, worked out by the rules on one hand.
    /// Nothing in it is taken on trust: the walk compares the entry of EVERY shape with what the rules say of that very
    /// shape (<see cref="ChopTally.Visit"/>), so the entry looked up for a part of a hand - a shape like any other - is
    /// what the rules say of that part.
    /// </summary>
    private sealed class PenaltiesOfShapes
    {
        private const int Readings = 3;
        private const int TwoCounts = MostTwosOfAColour + 1;
        private const byte NoShape = byte.MaxValue;

        // The fewest cards of a rank that read as no pair, one pair, two pairs.
        private static readonly int[] FewestCards = [0, 2, 4];
        private readonly byte[] _entries;

        public PenaltiesOfShapes(CardCountWalk walk) => _entries = Fill(walk);

        public int Of(ReadOnlySpan<int> cardsOfRank, int redTwos, int blackTwos)
        {
            var reading = 0;
            for (var rank = cardsOfRank.Length - 1; rank >= 0; rank--)
            {
                reading = (reading * Readings) + (cardsOfRank[rank] / 2);
            }

            var entry = _entries[(((reading * TwoCounts) + redTwos) * TwoCounts) + blackTwos];
            return entry != NoShape ? entry : throw new InvalidOperationException("No hand of thirteen cards or fewer reads like this.");
        }

        private static byte[] Fill(CardCountWalk walk)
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
                            entries[(((reading * TwoCounts) + red) * TwoCounts) + black] = checked((byte)walk.Penalties(HandOf(cardsOfRank, red, black)));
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
    public sealed record ChoppableShape(Combination Example, int FirstRank, int Ranks, int CardsPerRank, int RedTwos, int BlackTwos, int PriceInUnits)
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
    public sealed record ChoppedSeat(CardSet Left, ImmutableArray<ChoppableShape> Chopped, bool ThreeOfSpadesFinish, int OwedInUnits);

    /// <summary>
    /// What the walk finds about chop money, shape by shape. A shape is the cards a seat holds at the end together with
    /// the cards chopped out of its hand; the tally takes every family of things that can be chopped out of it.
    /// </summary>
    public sealed class ChopTally
    {
        private readonly int[] _cardsOfRank = new int[Ranks3ToA];
        private readonly List<ChoppableShape> _family = [];
        private readonly CardCountWalk _walk;
        private readonly PenaltiesOfShapes _penaltiesOfShapes;

        public ChopTally(CardCountWalk walk)
        {
            _walk = walk;
            _penaltiesOfShapes = walk._penaltiesOfShapes.Value;
        }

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
            var penalties = _walk.Penalties(hand);
            var count = hand.Count == Deal.HandSize ? _walk.Prices.NeverPlayed : hand.Count;
            if (bill != count + penalties || (billAfterTheThreeOfSpades is { } doubled && doubled != count + count + penalties))
            {
                Counterexample ??= $"{hand} is billed {bill} (and {billAfterTheThreeOfSpades} after the 3♠): not {count} for its cards and {penalties} of penalties";
            }

            // From here on the penalties of a shape are looked up: the table must say what the rules say, of this shape as
            // of every other.
            if (_penaltiesOfShapes.Of(_cardsOfRank, redTwos, blackTwos) != penalties)
            {
                Counterexample ??= $"{hand} costs {penalties} in penalties, and the table says {_penaltiesOfShapes.Of(_cardsOfRank, redTwos, blackTwos)}";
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

            CostliestLoser = other.CostliestLoser is { } loser && loser.OwedInUnits > (CostliestLoser?.OwedInUnits ?? 0) ? loser : CostliestLoser;
            CostliestWinner = other.CostliestWinner is { } winner && winner.OwedInUnits > (CostliestWinner?.OwedInUnits ?? 0) ? winner : CostliestWinner;
        }

        private void TakeOneCard(CardSet hand, int penalties, int redTwos, int blackTwos)
        {
            Removals++;
            var penaltiesOfTheRest = _penaltiesOfShapes.Of(_cardsOfRank, redTwos, blackTwos);
            if (penaltiesOfTheRest > penalties)
            {
                Counterexample ??= $"{HandOf(_cardsOfRank, redTwos, blackTwos)} costs {penaltiesOfTheRest} in penalties, more than {hand} with one card more ({penalties})";
            }
        }

        // Every family once: its things are taken in the order of the shapes, the same shape again as long as it fits.
        private void TakeFamilies(
            CardSet hand, int penalties, int redTwos, int blackTwos, int cards, int firstShape, int priceSoFar, bool canFollowTheThreeOfSpades)
        {
            for (var index = firstShape; index < _walk.ChoppableShapes.Length; index++)
            {
                var thing = _walk.ChoppableShapes[index];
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
                var penaltiesLeft = _penaltiesOfShapes.Of(_cardsOfRank, redLeft, blackLeft);
                var price = priceSoFar + thing.PriceInUnits;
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
                if (hand.Count < Deal.HandSize && price > (CostliestWinner?.OwedInUnits ?? 0))
                {
                    CostliestWinner = new ChoppedSeat(CardSet.Empty, [.. _family], ThreeOfSpadesFinish: false, price);
                }

                return;
            }

            // A loser, and the worse of the two endings it can meet: counted twice when it never held the 3♠.
            var owed = (cardsLeft * (canFollowTheThreeOfSpades ? 2 : 1)) + penaltiesLeft + price;
            if (owed > (CostliestLoser?.OwedInUnits ?? 0))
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
