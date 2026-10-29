using static Games.Poker.Tests.TestCards;

namespace Games.Poker.Tests;

/// <summary>
/// The evaluator against what is known of poker hands without it: the number of hands of every kind among all
/// 2,598,960 fives and all 133,784,560 sevens (the textbooks' counts), the 7,462 values a five can have — and a second
/// evaluator written another way (<see cref="Reference"/>) that must order every five as it does. No older evaluator
/// exists to compare with (docs/THIET-KE-POKER.md §2).
/// </summary>
public sealed class HandEvaluatorTests
{
    private static readonly long[] FivesOfEachKind = [1_302_540, 1_098_240, 123_552, 54_912, 10_200, 5_108, 3_744, 624, 36, 4];

    private static readonly long[] SevensOfEachKind = [23_294_460, 58_627_800, 31_433_400, 6_461_620, 6_180_020, 4_047_644, 3_473_184, 224_848, 37_260, 4_324];

    [Fact]
    public void Every_five_has_the_kind_the_books_count_and_one_of_7462_values_ordered_as_a_second_evaluator_orders_them()
    {
        var kinds = new long[FivesOfEachKind.Length];
        var pairs = new Dictionary<int, long>();
        var hands = 0;
        foreach (var five in EveryFive())
        {
            hands++;
            var value = HandEvaluator.Evaluate(five);
            var (kind, reference) = Reference.Of(five);
            Assert.Equal(kind, value.Category);
            kinds[(int)value.Category]++;
            if (pairs.TryGetValue(value.Value, out var seen))
            {
                Assert.True(seen == reference, $"{string.Join(' ', five)}: one value, two hands the second evaluator tells apart");
            }
            else
            {
                pairs.Add(value.Value, reference);
            }
        }

        Assert.Equal(2_598_960, hands);
        Assert.Equal(FivesOfEachKind, kinds);
        Assert.Equal(7_462, pairs.Count);

        // The two evaluators order the 7,462 values the same way: sorted by one, the other rises strictly.
        var ordered = pairs.OrderBy(p => p.Key).Select(p => p.Value).ToArray();
        for (var i = 1; i < ordered.Length; i++)
        {
            Assert.True(ordered[i - 1] < ordered[i], $"value {i}: the evaluators order two hands differently");
        }
    }

    [Fact]
    public void A_seven_is_worth_the_best_of_its_twenty_one_fives()
    {
        var random = new Random(20261028);
        var deck = Enumerable.Range(0, Card.DeckSize).Select(code => new Card(code)).ToArray();
        var five = new Card[HandEvaluator.HandSize];
        for (var round = 0; round < 200_000; round++)
        {
            random.Shuffle(deck);
            var cards = deck.AsSpan(0, 5 + (round % 3));
            var best = default(HandValue);
            var first = true;
            foreach (var combination in Fives(cards.Length))
            {
                for (var i = 0; i < five.Length; i++)
                {
                    five[i] = cards[combination[i]];
                }

                var value = HandEvaluator.Evaluate(five);
                if (first || value > best)
                {
                    (best, first) = (value, false);
                }
            }

            Assert.Equal(best, HandEvaluator.Evaluate(cards));
            Assert.Equal(best, HandEvaluator.Evaluate([.. HandEvaluator.BestFive(cards)]));
        }
    }

    [Fact]
    public void Every_seven_has_the_kind_the_books_count()
    {
        var totals = new long[SevensOfEachKind.Length];
        var gate = new object();
        Parallel.For(0, Card.DeckSize, a =>
        {
            var kinds = new long[SevensOfEachKind.Length];
            Span<Card> seven = stackalloc Card[HandEvaluator.MostCards];
            seven[0] = new Card(a);
            for (var b = a + 1; b < Card.DeckSize; b++)
            {
                seven[1] = new Card(b);
                for (var c = b + 1; c < Card.DeckSize; c++)
                {
                    seven[2] = new Card(c);
                    for (var d = c + 1; d < Card.DeckSize; d++)
                    {
                        seven[3] = new Card(d);
                        for (var e = d + 1; e < Card.DeckSize; e++)
                        {
                            seven[4] = new Card(e);
                            for (var f = e + 1; f < Card.DeckSize; f++)
                            {
                                seven[5] = new Card(f);
                                for (var g = f + 1; g < Card.DeckSize; g++)
                                {
                                    seven[6] = new Card(g);
                                    kinds[(int)HandEvaluator.Evaluate(seven).Category]++;
                                }
                            }
                        }
                    }
                }
            }

            lock (gate)
            {
                for (var i = 0; i < kinds.Length; i++)
                {
                    totals[i] += kinds[i];
                }
            }
        });

        Assert.Equal(133_784_560, totals.Sum());
        Assert.Equal(SevensOfEachKind, totals);
    }

    [Theory]
    [InlineData("A♠ 2♦ 3♣ 4♥ 5♠", "2♠ 3♦ 4♣ 5♥ 6♠")] // the wheel is the lowest straight
    [InlineData("K♠ Q♠ J♠ 10♠ 9♠", "A♥ K♥ Q♥ J♥ 10♥")] // a straight flush below the royal one
    [InlineData("2♣ 2♦ 2♥ 2♠ 3♣", "9♠ 8♠ 7♠ 6♠ 5♠")] // four of a kind below a straight flush
    [InlineData("A♠ A♦ A♣ K♥ K♠", "2♣ 2♦ 2♥ 2♠ 3♣")] // a full house below four of a kind
    [InlineData("A♠ K♠ Q♠ J♠ 9♠", "2♣ 2♦ 2♥ 3♠ 3♣")] // a flush below a full house
    [InlineData("A♠ K♦ Q♣ J♥ 10♠", "2♣ 3♣ 4♣ 5♣ 7♣")] // a straight below a flush
    [InlineData("A♠ A♦ A♣ K♥ Q♠", "2♠ 3♦ 4♣ 5♥ 6♠")] // three of a kind below a straight
    [InlineData("A♠ A♦ K♣ K♥ Q♠", "2♠ 2♦ 2♣ 5♥ 6♠")] // two pairs below three of a kind
    [InlineData("A♠ A♦ K♣ Q♥ J♠", "2♠ 2♦ 3♣ 3♥ 4♠")] // a pair below two pairs
    [InlineData("A♠ K♦ Q♣ J♥ 9♠", "2♠ 2♦ 3♣ 4♥ 5♠")] // a high card below a pair
    [InlineData("A♠ A♦ 9♣ 8♥ 7♠", "A♣ A♥ 10♣ 2♥ 3♠")] // the kicker decides between equal pairs
    [InlineData("K♠ K♦ Q♣ Q♥ 2♠", "K♣ K♥ Q♠ Q♦ 3♠")] // and between equal two pairs
    [InlineData("A♠ K♦ Q♣ J♥ 8♠", "A♣ K♥ Q♠ J♦ 9♠")] // the fifth card of a high card counts
    public void The_first_hand_is_below_the_second(string lower, string higher) => Assert.True(V(lower) < V(higher));

    [Theory]
    [InlineData("A♠ K♦ Q♣ J♥ 9♠", "A♣ K♥ Q♠ J♦ 9♦")] // suits are never compared
    [InlineData("A♠ A♦ K♣ K♥ 2♠ 2♦ Q♠", "A♣ A♥ K♠ K♦ Q♦ 3♣ 3♥")] // the third pair is no part of two pairs: Q is the kicker of both
    public void The_two_hands_tie(string one, string other) => Assert.Equal(V(one), V(other));

    [Theory]
    [InlineData("K♠ A♦ 2♣ 3♥ 4♠ 9♦ 9♣", HandCategory.Pair)] // a straight does not turn the corner
    [InlineData("A♠ 2♠ 3♠ 4♠ 5♠ 9♦ K♦", HandCategory.StraightFlush)]
    [InlineData("10♥ J♥ Q♥ K♥ A♥ 9♥ 2♣", HandCategory.RoyalFlush)]
    [InlineData("2♣ 2♦ 2♥ 3♠ 3♣ 3♦ A♠", HandCategory.FullHouse)] // two threes: the higher three with a pair of the other
    [InlineData("2♣ 2♦ 2♥ 2♠ 3♣ 3♦ 3♥", HandCategory.FourOfAKind)]
    [InlineData("2♣ 5♣ 9♣ J♣ K♣ 3♦ 4♥", HandCategory.Flush)]
    public void The_kind_of_seven_cards(string cards, HandCategory kind) => Assert.Equal(kind, V(cards).Category);

    [Fact]
    public void The_full_house_of_two_threes_takes_the_higher_three()
    {
        Assert.Equal(V("3♠ 3♣ 3♦ 2♣ 2♦"), V("2♣ 2♦ 2♥ 3♠ 3♣ 3♦ A♠"));
    }

    [Fact]
    public void The_best_five_are_the_first_five_that_make_the_value()
    {
        // The board plays (a straight on it): the first five in the order given that make it are the board's own.
        var cards = Cs("2♣ 3♦ 10♠ J♦ Q♣ K♥ A♠");
        Assert.Equal(Cs("10♠ J♦ Q♣ K♥ A♠"), HandEvaluator.BestFive(cards));
        Assert.Equal(Cs("A♠ A♦ K♣ Q♥ J♠"), HandEvaluator.BestFive(Cs("A♠ A♦ K♣ Q♥ J♠")));
        Assert.Equal(Cs("A♠ A♦ K♣ Q♥ 9♠"), HandEvaluator.BestFive(Cs("A♠ A♦ 2♣ K♣ 3♦ Q♥ 9♠")));
    }

    [Fact]
    public void Fewer_than_five_cards_more_than_seven_or_a_card_twice_are_no_hand()
    {
        Assert.Throws<ArgumentException>(() => HandEvaluator.Evaluate(Cs("A♠ K♠ Q♠ J♠")));
        Assert.Throws<ArgumentException>(() => HandEvaluator.Evaluate(Cs("A♠ K♠ Q♠ J♠ 10♠ 9♠ 8♠ 7♠")));
        Assert.Throws<ArgumentException>(() => HandEvaluator.Evaluate(Cs("A♠ K♠ Q♠ J♠ A♠")));
    }

    // The index sets of five out of `n`, in lexicographic order.
    private static IEnumerable<int[]> Fives(int n)
    {
        for (var a = 0; a < n; a++)
        {
            for (var b = a + 1; b < n; b++)
            {
                for (var c = b + 1; c < n; c++)
                {
                    for (var d = c + 1; d < n; d++)
                    {
                        for (var e = d + 1; e < n; e++)
                        {
                            yield return [a, b, c, d, e];
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// A second evaluator of FIVE cards, written another way — by sorting and grouping, not by masks — and slowly: what it
    /// says of a five is compared, never trusted alone.
    /// </summary>
    private static class Reference
    {
        public static (HandCategory Kind, long Value) Of(Card[] five)
        {
            var groups = five.GroupBy(c => c.Rank).Select(g => (Count: g.Count(), Rank: g.Key)).OrderByDescending(g => g.Count).ThenByDescending(g => g.Rank).ToArray();
            var flush = five.All(c => c.Suit == five[0].Suit);
            var ranks = five.Select(c => c.Rank).OrderDescending().ToArray();
            var distinct = groups.Length == 5;
            var wheel = distinct && ranks.SequenceEqual([14, 5, 4, 3, 2]);
            var straight = distinct && (ranks[0] - ranks[4] == 4 || wheel);
            var counts = groups.Select(g => g.Count).ToArray();
            HandCategory kind = (straight, flush, counts) switch
            {
                (true, true, _) => ranks[0] == 14 && !wheel ? HandCategory.RoyalFlush : HandCategory.StraightFlush,
                (_, _, [4, 1]) => HandCategory.FourOfAKind,
                (_, _, [3, 2]) => HandCategory.FullHouse,
                (_, true, _) => HandCategory.Flush,
                (true, _, _) => HandCategory.Straight,
                (_, _, [3, 1, 1]) => HandCategory.Triple,
                (_, _, [2, 2, 1]) => HandCategory.TwoPair,
                (_, _, [2, 1, 1, 1]) => HandCategory.Pair,
                _ => HandCategory.HighCard,
            };

            // Base 15, most significant first: the kind (the royal flush as a straight flush), then the deciding ranks.
            var order = straight ? [wheel ? 5 : ranks[0]] : groups.Select(g => g.Rank).ToArray();
            var value = (long)(kind == HandCategory.RoyalFlush ? HandCategory.StraightFlush : kind);
            for (var i = 0; i < 5; i++)
            {
                value = (value * 15) + (i < order.Length ? order[i] : 0);
            }

            return (kind, value);
        }
    }
}
