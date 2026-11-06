using static Games.XiDach.Tests.Cards;

namespace Games.XiDach.Tests;

/// <summary>
/// The admin's levers on the dealer's cards (docs/THIET-KE-XI-HOANG-GIA.md §18, the owner's Q22): the target a set result names, the ways
/// the dealer's turn can go, the weighing of two first cards at the deal, the draws for a set result, and auto-lose — each checked against a
/// brute force that walks every concrete card, never the ranks the levers walk.
/// </summary>
public sealed class LeversTests
{
    private static readonly HandKey Long = new(1, 0);

    private static readonly IReadOnlyList<DealerTarget> Plain =
    [
        .. Enumerable.Range(DealerTarget.LeastPoints, DealerTarget.MostPoints - DealerTarget.LeastPoints + 1)
            .SelectMany(points => new[] { DealerTarget.Of(HandKind.Point, points, false), DealerTarget.Of(HandKind.Point, points, true) }),
        DealerTarget.Of(HandKind.Busted, null, false),
        DealerTarget.Of(HandKind.Busted, null, true),
        DealerTarget.Of(HandKind.FiveCards, null, false),
        DealerTarget.Of(HandKind.FiveCards, null, true),
    ];

    // ---------------------------------------------------------------------------------------------------------------------
    // The target
    // ---------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(HandKind.Point, 15, false)]
    [InlineData(HandKind.Point, 21, true)]
    [InlineData(HandKind.Busted, null, true)]
    [InlineData(HandKind.FiveCards, null, false)]
    [InlineData(HandKind.Blackjack, null, false)]
    [InlineData(HandKind.DoubleAces, null, true)]
    public void A_target_is_one_the_rules_allow(HandKind kind, int? points, bool pair)
    {
        var target = DealerTarget.Of(kind, points, pair);
        Assert.Equal((kind, points, pair), (target.Kind, target.Points, target.Pair));
    }

    [Theory]
    [InlineData(HandKind.Point, 14, false)]
    [InlineData(HandKind.Point, 22, false)]
    [InlineData(HandKind.Point, null, false)]
    [InlineData(HandKind.Busted, 22, false)]
    [InlineData(HandKind.FiveCards, 20, false)]
    [InlineData(HandKind.OverPoint, null, false)]
    [InlineData(HandKind.Blackjack, null, true)]
    [InlineData(HandKind.DoubleAces, null, false)]
    public void A_target_the_rules_do_not_allow_is_refused(HandKind kind, int? points, bool pair) =>
        Assert.Throws<ArgumentException>(() => DealerTarget.Of(kind, points, pair));

    [Fact]
    public void A_target_is_met_by_the_dealer_s_whole_hand_and_its_first_two_cards()
    {
        Assert.True(DealerTarget.Of(HandKind.Point, 21, false).IsMetBy(H("5C", "6C", "KC")));
        Assert.False(DealerTarget.Of(HandKind.Point, 21, true).IsMetBy(H("5C", "6C", "KC")));
        Assert.True(DealerTarget.Of(HandKind.Point, 20, true).IsMetBy(H("KC", "KR")));
        Assert.False(DealerTarget.Of(HandKind.Point, 20, true).IsMetBy(H("KC", "QR")));
        Assert.True(DealerTarget.Of(HandKind.Busted, null, true).IsMetBy(H("7C", "7R", "KC")));
        Assert.True(DealerTarget.Of(HandKind.FiveCards, null, false).IsMetBy(H("2C", "3C", "2H", "3H", "4H")));
        Assert.False(DealerTarget.Of(HandKind.Point, 21, false).IsMetBy(H("2C", "3C", "2H", "4H", "KH"))); // 21 in five cards is a Ngũ Linh
        Assert.True(DealerTarget.Of(HandKind.DoubleAces, null, true).IsMetBy(H("AC", "AH")));
        Assert.True(DealerTarget.Of(HandKind.Blackjack, null, false).IsMetBy(H("AC", "JH")));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The ways the dealer's turn can go
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_ways_by_rank_weigh_exactly_what_every_concrete_card_sequence_weighs_and_add_up_to_the_denominator()
    {
        var random = new SeededRandom(422_18);
        for (var trial = 0; trial < 40; trial++)
        {
            var table = SmallTable(random);
            var turns = DealerTurns.All(table.FirstTwo, table.Open, table.Out);
            var cardsLeft = Card.Count - table.Out.Count;
            Assert.Equal(DealerTurns.Denominator(cardsLeft), turns.Sum(t => t.Weight));

            // Every concrete sequence of a turn weighs the same; a turn's weight is how many there are, times the factor of its length.
            var brute = BruteForce(table.FirstTwo, table.Open, table.Out);
            var byRanks = brute.GroupBy(s => string.Join(',', s.Draws.Select(c => c.Rank))).ToDictionary(g => g.Key, g => g.Sum(s => s.Weight));
            Assert.Equal(byRanks.Count, turns.Count);
            foreach (var turn in turns)
            {
                Assert.Equal(byRanks[string.Join(',', turn.Ranks)], turn.Weight);
            }
        }
    }

    [Fact]
    public void The_rank_model_weighs_every_target_from_every_two_ranks_as_the_dealer_s_own_plan_does()
    {
        var checkedTargets = 0;
        foreach (var outCards in new[] { Array.Empty<Card>(), H("KC", "KR", "KH", "QC", "5B", "5H", "AC", "2B", "9R", "9C") })
        {
            for (var first = 1; first <= Card.RanksPerSuit; first++)
            {
                for (var second = first; second <= Card.RanksPerSuit; second++)
                {
                    var deck = ByRank(outCards);
                    if (deck[first].Count == 0 || deck[second].Count < (first == second ? 2 : 1))
                    {
                        continue;
                    }

                    IReadOnlyList<Card> two = [deck[first][0], deck[second][first == second ? 1 : 0]];
                    if (Hand.Of(two).IsNatural)
                    {
                        continue;
                    }

                    var counts = ByRank([.. outCards, .. two]).Select(cards => cards.Count).ToArray();
                    foreach (var facing in new[] { DealerFacing.LongHands, DealerFacing.ShortHands })
                    {
                        var turns = DealerTurns.All(two, [new OpenHand(Long, facing == DealerFacing.LongHands ? 3 : 2)], outCards);
                        foreach (var target in Plain.Where(t => t.Pair == (first == second)))
                        {
                            Assert.Equal(
                                turns.Where(t => target.IsMetBy(t.Plan.DealerCards)).Sum(t => t.Weight),
                                DealerOdds.Weight(target, first, second, counts, facing));
                            checkedTargets++;
                        }
                    }
                }
            }
        }

        // 86 two-rank starts without a natural, half the targets each (the pair is the ranks'), both ways, two decks: it saw them all.
        Assert.True(checkedTargets > 2_500, $"{checkedTargets} targets weighed");
    }

    [Fact]
    public void A_turn_picked_by_weight_comes_as_often_as_fair_draws_would_bring_it()
    {
        var turns = DealerTurns.All(H("5C", "6C"), [new OpenHand(Long, 3)], H("5C", "6C"));
        var target = DealerTarget.Of(HandKind.Point, 21, false);
        var reaching = turns.Where(t => target.IsMetBy(t.Plan.DealerCards)).ToList();
        var random = new SeededRandom(7);
        var oneCard = 0;
        const int Picks = 20_000;
        for (var pick = 0; pick < Picks; pick++)
        {
            if (DealerTurns.Pick(reaching, random).Ranks.Count == 1)
            {
                oneCard++;
            }
        }

        var expected = (double)reaching.Where(t => t.Ranks.Count == 1).Sum(t => t.Weight) / reaching.Sum(t => t.Weight);
        Assert.InRange((double)oneCard / Picks, expected - 0.02, expected + 0.02);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The deal: the dealer's two first cards
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_natural_is_dealt_as_it_is_from_the_cards_left_and_none_when_the_deck_lacks_them()
    {
        var random = new SeededRandom(1);
        var aces = DealerTarget.Of(HandKind.DoubleAces, null, true);
        var blackjack = DealerTarget.Of(HandKind.Blackjack, null, false);
        for (var trial = 0; trial < 200; trial++)
        {
            var players = H("AC", "KC", "7R", "8R");
            var two = DealerLevers.FirstTwo(aces, players, random)!;
            Assert.Equal(HandKind.DoubleAces, Hand.Of(two).Kind);
            Assert.DoesNotContain(two, players.Contains);
            Assert.Equal(HandKind.Blackjack, Hand.Of(DealerLevers.FirstTwo(blackjack, players, random)!).Kind);
        }

        Assert.Null(DealerLevers.FirstTwo(aces, H("AC", "AR", "AH"), random));
        Assert.Null(DealerLevers.FirstTwo(blackjack, H("AC", "AR", "AH", "AB"), random));
    }

    [Theory]
    [InlineData(17)]
    [InlineData(18)]
    [InlineData(19)]
    [InlineData(20)]
    public void Seventeen_to_twenty_is_dealt_outright_two_cards_that_nothing_can_move(int points)
    {
        var random = new SeededRandom(points);
        var target = DealerTarget.Of(HandKind.Point, points, false);
        for (var trial = 0; trial < 300; trial++)
        {
            var two = DealerLevers.FirstTwo(target, H("2C", "3C", "KR", "QR"), random)!;
            Assert.Equal((HandKind.Point, points), (Hand.Of(two).Kind, Hand.Of(two).Total));
            Assert.False(Showdown.IsPair(two));
        }

        if (points is 18 or 20)
        {
            var pair = DealerLevers.FirstTwo(DealerTarget.Of(HandKind.Point, points, true), [], random)!;
            Assert.True(Showdown.IsPair(pair));
            Assert.Equal(points, Hand.Of(pair).Total);
        }
    }

    [Fact]
    public void Every_plain_target_is_dealt_two_cards_of_its_pair_without_a_natural_from_which_it_can_come()
    {
        var random = new SeededRandom(2026_11_06);
        var counted = 0;
        for (var trial = 0; trial < 30; trial++)
        {
            var players = Shuffle(random).Take(2 * (1 + random.NextBelow(5))).ToList();
            foreach (var target in Plain)
            {
                var two = DealerLevers.FirstTwo(target, players, random);
                Assert.NotNull(two);
                Assert.Equal(2, two.Distinct().Count());
                Assert.DoesNotContain(two, players.Contains);
                Assert.Equal(target.Pair, Showdown.IsPair(two));
                Assert.False(Hand.Of(two).IsNatural);
                var counts = ByRank([.. players, .. two]).Select(cards => cards.Count).ToArray();
                Assert.True(
                    DealerOdds.Weight(target, two[0].Rank, two[1].Rank, counts, DealerFacing.LongHands)
                    + DealerOdds.Weight(target, two[0].Rank, two[1].Rank, counts, DealerFacing.ShortHands) > 0,
                    $"{target} from {two[0]} {two[1]}");
                counted++;
            }
        }

        Assert.Equal(30 * Plain.Count, counted);
    }

    /// <summary>
    /// Every hand dealt a natural: the dealer has no turn, its two cards are its hand — a plain target is dealt outright or not at all; a bust,
    /// a Ngũ Linh or a 21 cannot be (the review of 2026-11-06, F2). A natural is dealt as ever.
    /// </summary>
    [Fact]
    public void With_no_hand_left_to_play_only_two_cards_that_make_the_target_outright_are_dealt()
    {
        var random = new SeededRandom(2);
        IReadOnlyCollection<Card> players = H("AB", "KC");
        foreach (var points in new[] { 15, 16, 18, 20 })
        {
            foreach (var pair in new[] { false, true })
            {
                var two = DealerLevers.FirstTwo(DealerTarget.Of(HandKind.Point, points, pair), players, random, handsOpen: false);
                if (two is null)
                {
                    Assert.True(pair && points is 15, $"{points}, pair {pair}");
                    continue;
                }

                Assert.Equal((HandKind.Point, points, pair), (Hand.Of(two).Kind, Hand.Of(two).Total, Showdown.IsPair(two)));
            }
        }

        foreach (var target in new[] { DealerTarget.Of(HandKind.Busted, null, false), DealerTarget.Of(HandKind.FiveCards, null, false), DealerTarget.Of(HandKind.Point, 21, false) })
        {
            Assert.Null(DealerLevers.FirstTwo(target, players, random, handsOpen: false));
        }

        Assert.Equal(HandKind.DoubleAces, Hand.Of(DealerLevers.FirstTwo(DealerTarget.Of(HandKind.DoubleAces, null, true), players, random, handsOpen: false)!).Kind);
    }

    [Fact]
    public void The_two_first_cards_vary_among_the_surest_starts()
    {
        var random = new SeededRandom(9);
        var target = DealerTarget.Of(HandKind.Busted, null, false);
        var starts = Enumerable.Range(0, 400).Select(_ => DealerLevers.FirstTwo(target, [], random)!).ToList();
        Assert.True(starts.Select(two => (Math.Min(two[0].Rank, two[1].Rank), Math.Max(two[0].Rank, two[1].Rank))).Distinct().Count() > 3);

        // Each start weighs at least half the surest one, both ways the table may stand.
        long Score(int first, int second)
        {
            var counts = ByRank([Card.Of(first, 0), Card.Of(second, first == second ? 1 : 0)]).Select(cards => cards.Count).ToArray();
            return DealerOdds.Weight(target, first, second, counts, DealerFacing.LongHands) + DealerOdds.Weight(target, first, second, counts, DealerFacing.ShortHands);
        }

        var best = (from first in Enumerable.Range(1, 13)
                    from second in Enumerable.Range(first + 1, 13 - first)
                    where !(first == 1 && second >= 10)
                    select Score(first, second)).Max();
        Assert.All(starts, two => Assert.True(Score(two[0].Rank, two[1].Rank) * 2 >= best, $"{two[0]} {two[1]}"));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The plan: the dealer's draws for a set result
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_draws_for_a_target_end_the_dealer_s_own_turn_on_it_whenever_some_card_sequence_does()
    {
        var random = new SeededRandom(18_2);
        var reached = 0;
        var refused = 0;
        for (var trial = 0; trial < 25; trial++)
        {
            var table = SmallTable(random);
            var brute = BruteForce(table.FirstTwo, table.Open, table.Out);
            foreach (var target in Plain.Where(t => t.Pair == Showdown.IsPair(table.FirstTwo)))
            {
                var draws = DealerLevers.DrawsFor(target, table.FirstTwo, table.Open, table.Out, random);
                if (brute.Any(s => target.IsMetBy(s.Plan.DealerCards)))
                {
                    Assert.NotNull(draws);
                    Assert.DoesNotContain(draws, table.Out.Contains);
                    Assert.True(target.IsMetBy(DealerTurns.Lay(table.FirstTwo, table.Open, draws).DealerCards), $"{target}");
                    reached++;
                }
                else
                {
                    Assert.Null(draws);
                    refused++;
                }
            }
        }

        Assert.True(reached > 25 && refused > 10, $"{reached} reached, {refused} refused");
    }

    [Fact]
    public void Fifteen_holds_only_when_no_two_card_hand_is_left_for_the_dealer_of_at_most_sixteen_draws_on()
    {
        var fifteen = DealerTarget.Of(HandKind.Point, 15, false);
        var random = new SeededRandom(15);
        Assert.Null(DealerLevers.DrawsFor(fifteen, H("7C", "8C"), [new OpenHand(Long, 2)], H("7C", "8C", "9R", "4R"), random));
        Assert.Empty(DealerLevers.DrawsFor(fifteen, H("7C", "8C"), [new OpenHand(Long, 3)], H("7C", "8C", "9R", "4R", "2B"), random)!);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Auto-lose
    // ---------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(100, 99, true)]
    [InlineData(30, 29, true)]
    [InlineData(30, 30, false)]
    [InlineData(-5, 0, false)]
    public void The_dial_strikes_below_its_percent(int percent, int roll, bool strikes) =>
        Assert.Equal(strikes, AutoLose.Strikes(percent, roll));

    [Fact]
    public void Auto_lose_draws_what_leaves_the_house_the_most_of_every_concrete_card_sequence()
    {
        var random = new SeededRandom(100);
        var steered = 0;
        for (var trial = 0; trial < 25; trial++)
        {
            var table = SmallTable(random);
            var brute = BruteForce(table.FirstTwo, table.Open, table.Out);
            var most = brute.Max(s => AutoLose.HouseNetOf(s.Plan, table.Bets, table.DealerPairs, table.Crosses));
            var draws = AutoLose.Draws(table.FirstTwo, table.Open, table.Bets, table.DealerPairs, table.Crosses, table.Out, random);
            Assert.DoesNotContain(draws, table.Out.Contains);
            Assert.Equal(most, AutoLose.HouseNetOf(DealerTurns.Lay(table.FirstTwo, table.Open, draws), table.Bets, table.DealerPairs, table.Crosses));
            if (brute.Select(s => AutoLose.HouseNetOf(s.Plan, table.Bets, table.DealerPairs, table.Crosses)).Distinct().Count() > 1)
            {
                steered++;
            }
        }

        Assert.True(steered > 10, $"{steered} tables where the draws mattered");
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>A table whose deck is small enough to walk card by card: most of it is out, as if burnt.</summary>
    private sealed record Table(
        IReadOnlyList<Card> FirstTwo,
        IReadOnlyList<OpenHand> Open,
        IReadOnlyList<HandBets> Bets,
        IReadOnlyList<DealerPairBet> DealerPairs,
        IReadOnlyList<CrossBet> Crosses,
        IReadOnlyCollection<Card> Out);

    private static Table SmallTable(SeededRandom random)
    {
        while (true)
        {
            var deck = Shuffle(random);
            var firstTwo = deck.Take(2).ToList();
            if (Hand.Of(firstTwo).IsNatural)
            {
                continue;
            }

            var next = 2;
            var players = 1 + random.NextBelow(3);
            var bets = new List<HandBets>();
            for (var player = 1; player <= players; player++)
            {
                var cards = new List<Card> { deck[next++], deck[next++] };
                var target = 14 + random.NextBelow(6);
                while (Hand.Of(cards).CanDraw && Hand.Of(cards).Total < target)
                {
                    cards.Add(deck[next++]);
                }

                bets.Add(new HandBets(new HandKey(player, 0), cards, 2, 1_000 * (1 + random.NextBelow(9)), random.NextBelow(2) * 1_000));
            }

            // What a small deck needs: the cards of the round out, then most of the rest, leaving 12 to 16 to draw from.
            var left = 12 + random.NextBelow(5);
            var outCards = deck.Take(Card.Count - left).ToList();
            var open = bets.Where(b => !Hand.Of(b.Cards).IsNatural).Select(b => new OpenHand(b.Key, b.Cards.Count)).ToList();
            var dealerPairs = bets.Where(_ => random.NextBelow(2) == 0).Select(b => new DealerPairBet(b.Key.PlayerId, 500)).ToList();
            var crosses = players > 1 ? new List<CrossBet> { new(1, 2, 700) } : [];
            return new Table(firstTwo, open, bets, dealerPairs, crosses, outCards);
        }
    }

    /// <summary>The deck's cards by rank (index 1..13), lowest index first, without <paramref name="outCards"/>.</summary>
    private static List<Card>[] ByRank(IEnumerable<Card> outCards)
    {
        var isOut = outCards.ToHashSet();
        var deck = Enumerable.Range(0, Card.RanksPerSuit + 1).Select(_ => new List<Card>()).ToArray();
        foreach (var card in Enumerable.Range(0, Card.Count).Select(index => new Card(index)).Where(card => !isOut.Contains(card)))
        {
            deck[card.Rank].Add(card);
        }

        return deck;
    }

    private static List<Card> Shuffle(SeededRandom random)
    {
        var cards = Enumerable.Range(0, Card.Count).Select(index => new Card(index)).ToList();
        for (var i = cards.Count - 1; i > 0; i--)
        {
            var j = random.NextBelow(i + 1);
            (cards[i], cards[j]) = (cards[j], cards[i]);
        }

        return cards;
    }

    private sealed record Sequence(IReadOnlyList<Card> Draws, long Weight, DealerPlan Plan);

    /// <summary>Every concrete card sequence the dealer's plan can draw, each weighing the factor of its length: no ranks, no shortcut.</summary>
    private static List<Sequence> BruteForce(IReadOnlyList<Card> firstTwo, IReadOnlyList<OpenHand> open, IReadOnlyCollection<Card> outCards)
    {
        var deck = Enumerable.Range(0, Card.Count).Select(index => new Card(index)).Where(card => !outCards.Contains(card) && !firstTwo.Contains(card)).ToList();
        var sequences = new List<Sequence>();
        var drawn = new List<Card>();

        void Walk()
        {
            var asked = 0;
            var more = false;
            DealerPlan? plan = null;
            try
            {
                plan = DealerPlan.Make(firstTwo, open, _ => asked < drawn.Count ? drawn[asked++] : throw new InvalidOperationException("more"));
            }
            catch (InvalidOperationException ex) when (ex.Message == "more")
            {
                more = true;
            }

            if (!more)
            {
                long weight = 1;
                for (var draw = drawn.Count; draw < DealerTurns.MostDraws; draw++)
                {
                    weight *= deck.Count - draw;
                }

                sequences.Add(new Sequence([.. drawn], weight, plan!));
                return;
            }

            foreach (var card in deck.Where(card => !drawn.Contains(card)).ToList())
            {
                drawn.Add(card);
                Walk();
                drawn.RemoveAt(drawn.Count - 1);
            }
        }

        Walk();
        return sequences;
    }
}
