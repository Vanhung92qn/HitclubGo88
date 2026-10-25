using static Games.TienLen.Tests.TestCards;

namespace Games.TienLen.Tests;

/// <summary>
/// What may be played on what — the rule sheet's "người tiếp theo phải đánh ra 1 Quân Bài Đơn, Đôi hoặc Xám Cô hay
/// Sảnh,... lớn hơn" and its "Chặt hàng" table. The same comparison is checked against the client's own code over
/// millions of plays in <see cref="ClientCorpusTests"/>; these are the cases a reader can check against the sheet.
/// </summary>
public sealed class BeatsTests
{
    private const string Single3 = "3s";
    private const string Single2 = "2s";
    private const string Pair3 = "3s 3c";
    private const string PairOf2 = "2s 2c";
    private const string Triple3 = "3s 3c 3d";
    private const string TripleOf2 = "2s 2c 2d";
    private const string Straight345 = "3s 4s 5s";
    private const string Straight3456 = "3s 4s 5s 6s";
    private const string Four3 = "3s 3c 3d 3h";
    private const string ThreePairs345 = "3s 3c 4s 4c 5s 5c";
    private const string FourPairs3456 = "3s 3c 4s 4c 5s 5c 6s 6c";

    private const string HighSingle = "2h";
    private const string HighPair = "2d 2h";
    private const string HighTriple = "Ac Ad Ah";
    private const string HighStraight = "Qh Kh Ah";
    private const string FourAces = "As Ac Ad Ah";
    private const string ThreePairsQKA = "Qd Qh Kd Kh Ad Ah";
    private const string FourPairsJQKA = "Jd Jh Qd Qh Kd Kh Ad Ah";

    private static bool Beats(string play, string table) => Combo(play).Beats(Combo(table));

    /// <summary>
    /// The whole rule in one table: the strongest play of each kind against the weakest table of each kind, a single two
    /// and a pair of twos apart. A row beats exactly the columns the sheet gives it:
    /// <list type="bullet">
    /// <item>its own kind (and, for a straight, its own length);</item>
    /// <item>"Ba Đôi Thông chặt được: một cây 2 hoặc Ba Đôi Thông nhỏ hơn";</item>
    /// <item>"Tứ Quý chặt được: một cây 2, Đôi 2, Ba Đôi Thông hoặc Tứ Quý nhỏ hơn";</item>
    /// <item>"Tứ Đôi Thông chặt được: một cây 2, Đôi 2, Ba Đôi Thông, Tứ Quý, hoặc Tứ Đôi Thông nhỏ hơn".</item>
    /// </list>
    /// </summary>
    [Theory]
    //                         single  single2  pair   pair2  triple triple2 run3   run4   four   3pairs 4pairs
    [InlineData(HighSingle,      true,  true,  false, false, false, false, false, false, false, false, false)]
    [InlineData(HighPair,        false, false, true,  true,  false, false, false, false, false, false, false)]
    [InlineData(HighTriple,      false, false, false, false, true,  false, false, false, false, false, false)]
    [InlineData(HighStraight,    false, false, false, false, false, false, true,  false, false, false, false)]
    [InlineData(FourAces,        false, true,  false, true,  false, false, false, false, true,  true,  false)]
    [InlineData(ThreePairsQKA,   false, true,  false, false, false, false, false, false, false, true,  false)]
    [InlineData(FourPairsJQKA,   false, true,  false, true,  false, false, false, false, true,  true,  true)]
    public void A_play_beats_its_own_kind_and_what_the_chop_table_gives_it_and_nothing_else(
        string play,
        bool oneCard,
        bool oneTwo,
        bool pair,
        bool pairOfTwos,
        bool triple,
        bool tripleOfTwos,
        bool straightOfThree,
        bool straightOfFour,
        bool fourOfAKind,
        bool threePairStraights,
        bool fourPairStraights)
    {
        Assert.Equal(oneCard, Beats(play, Single3));
        Assert.Equal(oneTwo, Beats(play, Single2));
        Assert.Equal(pair, Beats(play, Pair3));
        Assert.Equal(pairOfTwos, Beats(play, PairOf2));
        Assert.Equal(triple, Beats(play, Triple3));
        Assert.Equal(tripleOfTwos, Beats(play, TripleOf2));
        Assert.Equal(straightOfThree, Beats(play, Straight345));
        Assert.Equal(straightOfFour, Beats(play, Straight3456));
        Assert.Equal(fourOfAKind, Beats(play, Four3));
        Assert.Equal(threePairStraights, Beats(play, ThreePairs345));
        Assert.Equal(fourPairStraights, Beats(play, FourPairs3456));
    }

    [Theory]
    [InlineData("4s", "3h")]     // a higher rank, whatever the suits
    [InlineData("As", "Kh")]
    [InlineData("2s", "Ah")]
    [InlineData("3c", "3s")]     // the same rank: the suit decides
    [InlineData("3d", "3c")]
    [InlineData("3h", "3d")]
    [InlineData("2h", "2d")]
    public void A_single_beats_a_weaker_single_and_not_the_other_way_round(string stronger, string weaker)
    {
        Assert.True(Beats(stronger, weaker));
        Assert.False(Beats(weaker, stronger));
    }

    [Fact]
    public void A_card_does_not_beat_itself()
    {
        Assert.False(Beats("9h", "9h"));
        Assert.False(Beats("9s 9h", "9s 9h"));
    }

    [Theory]
    [InlineData("4s 4c", "3d 3h")]       // a higher rank
    [InlineData("2s 2c", "Ad Ah")]
    [InlineData("7c 7h", "7s 7d")]       // the same rank: the pair with the heart
    [InlineData("7s 7h", "7c 7d")]
    public void A_pair_beats_a_weaker_pair_by_rank_then_by_its_higher_card(string stronger, string weaker)
    {
        Assert.True(Beats(stronger, weaker));
        Assert.False(Beats(weaker, stronger));
    }

    [Theory]
    [InlineData("4s 4c 4d", "3c 3d 3h")]
    [InlineData("2s 2c 2d", "Ac Ad Ah")]
    public void A_triple_beats_a_triple_of_a_lower_rank(string stronger, string weaker)
    {
        Assert.True(Beats(stronger, weaker));
        Assert.False(Beats(weaker, stronger));
    }

    [Theory]
    [InlineData("4s 4c 4d 4h", "3s 3c 3d 3h")]
    [InlineData("2s 2c 2d 2h", "As Ac Ad Ah")]   // four twos are the highest four of a kind
    public void A_four_of_a_kind_beats_a_four_of_a_kind_of_a_lower_rank(string stronger, string weaker)
    {
        Assert.True(Beats(stronger, weaker));
        Assert.False(Beats(weaker, stronger));
    }

    [Theory]
    [InlineData("4s 5s 6s", "3h 4h 5h")]         // one rank higher
    [InlineData("Qs Ks As", "Jh Qh Kh")]
    [InlineData("3s 4s 5h", "3c 4c 5d")]         // the same ranks: the top card's suit
    [InlineData("3h 4h 5c", "3d 4d 5s")]         // … and only the top card's
    [InlineData("4s 5s 6s 7s 8s", "3h 4h 5h 6h 7h")]
    public void A_straight_beats_a_straight_of_the_same_length_with_a_weaker_top_card(string stronger, string weaker)
    {
        Assert.True(Beats(stronger, weaker));
        Assert.False(Beats(weaker, stronger));
    }

    /// <summary>(Ported from the inherited <c>Sanh_phai_cung_do_dai</c>.)</summary>
    [Fact]
    public void A_straight_never_beats_a_straight_of_another_length()
    {
        Assert.False(Beats("6s 7s 8s 9s", "3s 4s 5s"));
        Assert.False(Beats("6s 7s 8s", "3s 4s 5s 6c"));
        Assert.True(Beats("6s 7s 8s", "3s 4s 5s"));
    }

    [Theory]
    [InlineData("4s 4c 5s 5c 6s 6c", "3s 3c 4d 4h 5d 5h")]                     // "Ba Đôi Thông nhỏ hơn"
    [InlineData("Qs Qc Ks Kc As Ac", "Js Jc Qd Qh Kd Kh")]
    [InlineData("4s 4c 5s 5c 6s 6c 7s 7c", "3s 3c 4d 4h 5d 5h 6d 6h")]         // "Tứ Đôi Thông nhỏ hơn"
    public void Pair_straights_beat_smaller_pair_straights_of_the_same_length(string stronger, string weaker)
    {
        Assert.True(Beats(stronger, weaker));
        Assert.False(Beats(weaker, stronger));
    }

    /// <summary>
    /// Owner decision 2026-10-09: pair-straights of the same ranks compare by their highest card, the standard rule. The
    /// client compares the LOWER card of its top pair (DemLa_CardLib.ts:331-333, 343-345) and so cannot send the first
    /// play of each pair below; the rules accept it all the same.
    /// </summary>
    [Theory]
    [InlineData("10c 10h Jd Jh Qc Qh", "10s 10d Js Jc Qs Qd")]                 // Q♥ beats Q♦; the client would want Q♣ above Q♦
    [InlineData("10d 10h Jd Jh Qd Qh", "10s 10c Js Jc Qs Qc")]                 // both queens higher: the client agrees
    [InlineData("8d 8h 9s 9c 10d 10h Jc Jh", "8s 8c 9d 9h 10s 10c Js Jd")]
    public void Pair_straights_of_the_same_ranks_are_decided_by_their_highest_card(string stronger, string weaker)
    {
        Assert.True(Beats(stronger, weaker));
        Assert.False(Beats(weaker, stronger));
    }

    /// <summary>"Ba Đôi Thông chặt được: một cây 2 hoặc Ba Đôi Thông nhỏ hơn."</summary>
    [Fact]
    public void Three_pair_straights_chop_one_two_of_any_suit_and_nothing_else_of_another_kind()
    {
        foreach (var two in (string[])["2s", "2c", "2d", "2h"])
        {
            Assert.True(Beats(ThreePairs345, two));
            Assert.False(Beats(two, ThreePairs345));
        }

        Assert.False(Beats(ThreePairsQKA, "2s 2c"));           // not a pair of twos
        Assert.False(Beats(ThreePairsQKA, "2s 2c 2d"));
        Assert.False(Beats(ThreePairsQKA, "Ah"));              // an ace is not a two
        Assert.False(Beats(ThreePairsQKA, "3s 3c 3d 3h"));
        Assert.False(Beats(ThreePairsQKA, "3s 4s 5s 6s 7s 8s"));   // six cards too, but a straight
    }

    /// <summary>"Tứ Quý chặt được: một cây 2, Đôi 2, Ba Đôi Thông hoặc Tứ Quý nhỏ hơn."</summary>
    [Fact]
    public void A_four_of_a_kind_chops_one_two_a_pair_of_twos_and_three_pair_straights_whatever_its_rank()
    {
        Assert.True(Beats(Four3, "2h"));
        Assert.True(Beats(Four3, "2d 2h"));
        Assert.True(Beats(Four3, ThreePairsQKA));

        Assert.False(Beats(Four3, "2c 2d 2h"));                // nothing chops three twos
        Assert.False(Beats(Four3, "Ah"));
        Assert.False(Beats(Four3, "Ad Ah"));
        Assert.False(Beats(Four3, "4s 5s 6s 7s"));             // four cards too, but a straight
        Assert.False(Beats(FourAces, FourPairs3456));          // and it does not chop four pair-straights
    }

    /// <summary>"Tứ Đôi Thông chặt được: một cây 2, Đôi 2, Ba Đôi Thông, Tứ Quý, hoặc Tứ Đôi Thông nhỏ hơn."</summary>
    [Fact]
    public void Four_pair_straights_chop_one_two_a_pair_of_twos_three_pair_straights_and_a_four_of_a_kind()
    {
        Assert.True(Beats(FourPairs3456, "2h"));
        Assert.True(Beats(FourPairs3456, "2d 2h"));
        Assert.True(Beats(FourPairs3456, ThreePairsQKA));      // any three pair-straights, higher ranks included
        Assert.True(Beats(FourPairs3456, FourAces));
        Assert.True(Beats(FourPairs3456, "2s 2c 2d 2h"));      // four twos are a four of a kind

        Assert.False(Beats(FourPairs3456, "2c 2d 2h"));
        Assert.False(Beats(FourPairs3456, "Ah"));
        Assert.False(Beats(FourPairs3456, "7s 8s 9s 10s Js Qs Ks As"));   // eight cards too, but a straight
    }

    /// <summary>
    /// The three corners that look wrong and are the rule — the sheet's table and the client's code agree on each
    /// (DemLa_CardLib.ts:171-177, 180-186, 189). (Ported from the inherited <c>Ba_di_thuong_cua_luat_chat</c>.)
    /// </summary>
    [Fact]
    public void The_three_corners_of_the_chop_table()
    {
        // 1. Three pair-straights chop one two but not a pair of twos.
        Assert.True(Beats(ThreePairs345, "2h"));
        Assert.False(Beats(ThreePairs345, "2d 2h"));

        // 2. A four of a kind does not chop four pair-straights …
        Assert.False(Beats("Ks Kc Kd Kh", FourPairs3456));

        // 3. … and four pair-straights chop a four of a kind.
        Assert.True(Beats(FourPairs3456, "Ks Kc Kd Kh"));
    }

    [Theory]
    [InlineData("3s 3c", "3d")]                // more cards of the same rank do not beat fewer
    [InlineData("3d", "3s 3c")]
    [InlineData("4s 4c 4d", "3s 3c")]
    [InlineData("4s 4c", "3s 3c 3d")]
    [InlineData("4s 5s 6s", "3s 3c 3d")]       // three cards each, different kinds
    [InlineData("4s 4c 4d", "3s 4s 5s")]
    [InlineData("3s 4s 5s 6s 7s 8s", "3c 3d 4c 4d 5c 5d")]
    public void Different_kinds_never_beat_each_other_outside_the_chop_table(string play, string table) =>
        Assert.False(Beats(play, table));
}
