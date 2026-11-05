using static Games.XiDach.Tests.Cards;

namespace Games.XiDach.Tests;

/// <summary>What a hand counts and is, under the owner's ace rule (Q3, docs/THIET-KE-XI-HOANG-GIA.md §4.2).</summary>
public sealed class HandTests
{
    [Theory]
    [InlineData(new[] { "AC", "5R" }, 16, 15, HandKind.Point)]
    [InlineData(new[] { "AC", "9R" }, 20, 19, HandKind.Point)]
    [InlineData(new[] { "AC", "5R", "5H" }, 20, 11, HandKind.Point)]
    [InlineData(new[] { "AC", "AR", "5H" }, 16, 7, HandKind.Point)]
    [InlineData(new[] { "AC", "AR", "AH" }, 21, 3, HandKind.Point)]
    [InlineData(new[] { "AC", "9R", "MH" }, 20, 20, HandKind.Point)]
    [InlineData(new[] { "AC", "5R", "5H", "9B" }, 20, 20, HandKind.Point)]
    [InlineData(new[] { "AC", "5R", "5H", "MB" }, 21, 21, HandKind.Point)]
    [InlineData(new[] { "2C", "2R", "3C", "4C", "5C" }, 16, 16, HandKind.FiveCards)]
    [InlineData(new[] { "AC", "AR", "2C", "3C", "4C" }, 11, 11, HandKind.FiveCards)]
    [InlineData(new[] { "KC", "QC", "5C" }, 25, 25, HandKind.Busted)]
    [InlineData(new[] { "KC", "QC", "7C" }, 27, 27, HandKind.Busted)]
    [InlineData(new[] { "KC", "QC", "8C" }, 28, 28, HandKind.OverPoint)]
    [InlineData(new[] { "KC", "QC", "AC" }, 21, 21, HandKind.Point)]
    [InlineData(new[] { "AC", "AR" }, 21, 20, HandKind.DoubleAces)]
    [InlineData(new[] { "AC", "KR" }, 21, 20, HandKind.Blackjack)]
    [InlineData(new[] { "MC", "AR" }, 21, 20, HandKind.Blackjack)]
    [InlineData(new[] { "5C", "9C" }, 14, 14, HandKind.Point)]
    public void A_hand_counts_its_best_total_its_low_one_and_is_what_the_rules_name_it(string[] codes, int total, int low, HandKind kind)
    {
        var hand = Hand(codes);
        Assert.Equal((total, low, kind), (hand.Total, hand.Low, hand.Kind));
    }

    private static readonly (int Low, int High)[] AceValuesByHandSize = [(10, 11), (1, 10), (1, 1), (1, 1)];

    [Fact]
    public void An_ace_counts_ten_or_eleven_with_two_cards_one_or_ten_with_three_and_one_with_more() =>
        Assert.Equal(AceValuesByHandSize, Enumerable.Range(2, 4).Select(Games.XiDach.Hand.AceValues).ToArray());

    [Fact]
    public void A_natural_is_only_ever_two_cards_and_draws_nothing()
    {
        Assert.True(Hand("AC", "AR").IsNatural);
        Assert.True(Hand("AC", "JR").IsNatural);
        Assert.False(Hand("AC", "JR", "2C").IsNatural);
        Assert.False(Hand("AC", "AR").CanDraw);
        Assert.False(Hand("AC", "QR").CanDraw);
    }

    [Fact]
    public void A_hand_stops_by_itself_at_21_at_five_cards_and_above_21()
    {
        Assert.False(Hand("KC", "5C", "6C").CanDraw);
        Assert.False(Hand("2C", "2R", "3C", "4C", "5C").CanDraw);
        Assert.False(Hand("KC", "QC", "5C").CanDraw);
        Assert.True(Hand("KC", "9C").CanDraw);
        Assert.True(Hand("AC", "5C", "5R").CanDraw);
    }

    [Fact]
    public void Under_age_is_sixteen_for_a_player_fifteen_for_the_dealer()
    {
        var fifteen = Hand("9C", "6C");
        Assert.True(fifteen.IsUnderage(Games.XiDach.Hand.PlayerAge));
        Assert.False(fifteen.IsUnderage(Games.XiDach.Hand.DealerAge));
        Assert.False(Hand("2C", "2R", "3C", "4C", "AC").IsUnderage(Games.XiDach.Hand.PlayerAge));
        Assert.False(Hand("KC", "QC", "5C").IsUnderage(Games.XiDach.Hand.PlayerAge));
    }

    [Fact]
    public void A_hand_of_one_card_or_six_or_a_card_twice_is_no_hand()
    {
        Assert.Throws<ArgumentException>(() => Hand("AC"));
        Assert.Throws<ArgumentException>(() => Hand("2C", "3C", "4C", "5C", "6C", "7C"));
        Assert.Throws<ArgumentException>(() => Hand("2C", "2C"));
    }

    /// <summary>
    /// Every hand of 2 to 5 cards against a reference written apart: each ace takes each value its hand's size allows, one by one;
    /// best = the highest total not above 21, else the lowest; the kind by the rules image.
    /// </summary>
    [Fact]
    public void Every_hand_of_two_to_five_cards_counts_as_the_reference_says()
    {
        var checkedHands = 0;
        foreach (var ranks in RankMultisets(2, 5))
        {
            var cards = Dealt(ranks);
            var hand = Games.XiDach.Hand.Of(cards);
            var totals = Totals(ranks).ToList();
            var fitting = totals.Where(t => t <= 21).ToList();
            var best = fitting.Count > 0 ? fitting.Max() : totals.Min();
            var low = fitting.Count > 0 ? fitting.Min() : best;
            var kind = ranks.Count == 2 && ranks.Count(r => r == 1) == 2 ? HandKind.DoubleAces
                : ranks.Count == 2 && ranks.Contains(1) && ranks.Any(r => r >= 10) ? HandKind.Blackjack
                : totals.Min() >= 28 ? HandKind.OverPoint
                : best > 21 ? HandKind.Busted
                : ranks.Count == 5 ? HandKind.FiveCards
                : HandKind.Point;
            Assert.True(
                (best, low, totals.Min(), kind) == (hand.Total, hand.Low, hand.Lowest, hand.Kind),
                $"{string.Join(",", ranks)}: expected {(best, low, kind)}, got {(hand.Total, hand.Low, hand.Kind)}");
            checkedHands++;
        }

        // The reference saw every multiset of 13 ranks, at most four of a rank, 2 to 5 cards: 91 + 455 + 1820 + (6188 less the 13
        // impossible five of a rank) = 8541.
        Assert.Equal(8541, checkedHands);
    }

    private static IEnumerable<List<int>> RankMultisets(int least, int most)
    {
        var current = new List<int>();
        IEnumerable<List<int>> From(int rank)
        {
            if (current.Count >= least)
            {
                yield return [.. current];
            }

            if (current.Count == most)
            {
                yield break;
            }

            for (var next = rank; next <= 13; next++)
            {
                if (current.Count(r => r == next) == 4)
                {
                    continue;
                }

                current.Add(next);
                foreach (var found in From(next))
                {
                    yield return found;
                }

                current.RemoveAt(current.Count - 1);
            }
        }

        return From(1);
    }

    private static Card[] Dealt(List<int> ranks)
    {
        var used = new Dictionary<int, int>();
        return ranks.Select(rank =>
        {
            var suit = used.GetValueOrDefault(rank);
            used[rank] = suit + 1;
            return Card.Of(rank, suit);
        }).ToArray();
    }

    private static IEnumerable<int> Totals(List<int> ranks)
    {
        var values = ranks.Count switch { 2 => new[] { 10, 11 }, 3 => [1, 10], _ => [1] };
        IEnumerable<int> Sum(int index, int sum)
        {
            if (index == ranks.Count)
            {
                yield return sum;
                yield break;
            }

            var rank = ranks[index];
            foreach (var value in rank == 1 ? values : [Math.Min(rank, 10)])
            {
                foreach (var total in Sum(index + 1, sum + value))
                {
                    yield return total;
                }
            }
        }

        return Sum(0, 0).Distinct();
    }
}
