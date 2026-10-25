using static Games.TienLen.Tests.TestCards;

namespace Games.TienLen.Tests;

/// <summary>
/// The seven playable shapes, sentence by sentence of the rule sheet's "KHÁI NIỆM VỀ QUÂN BÀI VÀ TỔ HỢP BÀI". The same
/// classification is checked against the client's own code over hundreds of thousands of card sets in
/// <see cref="ClientCorpusTests"/>; these are the cases a reader can check by eye.
/// </summary>
public sealed class CombinationTests
{
    private static CombinationKind? KindOf(string cards) => Combination.Classify(Cards(cards))?.Kind;

    /// <summary>"Quân Bài Đơn: Là 1 quân bài bất kỳ trong 52 quân bài."</summary>
    [Fact]
    public void Any_one_of_the_52_cards_is_a_single()
    {
        foreach (var card in CardSet.FullDeck)
        {
            var single = Combination.Classify(CardSet.Of(card));

            Assert.NotNull(single);
            Assert.Equal(CombinationKind.SingleCard, single.Kind);
            Assert.Equal(card, single.Top);
            Assert.Equal(1, single.Length);
        }
    }

    /// <summary>"Đôi: Là 2 quân bài giống nhau không phân biệt về chất."</summary>
    [Theory]
    [InlineData("3s 3c")]
    [InlineData("9d 9h")]
    [InlineData("As Ah")]
    [InlineData("2s 2h")]   // a pair of twos is a pair
    public void Two_cards_of_one_rank_are_a_pair(string cards) =>
        Assert.Equal(CombinationKind.Pair, KindOf(cards));

    /// <summary>"Xám: 3 quân bài giống nhau."</summary>
    [Theory]
    [InlineData("3s 3c 3d")]
    [InlineData("Kc Kd Kh")]
    [InlineData("2s 2c 2h")]   // three twos are a plain triple
    public void Three_cards_of_one_rank_are_a_triple(string cards) =>
        Assert.Equal(CombinationKind.Triple, KindOf(cards));

    [Theory]
    [InlineData("3s 3c 3d 3h")]
    [InlineData("Js Jc Jd Jh")]
    [InlineData("2s 2c 2d 2h")]   // four twos are a plain four of a kind
    public void The_four_cards_of_one_rank_are_a_four_of_a_kind(string cards) =>
        Assert.Equal(CombinationKind.FourOfAKind, KindOf(cards));

    /// <summary>
    /// "Sảnh: là sự sắp xếp các quân bài liên tiếp nhau … Sảnh ngắn nhất là 3-4-5, sảnh dài nhất là 3, 4, 5, 6, 7, 8, 9, 10,
    /// J, Q, K, A (Sảnh rồng)."
    /// </summary>
    [Theory]
    [InlineData("3s 4c 5d")]                                // the shortest
    [InlineData("3h 4h 5h")]
    [InlineData("Qs Kd Ah")]                                // the ace on top
    [InlineData("9s 10c Jd Qh")]
    [InlineData("5s 6s 7c 8d 9h 10s Jc")]
    [InlineData("3s 4c 5d 6h 7s 8c 9d 10h Js Qc Kd Ah")]    // the longest: twelve cards, 3 to A
    public void Three_or_more_cards_of_consecutive_ranks_are_a_straight(string cards)
    {
        var straight = Combination.Classify(Cards(cards));

        Assert.NotNull(straight);
        Assert.Equal(CombinationKind.Straight, straight.Kind);
        Assert.Equal(Cards(cards).Count, straight.Length);
    }

    /// <summary>"(Lưu ý: K-A-2 không phải là sảnh)": a two is never in a straight, and the ace does not go round to the three.</summary>
    [Theory]
    [InlineData("Ks Ac 2d")]
    [InlineData("Qs Kc Ad 2h")]
    [InlineData("As 2c 3d")]
    [InlineData("2s 3c 4d")]
    [InlineData("3s 4c 5d 6h 7s 8c 9d 10h Js Qc Kd Ah 2s")]   // thirteen cards, 3 to 2
    public void A_run_that_reaches_the_two_or_goes_round_is_not_a_straight(string cards) =>
        Assert.Null(KindOf(cards));

    [Theory]
    [InlineData("3s 4c")]              // too short
    [InlineData("Ks Ac")]
    [InlineData("3s 4c 6d")]           // a gap
    [InlineData("3s 4c 5d 7h")]
    [InlineData("3s 4c 4d 5h")]        // a rank twice
    [InlineData("3s 3c 4d")]
    [InlineData("3s 3c 5d")]           // three cards over three ranks, one of them missing
    [InlineData("3s 5c 5d")]
    [InlineData("3s 3c 5d 6h")]
    [InlineData("3s 3c 3d 4h")]
    [InlineData("3s 3c 4d 4h")]        // two pairs
    [InlineData("3s 3c 3d 4h 4s")]     // a full house
    [InlineData("3s 9c")]
    [InlineData("3s 9c Kd")]
    public void Cards_that_make_no_shape_are_not_a_combination(string cards) =>
        Assert.Null(KindOf(cards));

    [Fact]
    public void No_cards_are_not_a_combination() =>
        Assert.Null(Combination.Classify(CardSet.Empty));

    /// <summary>"Ba Đôi Thông: Là 3 đôi liên tiếp. Ví dụ: Đôi 3 - Đôi 4 - Đôi 5."</summary>
    [Theory]
    [InlineData("3s 3c 4d 4h 5s 5c")]   // the sheet's example
    [InlineData("9s 9h 10c 10d Js Jc")]
    [InlineData("Qs Qc Kd Kh As Ah")]   // the highest: the ace on top
    public void Three_pairs_of_consecutive_ranks_are_three_pair_straights(string cards) =>
        Assert.Equal(CombinationKind.ThreePairStraight, KindOf(cards));

    /// <summary>"Tứ Đôi Thông: là 4 đôi liên tiếp."</summary>
    [Theory]
    [InlineData("3s 3c 4d 4h 5s 5c 6d 6h")]
    [InlineData("Js Jh Qs Qc Kd Kh As Ah")]   // the highest
    public void Four_pairs_of_consecutive_ranks_are_four_pair_straights(string cards) =>
        Assert.Equal(CombinationKind.FourPairStraight, KindOf(cards));

    /// <summary>"(Lưu ý: KK-AA-22 không phải là Ba Đôi Thông)", "(QQ-KK-AA-22 không phải là Tứ Đôi Thông)".</summary>
    [Theory]
    [InlineData("Ks Kc As Ac 2s 2c")]
    [InlineData("Qs Qc Ks Kc As Ac 2s 2c")]
    [InlineData("As Ac 2s 2c 3s 3c")]
    public void Pairs_that_reach_the_twos_are_not_pair_straights(string cards) =>
        Assert.Null(KindOf(cards));

    /// <summary>
    /// Two pairs in a row are nothing; five and six are not playable either — the client has no shape for them
    /// (DemLa_CardLib.ts has only isThreePairsStraight and isFourPairsStraight) and the sheet lists them as instant wins.
    /// (Ported from the inherited <c>Nam_va_sau_doi_thong_KHONG_phai_bo_danh_duoc</c>.)
    /// </summary>
    [Theory]
    [InlineData("3s 3c 4s 4c")]
    [InlineData("3s 3c 4s 4c 5s 5c 6s 6c 7s 7c")]
    [InlineData("3s 3c 4s 4c 5s 5c 6s 6c 7s 7c 8s 8c")]
    public void Two_five_and_six_pairs_in_a_row_are_not_playable(string cards) =>
        Assert.Null(KindOf(cards));

    [Theory]
    [InlineData("3s 3c 4s 4c 6s 6c")]          // a gap between the pairs
    [InlineData("3s 3c 4s 4c 5s 6c")]          // the last two cards are no pair
    [InlineData("3s 3c 3d 4s 4c 5s")]          // six cards of three ranks, not two each
    [InlineData("3s 3c 3d 3h 4s 4c 5s 5c")]    // eight cards of three ranks
    [InlineData("3s 3c 4s 4c 5s 5c 6s")]       // seven cards
    public void Pairs_that_are_not_exactly_three_or_four_in_a_row_are_not_pair_straights(string cards) =>
        Assert.Null(KindOf(cards));

    [Fact]
    public void A_combination_knows_its_top_card_and_whether_it_is_a_bomb()
    {
        Assert.Equal(CardOf("5h"), Combo("3s 4c 5h").Top);
        Assert.Equal(CardOf("9h"), Combo("9s 9h").Top);
        Assert.Equal(CardOf("5c"), Combo("3s 3c 4d 4h 5s 5c").Top);

        Assert.True(Combo("3s 3c 4d 4h 5s 5c").IsBomb);
        Assert.True(Combo("7s 7c 7d 7h").IsBomb);
        Assert.True(Combo("3s 3c 4d 4h 5s 5c 6d 6h").IsBomb);
        Assert.False(Combo("2h").IsBomb);
        Assert.False(Combo("2s 2h").IsBomb);
        Assert.False(Combo("2s 2c 2h").IsBomb);
        Assert.False(Combo("3s 4c 5h").IsBomb);
    }

    [Fact]
    public void Two_combinations_of_the_same_cards_are_equal()
    {
        Assert.Equal(Combo("3s 4c 5h"), Combo("5h 3s 4c"));
        Assert.NotEqual(Combo("3s 4c 5h"), Combo("3s 4c 5d"));
    }
}
