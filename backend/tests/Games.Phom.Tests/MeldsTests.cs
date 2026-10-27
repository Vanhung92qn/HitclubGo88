using static Games.Phom.Tests.TestCards;

namespace Games.Phom.Tests;

public sealed class MeldsTests
{
    [Fact]
    public void The_best_arrangement_leaves_the_fewest_points()
    {
        // 7♥ can make the run 5-6-7♥ or the set of sevens: the set leaves 5♥ 6♥ (11 points), the run leaves 7♠ 7♣ (14).
        var best = Melds.Best(S("5h 6h 7h 7s 7c Kd"), CardSet.Empty)!;
        Assert.Equal(S("7s 7c 7h"), Assert.Single(best.Melds).Cards);
        Assert.Equal(S("5h 6h Kd"), best.Deadwood);
    }

    [Fact]
    public void Eaten_cards_go_into_melds_of_their_own()
    {
        var hand = S("5h 6h 7h 8h 9h Ks");

        // Two eaten cards in one run of five: not allowed — but 5-6-7 and 7-8-9 share 7♥, so no split puts them apart.
        Assert.Null(Melds.Best(hand, S("5h 9h")));

        // One eaten card: its run takes it, and a card no meld takes cannot be eaten.
        Assert.Equal(S("Ks"), Melds.Best(hand, S("5h"))!.Deadwood);
        Assert.False(Melds.CanLayEaten(hand, S("Ks")));

        // Two runs of three, each with its eaten card.
        var two = Melds.Best(S("3c 4c 5c 6c 7c 8c Ks"), S("3c 8c"))!;
        Assert.Equal(2, two.Melds.Length);
        Assert.All(two.Melds, meld => Assert.Equal(1, meld.Cards.Intersect(S("3c 8c")).Count));
    }

    [Fact]
    public void A_partition_leaves_nothing_over()
    {
        Assert.Equal(2, Melds.Partition(S("5s 5c 5d 5h 6h 7h"), CardSet.Empty)!.Value.Length);
        Assert.Null(Melds.Partition(S("5s 5c 5d 6d 7d"), CardSet.Empty));
        Assert.Null(Melds.Partition(S("5s 5c 5d 6s"), CardSet.Empty));
    }

    [Fact]
    public void The_searches_find_what_trying_every_set_of_melds_finds()
    {
        // An independent count: every set of melds of the hand that share no card, kept when the eaten cards are each in
        // one of their own. The searches prune; this does not. Hands of ten cards from runs and sets, so that melds cross.
        var random = new Random(20261026);
        var checkedHands = 0;
        var covered = 0;
        for (var i = 0; i < 5_000; i++)
        {
            var hand = MeldyHand(random);
            var candidates = Meld.AllIn(hand);
            var eaten = CardSet.Of([.. candidates.OrderBy(_ => random.Next()).Take(random.Next(3)).Select(m => m.Cards.Lowest).Distinct()]);
            var all = Every(candidates, hand, eaten);
            checkedHands++;

            var best = Melds.Best(hand, eaten);
            var tightest = Melds.Tightest(hand, eaten);
            if (all.Count == 0)
            {
                Assert.True(best is null && tightest is null, $"{hand} eaten {eaten}");
                continue;
            }

            covered++;
            Assert.Equal(all.Min(d => (d.Points, d.Count)), (best!.Deadwood.Points, best.Deadwood.Count));
            Assert.Equal(all.Min(d => (d.Count, d.Points)), (tightest!.Deadwood.Count, tightest.Deadwood.Points));
            foreach (var arrangement in new[] { best, tightest })
            {
                Assert.All(arrangement.Melds, meld => Assert.Equal(meld, Meld.Classify(meld.Cards)));
                Assert.Equal(hand, arrangement.Melded.Union(arrangement.Deadwood));
                Assert.Equal(hand.Count, arrangement.Melds.Sum(m => m.Cards.Count) + arrangement.Deadwood.Count);
                Assert.All(eaten, card => Assert.Single(arrangement.Melds, m => m.Cards.Contains(card)));
                Assert.All(arrangement.Melds, meld => Assert.True(meld.Cards.Intersect(eaten).Count <= 1));
            }
        }

        Assert.True(checkedHands == 5_000 && covered > 2_500, $"{covered} of {checkedHands} hands could lay their eaten cards");
    }

    [Theory]
    [InlineData("As 4s 7s 10s Kc 3c 6d 9d Qh", true)]
    [InlineData("As 4s 7s 10s Kc 3c 6d 9d Qd", true)]
    [InlineData("As 4s 7s 10s Kc 3c 6d 9d Jd", false)]
    [InlineData("As 4s 7s 10s Kc 3c 6d 9d 9h", false)]
    [InlineData("As 3s 7s 10s Kc 4c 6d 9d Qh", false)]
    public void A_dry_hand_has_no_pair_and_no_two_cards_of_a_suit_two_apart(string hand, bool dry)
    {
        // "Cạ": a pair, or two cards of one suit one or two faces apart — 9♦ J♦ are, 9♦ Q♦ are not.
        Assert.Equal(dry, Melds.IsDryWin(S(hand)));
    }

    [Fact]
    public void Sends_go_one_after_the_other_and_find_the_way_that_places_them_all()
    {
        var table = new List<LaidMeld>
        {
            new(1, 0, Meld.Classify(S("3s 4s 5s"))!),
            new(2, 0, Meld.Classify(S("9s 9c 9d"))!),
            new(3, 0, Meld.Classify(S("10h Jh Qh"))!),
        };

        // A♠ fits only once 2♠ is there: the order of the cards is not the order of placing them.
        var sent = Melds.Place(table, S("As 2s"))!.Value;
        Assert.Equal([new SentCard(1, C("2s")), new SentCard(1, C("As"))], sent);

        // 9♥ fits the set and the run; with 8♥ beside it only the run places both.
        Assert.Equal([new SentCard(3, C("9h")), new SentCard(3, C("8h"))], Melds.Place(table, S("8h 9h"))!.Value);
        Assert.Null(Melds.Place(table, S("8h")));

        // What may be sent always leaves a card to throw.
        Assert.Equal(S("2s 6s 9h"), Melds.Sendable(table, S("2s 6s 9h Kd")));
        Assert.Equal(2, Melds.Sendable(table, S("2s 6s 9h")).Count);
    }

    // Ten cards, most of them near each other: two or three melds' worth of faces and suits, and a few strays.
    private static CardSet MeldyHand(Random random)
    {
        var hand = CardSet.Empty;
        while (hand.Count < 10)
        {
            var face = 1 + random.Next(13);
            var suit = (Suit)random.Next(4);
            var card = random.Next(3) switch
            {
                0 => Card.Of(face, suit),
                1 => Card.Of(Math.Clamp(face + random.Next(-1, 2), 1, 13), hand.IsEmpty ? suit : hand.Highest.Suit),
                _ => hand.IsEmpty ? Card.Of(face, suit) : Card.Of(hand.Lowest.Face, (Suit)random.Next(4)),
            };
            hand = hand.With(card);
        }

        return hand;
    }

    // What every set of melds that share no card leaves over, when each eaten card is in one meld of its own.
    private static List<CardSet> Every(IReadOnlyList<Meld> candidates, CardSet hand, CardSet eaten)
    {
        var found = new List<CardSet>();
        void Walk(int next, CardSet used)
        {
            if (next == candidates.Count)
            {
                if (used.ContainsAll(eaten))
                {
                    found.Add(hand.Except(used));
                }

                return;
            }

            Walk(next + 1, used);
            var meld = candidates[next].Cards;
            if (!used.Overlaps(meld) && meld.Intersect(eaten).Count <= 1)
            {
                Walk(next + 1, used.Union(meld));
            }
        }

        Walk(0, CardSet.Empty);
        return found;
    }
}
