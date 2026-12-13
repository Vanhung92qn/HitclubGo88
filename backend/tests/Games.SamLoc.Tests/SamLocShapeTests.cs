using Games.SamLoc.FoursOnly;
using Games.SamLoc.PairStraights;
using static Games.SamLoc.Tests.TestCards;

namespace Games.SamLoc.Tests;

/// <summary>
/// What the bots' search rests on (SightSearch.ShapeTable): a variant's rules read no more of a play than its shape — its kind,
/// its length and its low value —, so one play of a shape stands for every play of it. And a variant's faster
/// <see cref="SamLocRules.HasPlayOn"/> answers what asking of every part of the hand would.
/// </summary>
public sealed class SamLocShapeTests
{
    // FoursOnly: 13 singles, pairs, threes and fours; two fours of a kind of 12 low ranks; straights of 3 to 10 cards from
    // the ace read low to the ace, 12 + 11 + … + 5 = 68. PairStraights: the same less the two fours of a kind, and three pairs
    // in a row from 3 to K (11) and four from 3 to Q (10): 52 + 68 + 21 = 141.
    [Theory]
    [InlineData("FoursOnly", 132)]
    [InlineData("PairStraights", 141)]
    public void Every_play_of_one_shape_gets_the_same_answers_from_the_rules(string variant, int shapesPlayed)
    {
        var rules = RulesOf(variant);
        var shapes = ShapesOf(rules);

        // The table was seen whole: every shape the variant plays, most with plays of other cards to compare.
        Assert.Equal(shapesPlayed, shapes.Count);
        Assert.True(shapes.Values.Count(plays => plays.Count > 1) > 100);
        var twoFours = rules.Classify(Cards("3s 3c 3d 3h 5s 5c 5d 5h"));
        if (twoFours is not null)
        {
            // Two fours of a kind of the same low rank and another high one: one shape, two plays.
            Assert.Contains(shapes[ShapeOf(twoFours)], play => play.Cards == Cards("3s 3c 3d 3h 9s 9c 9d 9h"));
        }

        var compared = 0;
        foreach (var (_, plays) in shapes)
        {
            var first = plays[0];
            foreach (var other in plays.Skip(1))
            {
                Assert.Equal(rules.CanLead(first), rules.CanLead(other));
                Assert.Equal(rules.ChopPriceInCards(first), rules.ChopPriceInCards(other));
                foreach (var (_, tables) in shapes)
                {
                    foreach (var table in tables.Take(2))
                    {
                        Assert.True(rules.Beats(first, table) == rules.Beats(other, table), $"{first.Cards} and {other.Cards} on {table.Cards}");
                        Assert.True(rules.Beats(table, first) == rules.Beats(table, other), $"{table.Cards} on {first.Cards} and on {other.Cards}");
                        Assert.True(rules.IsChopOf(first, table) == rules.IsChopOf(other, table), $"{first.Cards} and {other.Cards} chopping {table.Cards}");
                        Assert.True(rules.IsChopOf(table, first) == rules.IsChopOf(table, other), $"{table.Cards} chopping {first.Cards} and {other.Cards}");
                        compared++;
                    }
                }
            }
        }

        Assert.True(compared > 10_000, $"Only {compared} pairs were compared.");
    }

    [Theory]
    [InlineData("FoursOnly")]
    [InlineData("PairStraights")]
    public void A_faster_answer_to_whether_a_hand_beats_a_play_is_what_asking_of_every_part_of_the_hand_answers(string variant)
    {
        var rules = RulesOf(variant);
        var tables = ShapesOf(rules).Values.Select(plays => plays[0]).ToArray();
        var random = new SeededShuffleSource(20261213);
        var (yes, no) = (0, 0);
        for (var round = 0; round < 3_000; round++)
        {
            // Hands of every size a seat answers with, of none of the table's cards: a quarter of them hold a four of a kind, a
            // quarter the other suits of the table's own ranks — as many of a rank as the table, which beat nothing —, a quarter
            // pairs in a row.
            var table = tables[random.NextBelow(tables.Length)];
            var hand = RandomHand(random, 1 + random.NextBelow(Deal.HandSize), table.Cards);
            var answer = rules.HasPlayOn(hand, table);
            Assert.True(answer == rules.HasPlayOnBySubsets(hand, table), $"{Text(hand)} on {table.Cards}");
            (yes, no) = answer ? (yes + 1, no) : (yes, no + 1);
        }

        var cases = new[]
        {
            ("3s 3c 3d 3h 9s", "2s"), ("3s 3c 3d 3h 9s 9c 9d 9h", "2s 2c"), ("4s 5c 6d 7h", "3s 4c 5d"), ("As 2c 3d", "3s 4c 5d"), ("5d 5h 9s", "5s 5c"),
            ("Qs Qc Ks Kc As Ac 2s 2c", "Jd Jh Qd Qh Kd Kh"), ("10s 10c Js Jc Qs Qc Ks Kc", "10d 10h Jd Jh Qd Qh"), ("Ks Kc As Ac 2s 2c", "3d 3h 4d 4h 5d 5h"),
            ("Ks Kc As Ac 2s 2c 7d", "Qd Qh Kd Kh Ad Ah"), ("9s 9c 10s 10c Js Jc Qs Qc", "10d 10h Jd Jh Qd Qh"), ("9s 9c 9d 9h", "Qd Qh Kd Kh Ad Ah"),
        };
        foreach (var (hand, table) in cases)
        {
            if (rules.Classify(Cards(table)) is { } onTable)
            {
                Assert.Equal(rules.HasPlayOnBySubsets(Cards(hand), onTable), rules.HasPlayOn(Cards(hand), onTable));
            }
        }

        Assert.True(yes > 300 && no > 300, $"{yes} hands beat the table and {no} did not.");
    }

    private static readonly Dictionary<string, SamLocRules> ByName = new(StringComparer.Ordinal)
    {
        ["FoursOnly"] = FoursOnlyRules.Rules,
        ["PairStraights"] = PairStraightsRules.Rules,
    };

    private static SamLocRules RulesOf(string variant) => ByName[variant];

    private static int ShapeOf(Combination play) => ((int)play.Kind * 100 * 100) + (play.Length * 100) + play.LowValue;

    // Every play the variant makes of the candidates below, by shape: singles, pairs and threes in several suits, fours, two
    // fours of a kind, runs of ranks and of pairs of every length from every rank, each in two ways of suits.
    private static Dictionary<int, List<Combination>> ShapesOf(SamLocRules rules)
    {
        var shapes = new Dictionary<int, List<Combination>>();
        void Add(CardSet cards)
        {
            if (rules.Classify(cards) is { } play)
            {
                if (!shapes.TryGetValue(ShapeOf(play), out var plays))
                {
                    shapes[ShapeOf(play)] = plays = [];
                }

                if (!plays.Any(known => known.Cards == cards))
                {
                    plays.Add(play);
                }
            }
        }

        for (var rank = Card.LowestRank; rank <= Card.TwoRank; rank++)
        {
            for (var suit = 0; suit < Card.SuitCount; suit++)
            {
                Add(Of(rank, suit));
                Add(Of(rank, suit).Union(Of(rank, (suit + 1) % Card.SuitCount)));
                Add(Of(rank, suit).Union(Of(rank, (suit + 1) % Card.SuitCount)).Union(Of(rank, (suit + 2) % Card.SuitCount)));
            }

            var four = Of(rank, 0).Union(Of(rank, 1)).Union(Of(rank, 2)).Union(Of(rank, 3));
            Add(four);
            for (var higher = rank + 1; higher <= Card.TwoRank; higher++)
            {
                Add(four.Union(Of(higher, 0)).Union(Of(higher, 1)).Union(Of(higher, 2)).Union(Of(higher, 3)));
            }
        }

        // Runs as a straight may read them: the ace low before the two, then three to the ace, then the two once more after it.
        int[] order = [Card.AceRank, Card.TwoRank, .. Enumerable.Range(Card.LowestRank, Card.AceRank - Card.LowestRank + 1), Card.TwoRank];
        for (var length = 2; length <= Deal.HandSize; length++)
        {
            for (var start = 0; start + length <= order.Length; start++)
            {
                var ranks = order[start..(start + length)];
                if (ranks.Distinct().Count() != length)
                {
                    continue;
                }

                Add(Run(ranks, suit => 0));
                Add(Run(ranks, suit => suit));
                if (length * 2 <= Deal.HandSize)
                {
                    Add(Run(ranks, suit => 0).Union(Run(ranks, suit => 1)));
                    Add(Run(ranks, suit => suit).Union(Run(ranks, suit => suit + 2)));
                }
            }
        }

        return shapes;
    }

    private static CardSet Run(int[] ranks, Func<int, int> suitAt)
    {
        var cards = CardSet.Empty;
        for (var i = 0; i < ranks.Length; i++)
        {
            cards = cards.Union(Of(ranks[i], suitAt(i) % Card.SuitCount));
        }

        return cards;
    }

    private static CardSet Of(int rank, int suit) => CardSet.Of(Card.Of(rank, (Suit)suit));

    private static CardSet RandomHand(SeededShuffleSource random, int count, CardSet table)
    {
        var hand = CardSet.Empty;
        var start = random.NextBelow(4);
        var rank = Card.LowestRank + random.NextBelow(Card.RankCount);
        var four = Of(rank, 0).Union(Of(rank, 1)).Union(Of(rank, 2)).Union(Of(rank, 3));
        if (start == 0 && count >= Card.SuitCount && !four.Overlaps(table))
        {
            hand = four;
        }
        else if (start == 1)
        {
            foreach (var card in CardSet.FullDeck.Except(table).Where(card => table.CountOfRank(card.Rank) > 0).Take(count))
            {
                hand = hand.Union(CardSet.Of(card));
            }
        }
        else if (start == 2)
        {
            // Pairs in a row from a random rank, as many as fit, the suits the table left.
            for (var next = Card.LowestRank + random.NextBelow(Card.RankCount - 2); next <= Card.TwoRank && hand.Count + 2 <= count; next++)
            {
                hand = hand.Union(CardSet.Of([.. CardSet.AllOfRank(next).Except(table).Take(2)]));
            }
        }

        while (hand.Count < count)
        {
            var card = Card.FromOrder(random.NextBelow(Card.RankCount * Card.SuitCount));
            hand = table.Overlaps(CardSet.Of(card)) ? hand : hand.Union(CardSet.Of(card));
        }

        return hand;
    }
}
