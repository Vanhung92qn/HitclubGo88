using static Games.TienLen.Tests.TestCards;

namespace Games.TienLen.Tests;

/// <summary>
/// The card model: the client's encoding (MauBinh_CardLib.ts:46-52, 67-69) and the rule sheet's two orders — "Độ lớn các
/// quân bài được sắp xếp theo thứ tự 3, 4, 5, 6, 7, 8, 9, 10, J, Q, K, A, 2" and "Bích ♠ &lt; Chuồn ♣ &lt; Rô ♦ &lt; Cơ ♥".
/// Expected values are literals read off the client's code, never computed by the code under test.
/// </summary>
public sealed class CardTests
{
    /// <summary>
    /// <c>decodeCard</c>: <c>S = code % 4 + 1</c> (1 "B" bích ♠, 2 "T" tép ♣, 3 "R" rô ♦, 4 "C" cơ ♥) and
    /// <c>N = floor(code / 4) + 1</c>, then N 1 → 14 (the ace) and N 2 → 15 (the two). The rows are the corners of the
    /// client's table and one card of each kind in between.
    /// </summary>
    [Theory]
    [InlineData(0, 14, Suit.Spades)]     // A♠
    [InlineData(3, 14, Suit.Hearts)]     // A♥
    [InlineData(4, 15, Suit.Spades)]     // 2♠
    [InlineData(7, 15, Suit.Hearts)]     // 2♥
    [InlineData(8, 3, Suit.Spades)]      // 3♠
    [InlineData(9, 3, Suit.Clubs)]       // 3♣
    [InlineData(10, 3, Suit.Diamonds)]   // 3♦
    [InlineData(11, 3, Suit.Hearts)]     // 3♥
    [InlineData(12, 4, Suit.Spades)]     // 4♠
    [InlineData(37, 10, Suit.Clubs)]     // 10♣
    [InlineData(42, 11, Suit.Diamonds)]  // J♦
    [InlineData(47, 12, Suit.Hearts)]    // Q♥
    [InlineData(48, 13, Suit.Spades)]    // K♠
    [InlineData(51, 13, Suit.Hearts)]    // K♥
    public void A_code_is_the_clients_face_times_four_plus_suit_with_ace_and_two_above_the_king(int code, int rank, Suit suit)
    {
        var card = new Card(code);

        Assert.Equal(code, card.Code);
        Assert.Equal(rank, card.Rank);
        Assert.Equal(suit, card.Suit);
        Assert.Equal(card, Card.Of(rank, suit));
    }

    [Fact]
    public void The_52_codes_are_52_different_cards_and_come_back_from_rank_and_suit()
    {
        var cards = Enumerable.Range(0, Card.DeckSize).Select(code => new Card(code)).ToList();

        Assert.Equal(Card.DeckSize, cards.Select(c => (c.Rank, c.Suit)).Distinct().Count());
        Assert.All(cards, c => Assert.InRange(c.Rank, 3, 15));
        Assert.All(cards, c => Assert.Equal(c.Code, Card.Of(c.Rank, c.Suit).Code));
        Assert.All(cards, c => Assert.Equal(c, Card.FromOrder(c.Order)));
        Assert.Equal(Enumerable.Range(0, Card.DeckSize), cards.Select(c => c.Order).Order());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(52)]
    [InlineData(int.MaxValue)]
    public void A_code_outside_0_to_51_is_no_card(int code) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new Card(code));

    [Theory]
    [InlineData(2)]
    [InlineData(16)]
    public void A_rank_outside_3_to_15_is_no_card(int rank) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Card.Of(rank, Suit.Spades));

    /// <summary>"Độ lớn các quân bài được sắp xếp theo thứ tự 3, 4, 5, 6, 7, 8, 9, 10, J, Q, K, A, 2. Trong đó nhỏ nhất là lá 3 và lớn nhất là lá 2."</summary>
    [Fact]
    public void Ranks_run_3_4_5_6_7_8_9_10_J_Q_K_A_2_from_weakest_to_strongest()
    {
        string[] written = ["3h", "4s", "5h", "6s", "7h", "8s", "9h", "10s", "Jh", "Qs", "Kh", "As", "Ah", "2s"];
        var cards = written.Select(CardOf).ToList();

        for (var i = 1; i < cards.Count; i++)
        {
            Assert.True(cards[i] > cards[i - 1], $"{cards[i]} must be above {cards[i - 1]}");
            Assert.True(cards[i - 1] < cards[i]);
        }
    }

    /// <summary>
    /// The ace and the two have the SMALLEST codes (0–3 and 4–7) and are the strongest ranks: comparing raw codes gives the
    /// opposite answer. (Ported from the inherited <c>Heo_va_At_manh_nhat_du_ordinal_nho_nhat</c>.)
    /// </summary>
    [Fact]
    public void The_two_and_the_ace_are_strongest_although_their_codes_are_the_smallest()
    {
        var threeOfHearts = CardOf("3h");
        var aceOfSpades = CardOf("As");
        var twoOfSpades = CardOf("2s");

        Assert.True(threeOfHearts.Code > twoOfSpades.Code && twoOfSpades.Code > aceOfSpades.Code, "premise: the codes run the other way");
        Assert.True(aceOfSpades > threeOfHearts);
        Assert.True(twoOfSpades > aceOfSpades);
        Assert.False(threeOfHearts > twoOfSpades);
    }

    /// <summary>"Độ lớn về chất được sắp xếp như sau: Bích ♠ &lt; Chuồn ♣ &lt; Rô ♦ &lt; Cơ ♥."</summary>
    [Fact]
    public void Within_a_rank_spades_are_below_clubs_below_diamonds_below_hearts()
    {
        Assert.True(CardOf("9s") < CardOf("9c"));
        Assert.True(CardOf("9c") < CardOf("9d"));
        Assert.True(CardOf("9d") < CardOf("9h"));
        // The rank comes first: the weakest ten is above the strongest nine.
        Assert.True(CardOf("10s") > CardOf("9h"));
        Assert.True(CardOf("9h") >= CardOf("9h") && CardOf("9h") <= CardOf("9h"));
    }

    [Fact]
    public void The_deck_in_order_starts_at_the_three_of_spades_and_ends_at_the_two_of_hearts()
    {
        Assert.Equal(0, CardOf("3s").Order);
        Assert.Equal(1, CardOf("3c").Order);
        Assert.Equal(4, CardOf("4s").Order);
        Assert.Equal(44, CardOf("As").Order);
        Assert.Equal(51, CardOf("2h").Order);
        Assert.Equal(CardOf("3s"), Card.ThreeOfSpades);
        Assert.Equal(8, Card.ThreeOfSpades.Code);
    }

    /// <summary>"13 lá bài cùng màu ♠♣ hoặc ♥♦": spades and clubs are black, diamonds and hearts red.</summary>
    [Fact]
    public void Diamonds_and_hearts_are_red_spades_and_clubs_black()
    {
        Assert.False(CardOf("2s").IsRed);
        Assert.False(CardOf("2c").IsRed);
        Assert.True(CardOf("2d").IsRed);
        Assert.True(CardOf("2h").IsRed);
        Assert.True(CardOf("2h").IsTwo);
        Assert.False(CardOf("Ah").IsTwo);
    }

    [Fact]
    public void A_card_prints_as_its_rank_and_suit()
    {
        Assert.Equal("3♠", CardOf("3s").ToString());
        Assert.Equal("10♣", CardOf("10c").ToString());
        Assert.Equal("J♦", CardOf("Jd").ToString());
        Assert.Equal("Q♥", CardOf("Qh").ToString());
        Assert.Equal("K♠", CardOf("Ks").ToString());
        Assert.Equal("A♥", CardOf("Ah").ToString());
        Assert.Equal("2♦", CardOf("2d").ToString());
    }
}
