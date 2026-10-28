using static Games.XiTo.Tests.TestCards;

namespace Games.XiTo.Tests;

public sealed class HandTests
{
    [Fact]
    public void Every_five_of_the_32_cards_is_judged_and_no_two_hands_of_one_deal_are_equal()
    {
        // Counted by hand for a deck of 8 faces × 4 suits (docs/THIET-KE-XI-TO.md §7): every hand is somewhere, once.
        var expected = new Dictionary<HandKind, int>
        {
            [HandKind.StraightFlush] = 4 * 4,                       // tops J, Q, K, A × 4 suits
            [HandKind.FourOfAKind] = 8 * 28,
            [HandKind.FullHouse] = 8 * 4 * 7 * 6,
            [HandKind.Flush] = (56 * 4) - 16,                       // C(8,5) × 4 less the straight flushes
            [HandKind.Straight] = (4 * 1024) - 16,                  // 4 runs × 4^5 less the straight flushes
            [HandKind.Triple] = 8 * 4 * 21 * 16,
            [HandKind.TwoPair] = 28 * 36 * 24,
            [HandKind.Pair] = 8 * 6 * 35 * 64,
            [HandKind.HighCard] = (56 - 4) * (1024 - 4),
        };
        var counted = new Dictionary<HandKind, int>();

        // Two hands of one strength must hold one same card — the card whose suit decides —, so they are never dealt
        // together: within a deal no two hands are equal.
        var decidingCard = new Dictionary<long, Card>();
        var hands = 0;
        var shared = 0;
        var royals = 0;
        foreach (var cards in EveryFive())
        {
            var hand = new Hand(cards);
            hands++;
            counted[hand.Kind] = counted.GetValueOrDefault(hand.Kind) + 1;
            if (decidingCard.TryGetValue(hand.Key, out var card))
            {
                Assert.True(card == hand.Ordered[0], $"{hand} is as strong as a hand it shares no card with");
                shared++;
            }
            else
            {
                decidingCard.Add(hand.Key, hand.Ordered[0]);
            }

            Assert.InRange(hand.Key, 0, (1L << 53) - 1);
            royals += hand.Label == Hand.RoyalLabel ? 1 : 0;
            Assert.Equal(hand.Label == Hand.RoyalLabel ? 8 : hand.Label, (int)hand.Kind);
        }

        Assert.Equal(201_376, hands);
        Assert.Equal(expected, counted);
        Assert.Equal(4, royals);
        Assert.True(shared > 0, "the check saw no two hands of one strength: it proved nothing");
    }

    [Fact]
    public void The_kinds_rank_as_the_rule_sheet_lists_them_a_full_house_above_a_flush()
    {
        // lc_xito.png, strongest first; its own examples where they are cards of the 32.
        string[] strongestFirst =
        [
            "10♦ J♦ Q♦ K♦ A♦",  // Sảnh Rồng — the highest straight flush
            "7♦ 8♦ 9♦ 10♦ J♦",  // Thùng phá sảnh
            "7♥ 7♦ 7♣ 7♠ 8♥",   // Tứ quý
            "9♥ 9♦ 9♠ 8♣ 8♥",   // Cù lũ
            "7♥ 8♥ 9♥ J♥ K♥",   // Thùng (the sheet: 4♥ 6♥ 7♥ 8♥ 9♥)
            "9♠ 10♦ J♥ Q♣ K♥",  // Sảnh (the sheet: 5♠ 6♦ 7♥ 8♣ 9♥)
            "A♥ A♦ A♠ 7♣ 8♦",   // Xám
            "Q♥ Q♠ K♥ K♦ 7♣",   // Thú
            "A♥ A♣ K♠ Q♦ J♣",   // Đôi
            "A♠ K♥ Q♦ J♣ 9♠",   // Mậu thầu
        ];
        var hands = strongestFirst.Select(H).ToArray();
        Assert.Equal(
            [HandKind.StraightFlush, HandKind.StraightFlush, HandKind.FourOfAKind, HandKind.FullHouse, HandKind.Flush, HandKind.Straight, HandKind.Triple, HandKind.TwoPair, HandKind.Pair, HandKind.HighCard],
            hands.Select(h => h.Kind));
        Assert.Equal([9, 8, 7, 6, 5, 4, 3, 2, 1, 0], hands.Select(h => h.Label));
        for (var i = 1; i < hands.Length; i++)
        {
            Assert.True(hands[i - 1].Key > hands[i].Key, $"{hands[i - 1]} must beat {hands[i]}");
        }
    }

    [Fact]
    public void The_ace_ends_a_run_and_never_starts_one()
    {
        Assert.Equal(HandKind.HighCard, H("A♠ 7♥ 8♦ 9♣ 10♠").Kind);
        Assert.Equal(HandKind.Flush, H("A♠ 7♠ 8♠ 9♠ 10♠").Kind);
        Assert.Equal(HandKind.Straight, H("10♠ J♥ Q♦ K♣ A♠").Kind);
        Assert.Equal(HandKind.Straight, H("7♠ 8♥ 9♦ 10♣ J♠").Kind);
        Assert.True(H("10♣ J♥ Q♦ K♣ A♣").Key > H("9♠ 10♠ J♥ Q♦ K♠").Key);
        Assert.True(H("8♣ 9♥ 10♦ J♣ Q♣").Key > H("7♠ 8♠ 9♥ 10♦ J♠").Key);
    }

    [Fact]
    public void Faces_decide_first_in_the_order_they_matter_and_only_then_a_suit()
    {
        // The pair, then the odd cards from the highest down — the spade loses to a better face.
        Assert.True(H("9♣ 9♦ A♣ 8♦ 7♣").Key > H("9♠ 9♥ K♠ Q♠ J♠").Key);
        // Two pairs: the higher pair, then the lower, then the fifth card ("lá thứ 5 sẽ được xét đến").
        Assert.True(H("K♣ K♦ 8♣ 8♦ 7♣").Key > H("Q♠ Q♥ J♠ J♥ A♠").Key);
        Assert.True(H("K♣ K♦ 9♣ 9♦ 7♣").Key > H("K♠ K♥ 8♠ 8♥ A♠").Key);
        Assert.True(H("K♣ K♦ 9♣ 9♦ A♣").Key > H("K♠ K♥ 9♠ 9♥ Q♠").Key);
        // A full house by its three, then its pair (the sheet: "so sánh từ 3 con sau đó đến đôi").
        Assert.True(H("10♣ 10♦ 10♥ 7♣ 7♦").Key > H("9♠ 9♥ 9♦ A♠ A♥").Key);
        // A flush by its highest card, then the next ("so sánh độ lớn của lá bài lớn nhất, sau đó đến các lá bài tiếp theo").
        Assert.True(H("7♣ 8♣ 9♣ J♣ A♣").Key > H("7♠ 8♠ 10♠ Q♠ K♠").Key);
        Assert.True(H("7♣ 8♣ 10♣ J♣ A♣").Key > H("7♠ 8♠ 9♠ J♠ A♠").Key);
    }

    [Fact]
    public void Faces_equal_all_along_the_suit_of_the_card_that_matters_most_decides()
    {
        // "Chỉ sử dụng phần chất để so sánh khi mà phần số … là giống nhau"; ♠ > ♥ > ♦ > ♣.
        Assert.True(H("K♠ K♣ 9♣ 8♦ 7♣").Key > H("K♥ K♦ 9♦ 8♣ 7♦").Key);       // the pair's best card: K♠ over K♥
        Assert.True(H("A♠ K♣ Q♣ J♣ 9♣").Key > H("A♥ K♠ Q♠ J♠ 9♠").Key);       // the highest card: A♠ over A♥
        Assert.True(H("7♦ 8♦ 9♦ J♦ K♦").Key > H("7♣ 8♣ 9♣ J♣ K♣").Key);       // a flush: ♦ over ♣
        Assert.True(H("9♠ 10♣ J♣ Q♣ K♥").Key > H("9♥ 10♠ J♠ Q♠ K♦").Key);     // a run: its top card, K♥ over K♦
        Assert.True(H("Q♠ Q♣ J♥ J♦ 7♣").Key > H("Q♥ Q♦ J♠ J♣ 7♦").Key);       // two pairs: the higher pair's best card
    }

    [Fact]
    public void A_hand_is_five_different_cards()
    {
        Assert.Throws<ArgumentException>(() => new Hand(Cs("A♠ K♠ Q♠ J♠")));
        Assert.Throws<ArgumentException>(() => new Hand(Cs("A♠ A♠ Q♠ J♠ 10♠")));
    }
}
