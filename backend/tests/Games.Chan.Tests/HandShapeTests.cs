namespace Games.Chan.Tests;

/// <summary>Worked hands for the winning shape (docs/HOP-DONG-CHAN.md §12.2, help pictures IMG-HD3/HD4, IMG-CU1…7).</summary>
public sealed class HandShapeTests
{
    private static Face[] Faces(params int[] values) => values.Select(value => new Face(value)).ToArray();

    [Fact]
    public void Ten_same_pairs_win()
    {
        // Thập Thành: ten same pairs (IMG-CU5).
        var hand = Faces(0, 0, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13, 14, 14, 20, 20, 23, 23, 24, 24);
        Assert.Equal(10, HandShape.MostSamePairs(hand));
        Assert.True(HandShape.IsWin(LaidPairs.None, hand));
    }

    [Fact]
    public void Six_same_pairs_and_four_rank_pairs_win_but_five_and_five_do_not()
    {
        // 6 chắn: 2M 3C 4S ChiChi 7C 5M; 4 cạ: 6M-6C 7M-7S 8M-8S 9C-9S.
        var six = Faces(0, 0, 9, 9, 18, 18, 24, 24, 13, 13, 3, 3, 4, 12, 5, 21, 6, 22, 15, 23);
        Assert.True(HandShape.IsWin(LaidPairs.None, six));

        // The last same pair broken into a rank pair: 5M-5C.
        var five = Faces(0, 0, 9, 9, 18, 18, 24, 24, 13, 13, 3, 11, 4, 12, 5, 21, 6, 22, 15, 23);
        Assert.Equal(5, HandShape.MostSamePairs(five));
        Assert.False(HandShape.IsWin(LaidPairs.None, five));
    }

    [Fact]
    public void A_card_left_over_is_no_win()
    {
        // Bát Vạn, Bát Sách, Bát Văn and a lone Cửu Văn: three of rank 8 and one of rank 9 never pair up.
        var hand = Faces(0, 0, 9, 9, 18, 18, 24, 24, 13, 13, 3, 3, 4, 12, 5, 21, 6, 22, 15, 14);
        Assert.Null(HandShape.MostSamePairs(hand));
        Assert.Empty(HandShape.Arrangements(hand));
        Assert.False(HandShape.IsWin(LaidPairs.None, hand));
    }

    [Fact]
    public void Nineteen_cards_never_win()
    {
        var hand = Faces(0, 0, 9, 9, 18, 18, 24, 24, 13, 13, 3, 3, 4, 12, 5, 21, 6, 22, 15);
        Assert.False(HandShape.IsWin(LaidPairs.None, hand));
    }

    /// <summary>Bạch Thủ (IMG-CU2/3): five same pairs, four rank pairs and one loose card wait on the loose card's twin only.</summary>
    [Fact]
    public void A_lone_wait_waits_on_its_loose_card_only()
    {
        var waiting = Faces(0, 0, 9, 9, 18, 18, 24, 24, 13, 13, 4, 12, 5, 21, 6, 22, 15, 23, 3);
        Assert.Equal([new Face(3)], HandShape.WaitingFor(LaidPairs.None, waiting));
    }

    [Fact]
    public void Three_heads_pair_two_ways()
    {
        // Ba đầu Tam (Tam Vạn, Tam Văn, Tam Sách) and a second Tam Vạn: Tam Vạn chắn + Văn–Sách cạ, or Vạn–Văn + Vạn–Sách.
        var arrangements = HandShape.Arrangements(Faces(1, 9, 17, 1));
        Assert.Equal(2, arrangements.Count);
        Assert.Contains(arrangements, arrangement => arrangement.SamePairs == 1 && arrangement.RankPairs == 1);
        Assert.Contains(arrangements, arrangement => arrangement.SamePairs == 0 && arrangement.RankPairs == 2);
        Assert.Equal(1, HandShape.MostSamePairs(Faces(1, 9, 17, 1)));
    }

    [Fact]
    public void Four_of_a_face_are_two_same_pairs()
    {
        Assert.Equal(2, HandShape.MostSamePairs(Faces(5, 5, 5, 5)));
    }

    [Fact]
    public void Laid_pairs_count_toward_twenty_cards_and_six_same_pairs()
    {
        // Laid: two same pairs and one rank pair (6 cards); loose: 4 same pairs + 3 rank pairs (14 cards).
        var loose = Faces(0, 0, 9, 9, 18, 18, 24, 24, 4, 12, 5, 21, 6, 22);
        Assert.True(HandShape.IsWin(new LaidPairs(SamePairs: 2, RankPairs: 1), loose));
        Assert.False(HandShape.IsWin(new LaidPairs(SamePairs: 1, RankPairs: 2), loose));
        Assert.False(HandShape.IsWin(new LaidPairs(SamePairs: 2, RankPairs: 2), loose));
    }

    [Fact]
    public void Chi_chi_pairs_only_with_itself()
    {
        Assert.Null(HandShape.MostSamePairs(Faces(24, 0)));
        Assert.Null(HandShape.MostSamePairs(Faces(24, 24, 24)));
        Assert.Equal(1, HandShape.MostSamePairs(Faces(24, 24)));
    }

    [Fact]
    public void A_fifth_card_of_a_face_is_refused()
    {
        Assert.Throws<ArgumentException>(() => HandShape.MostSamePairs(Faces(3, 3, 3, 3, 3)));
    }

    [Fact]
    public void Nothing_is_waited_on_with_the_wrong_card_count()
    {
        Assert.Empty(HandShape.WaitingFor(LaidPairs.None, Faces(0, 0)));
    }
}
