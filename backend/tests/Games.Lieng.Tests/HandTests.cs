using static Games.Lieng.Tests.TestCards;

namespace Games.Lieng.Tests;

/// <summary>
/// The rule sheet's "THỨ HẠNG CÁC BỘ BÀI TRONG LIÊNG" (lc_lieng.png) and the owner's decisions of 2026-10-26
/// (docs/THIET-KE-LIENG.md §3, L1–L2), one example each.
/// </summary>
public sealed class HandTests
{
    [Theory]
    [InlineData("5♠ 5♥ 5♦", HandKind.Triple, 12)]          // "Ví dụ: Xám 5 bao gồm 5♠ 5♥ 5♦"
    [InlineData("Q♦ K♦ A♦", HandKind.Straight, 11)]        // "Liêng cao nhất là Q♦ K♦ A♦"
    [InlineData("A♥ 2♦ 3♠", HandKind.Straight, 11)]        // "liêng thấp nhất là A♥ 2♦ 3♠"
    [InlineData("2♠ 3♣ 4♦", HandKind.Straight, 11)]
    [InlineData("J♥ Q♦ K♥", HandKind.Straight, 11)]        // L1: a straight, as the client labels it — not the sheet's "Ảnh" example
    [InlineData("10♠ J♣ Q♦", HandKind.Straight, 11)]
    [InlineData("K♠ A♠ 2♠", HandKind.Points, 3)]           // K-A-2 is no straight: 0 + 1 + 2
    [InlineData("J♦ J♠ Q♣", HandKind.Pictures, 10)]        // three pictures, a pair among them
    [InlineData("K♦ K♥ J♠", HandKind.Pictures, 10)]
    [InlineData("10♠ 10♣ K♦", HandKind.Points, 0)]         // a ten is no picture
    [InlineData("4♠ 5♣ 9♦", HandKind.Points, 8)]
    [InlineData("A♠ A♣ 8♦", HandKind.Points, 0)]           // a pair counts its points, nothing more (L2)
    [InlineData("A♠ 2♣ 6♦", HandKind.Points, 9)]
    public void A_hand_is_judged_as_the_rule_sheet_and_the_client_label_it(string cards, HandKind kind, int label)
    {
        var hand = H(cards);

        Assert.Equal(kind, hand.Kind);
        Assert.Equal(label, hand.Label);
    }

    [Fact]
    public void A_triple_beats_a_straight_beats_pictures_beats_points()
    {
        Assert.True(Hand.Compare(H("2♠ 2♣ 2♥"), H("Q♦ K♦ A♦")) > 0);
        Assert.True(Hand.Compare(H("A♠ 2♣ 3♠"), H("K♦ K♥ Q♦")) > 0);
        Assert.True(Hand.Compare(H("J♠ J♣ Q♠"), H("A♦ 2♦ 6♦")) > 0);
    }

    [Fact]
    public void Triples_go_by_rank_two_lowest_ace_highest()
    {
        // "Thứ tự các lá bài bé nhất là 2 và lớn nhất là A."
        Assert.True(Hand.Compare(H("A♠ A♣ A♥"), H("K♦ K♥ K♣")) > 0);
        Assert.True(Hand.Compare(H("3♠ 3♣ 3♥"), H("2♦ 2♥ 2♣")) > 0);
    }

    [Fact]
    public void Straights_go_from_ace_two_three_up_to_queen_king_ace_then_by_the_best_card()
    {
        Assert.True(Hand.Compare(H("Q♠ K♠ A♠"), H("J♦ Q♦ K♦")) > 0);
        Assert.True(Hand.Compare(H("2♠ 3♠ 4♠"), H("A♦ 2♦ 3♦")) > 0);

        // Equal straights: "so đến lá bài có chất cao nhất" — the suit first…
        Assert.True(Hand.Compare(H("3♦ 4♠ 5♠"), H("3♠ 4♥ 5♥")) > 0);

        // …then, both best cards of one suit, the rank.
        Assert.True(Hand.Compare(H("3♠ 4♦ 5♣"), H("3♦ 4♠ 5♠")) > 0);
    }

    [Fact]
    public void Pictures_go_by_the_best_card_suit_first_then_J_Q_K()
    {
        // "so tiếp đến chất cao nhất của bài, nếu bằng nhau thì sẽ so đến quân bài, thứ tự J < Q < K"
        Assert.True(Hand.Compare(H("J♦ J♠ Q♣"), H("K♥ K♣ Q♠")) > 0);
        Assert.True(Hand.Compare(H("Q♦ Q♥ K♠"), H("J♦ J♠ Q♣")) > 0);
    }

    [Fact]
    public void Points_go_by_points_then_by_the_best_card()
    {
        Assert.True(Hand.Compare(H("9♠ 10♠ J♠"), H("4♦ 4♥ 10♦")) > 0);
        Assert.True(Hand.Compare(H("2♦ 3♠ 3♣"), H("4♥ 4♠ 10♣")) > 0);
        Assert.True(Hand.Compare(H("A♥ 7♣ 10♠"), H("2♥ 3♥ 3♣")) > 0);
    }

    [Fact]
    public void Every_hand_of_a_deck_is_judged_and_two_hands_without_a_common_card_are_never_equal()
    {
        var hands = EveryHand().ToList();
        Assert.Equal(22_100, hands.Count);

        var byKind = hands.GroupBy(h => h.Kind).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(52, byKind[HandKind.Triple]);                    // 13 faces × 4
        Assert.Equal(768, byKind[HandKind.Straight]);                 // 12 runs × 4³
        Assert.Equal(144, byKind[HandKind.Pictures]);                 // C(12, 3) − 12 triples − 64 J-Q-K
        Assert.Equal(22_100 - 52 - 768 - 144, byKind[HandKind.Points]);
        Assert.All(hands, h => Assert.InRange(h.Label, 0, 12));

        // A total order: sorted, every neighbour compares the way the order says, and a tie — the same kind, height and
        // best card — is only ever between hands that share that card.
        var sorted = hands.Order(Hand.Strength).ToList();
        for (var i = 1; i < sorted.Count; i++)
        {
            var compared = Hand.Compare(sorted[i - 1], sorted[i]);
            Assert.True(compared <= 0);
            Assert.Equal(-compared, Hand.Compare(sorted[i], sorted[i - 1]));
            if (compared == 0)
            {
                Assert.Contains(sorted[i - 1].BestCard, sorted[i].Cards);
            }
        }

        var highestStraight = sorted.Last(h => h.Kind == HandKind.Straight);
        Assert.Equal((12, C("A♦")), (highestStraight.Height, highestStraight.BestCard));
        Assert.Equal(HandKind.Triple, sorted[^1].Kind);
        Assert.Equal(Card.AceFace, sorted[^1].Cards[0].Face);
    }

    [Fact]
    public void A_hand_is_three_different_cards()
    {
        Assert.Throws<ArgumentException>(() => new Hand([C("A♠"), C("A♠"), C("2♠")]));
        Assert.Throws<ArgumentException>(() => new Hand([C("A♠"), C("2♠")]));
    }
}
