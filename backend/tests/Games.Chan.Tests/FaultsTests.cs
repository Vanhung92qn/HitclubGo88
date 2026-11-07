namespace Games.Chan.Tests;

/// <summary>
/// Every "ăn sai / ăn đúng" pair of the fault pictures (IMG-LC1…6, docs/HOP-DONG-CHAN.md §12.6) against the owner-approved
/// definitions (docs/THIET-KE-CHAN.md §4.7). Faces: 1 Tam Vạn, 9 Tam Văn, 17 Tam Sách; 3 Ngũ Vạn, 11 Ngũ Văn, 19 Ngũ Sách;
/// 4 Lục Vạn, 12 Lục Văn, 20 Lục Sách; 5 Thất Vạn, 13 Thất Văn, 21 Thất Sách.
/// </summary>
public sealed class FaultsTests
{
    private static SeatState Seat(
        int[] hand,
        Skip[]? skips = null,
        EatenPair[]? eats = null,
        DiscardedCard[]? discards = null,
        LaidSet[]? laid = null,
        Face[]? waits = null)
    {
        var used = new int[Face.Count];
        Card Next(int face) => Card.Of(new Face(face), used[face]++);
        return new SeatState
        {
            Hand = [.. hand.Select(Next)],
            Skips = [.. skips ?? []],
            Eats = [.. eats ?? []],
            Discards = [.. discards ?? []],
            Laid = [.. laid ?? []],
            WaitsWhenAteRankPair = [.. waits ?? []],
        };
    }

    private static Face F(int face) => new(face);

    private static Skip SkippedSame(int face) => new(F(face), CouldSamePair: true, CouldRankPair: false);

    private static Skip SkippedRank(int face) => new(F(face), CouldSamePair: false, CouldRankPair: true);

    [Fact]
    public void Hanging_eats_the_pairs_face_with_the_loose_card()
    {
        // Còn chắn Thất Văn trên tay; hạ Thất Sách ăn Thất Văn ⇒ sai. Hạ Thất Văn ăn Thất Văn ⇒ đúng.
        var seat = Seat([13, 13, 21, 0, 0]);
        Assert.Equal([Fault.Hanging], Faults.OnEat(seat, F(21), F(13)));
        Assert.Empty(Faults.OnEat(seat, F(13), F(13)));
        Assert.Equal(FaultWeight.Hanging, Faults.WeightOf(Fault.Hanging));
    }

    [Fact]
    public void Eating_the_fourth_instead_of_claiming_it()
    {
        // Còn chắn Thất Sách (ba lá) trên tay; hạ Thất Sách ăn ⇒ sai (phải chíu).
        Assert.Equal([Fault.AteInsteadOfClaim], Faults.OnEat(Seat([21, 21, 21, 0]), F(21), F(21)));
        Assert.Equal(FaultWeight.Hanging, Faults.WeightOf(Fault.AteInsteadOfClaim));
    }

    [Fact]
    public void Picking_a_rank_pair_out_of_a_rank_pair_or_three_heads()
    {
        // Còn cạ Ngũ (Ngũ Vạn, Ngũ Văn) hoặc ba đầu Ngũ; hạ ăn cạ Ngũ ⇒ sai; ăn chắn ⇒ đúng.
        Assert.Equal([Fault.PickedRankPair], Faults.OnEat(Seat([3, 11, 0, 0]), F(3), F(19)));
        var threeHeads = Seat([3, 11, 19, 0, 0]);
        Assert.Equal([Fault.PickedRankPair], Faults.OnEat(threeHeads, F(11), F(3)));
        Assert.Empty(Faults.OnEat(threeHeads, F(3), F(3)));
        Assert.Equal(FaultWeight.PenaltyIfWin, Faults.WeightOf(Fault.PickedRankPair));
    }

    [Fact]
    public void Breaking_a_same_pair_to_eat_a_rank_pair()
    {
        // Còn chắn Tam Vạn trên tay; xé chắn Tam Vạn ăn cạ (Tam Văn) ⇒ sai.
        Assert.Equal([Fault.BrokeSamePairForRankPair], Faults.OnEat(Seat([1, 1, 0, 0]), F(1), F(9)));
        Assert.Equal(FaultWeight.PenaltyIfWin, Faults.WeightOf(Fault.BrokeSamePairForRankPair));
    }

    [Fact]
    public void Letting_a_same_pair_go_then_eating_it()
    {
        // Không ăn Tam Sách trước, lại ăn chắn Tam Sách sau ⇒ sai. Không bỏ ⇒ đúng.
        Assert.Equal([Fault.SkippedSamePairThenAteIt], Faults.OnEat(Seat([17, 0, 0], skips: [SkippedSame(17)]), F(17), F(17)));
        Assert.Empty(Faults.OnEat(Seat([17, 0, 0]), F(17), F(17)));
    }

    [Fact]
    public void Letting_a_rank_pair_go_then_eating_a_rank_pair_of_its_rank()
    {
        // Tam Văn trước không ăn cạ, lại ăn Tam Sách sau thành cạ ⇒ sai.
        Assert.Equal([Fault.SkippedRankPairThenAteRankPair], Faults.OnEat(Seat([1, 0, 0], skips: [SkippedRank(9)]), F(1), F(17)));
    }

    [Fact]
    public void Letting_a_same_pair_go_then_eating_a_rank_pair_with_its_face()
    {
        // Tam Sách trước không ăn chắn, lại ăn Tam Văn sau thành cạ ⇒ sai.
        Assert.Equal([Fault.SkippedSamePairThenAteRankPair], Faults.OnEat(Seat([17, 0, 0], skips: [SkippedSame(17)]), F(17), F(9)));
    }

    [Fact]
    public void Letting_a_same_pair_go_then_discarding_its_face()
    {
        // Không ăn Ngũ Sách mà sau đó lại đánh Ngũ Sách đi ⇒ sai; giữ lại ⇒ đúng.
        var seat = Seat([19, 0, 0], skips: [SkippedSame(19)]);
        Assert.Equal([Fault.SkippedSamePairThenDiscarded], Faults.OnDiscard(seat, F(19)));
        Assert.Empty(Faults.OnDiscard(seat, F(0)));
    }

    [Fact]
    public void Eating_a_rank_pair_and_discarding_a_whole_rank_pair_either_way()
    {
        // Ăn cạ Thất; sau đó đánh đi cả cạ Lục ⇒ sai.
        var ateRankPair = Seat([20, 0, 0], eats: [new EatenPair(F(5), F(13))], discards: [new DiscardedCard(F(4), false)]);
        Assert.Equal([Fault.RankPairsBothWays], Faults.OnDiscard(ateRankPair, F(20)));

        // Đã đánh cả cạ Lục; sau đó ăn cạ ⇒ sai.
        var discardedRankPair = Seat([5, 0, 0], discards: [new DiscardedCard(F(4), false), new DiscardedCard(F(20), false)]);
        Assert.Contains(Fault.RankPairsBothWays, Faults.OnEat(discardedRankPair, F(5), F(13)));
    }

    [Fact]
    public void Eating_a_card_then_discarding_its_face()
    {
        // Ăn Thất Văn thành chắn dưới chiếu; sau đó đánh đi Thất Văn ⇒ sai; quân cùng hàng (Thất Sách) có thể đánh đi.
        var seat = Seat([13, 21, 0], eats: [new EatenPair(F(13), F(13))]);
        Assert.Equal([Fault.AteThenDiscardedIt], Faults.OnDiscard(seat, F(13)));
        Assert.Empty(Faults.OnDiscard(seat, F(21)));
    }

    [Fact]
    public void Eating_a_rank_pair_then_discarding_its_rank()
    {
        // Ăn cạ Thất Văn – Thất Vạn; sau đó đánh đi Thất Sách ⇒ sai.
        Assert.Equal([Fault.AteRankPairThenDiscardedRank], Faults.OnDiscard(Seat([21, 0], eats: [new EatenPair(F(13), F(5))]), F(21)));
    }

    [Fact]
    public void Discarding_then_eating_a_rank_pair_of_its_rank_or_its_face()
    {
        // Đánh đi Thất Sách; sau đó lại ăn cạ Thất Văn – Thất Vạn ⇒ sai.
        var seat = Seat([13, 0], discards: [new DiscardedCard(F(21), false)]);
        Assert.Equal([Fault.DiscardedThenAteRankPair], Faults.OnEat(seat, F(13), F(5)));

        // Đánh đi Thất Sách; sau đó lại ăn cạ Thất Văn – Thất Sách ⇒ sai (đúng quân đó).
        Assert.Equal([Fault.DiscardedThenAteIt], Faults.OnEat(seat, F(13), F(21)));
    }

    [Fact]
    public void Discarding_both_cards_of_a_same_pair()
    {
        // Đánh đi cả chắn Thất Văn trên tay ⇒ sai; một lá thì được.
        var first = Seat([13, 13, 0]);
        Assert.Empty(Faults.OnDiscard(first, F(13)));
        var second = Seat([13, 0], discards: [new DiscardedCard(F(13), FromSamePair: true)]);
        Assert.Equal([Fault.DiscardedWholeSamePair], Faults.OnDiscard(second, F(13)));
    }

    [Fact]
    public void Eating_a_rank_pair_then_eating_or_claiming_its_rank()
    {
        // Ăn cạ Thất Vạn – Thất Sách dưới chiếu; sau đó ăn chắn hoặc chíu Thất Văn ⇒ sai.
        var seat = Seat([13, 13, 13, 0], eats: [new EatenPair(F(5), F(21))]);
        Assert.Contains(Fault.AteRankPairThenRank, Faults.OnEat(seat, F(13), F(13)));
        Assert.Equal([Fault.AteRankPairThenRank], Faults.OnClaim(seat, F(13)));
        Assert.Empty(Faults.OnClaim(Seat([13, 13, 13]), F(13)));
    }

    [Fact]
    public void Eating_a_rank_pair_while_waiting_and_breaking_a_pair_to_wait_on_another_card()
    {
        // Was waiting on Nhị Vạn; ate Nhị Vạn – Nhị Sách (a rank pair); breaking the Tam Vạn – Tam Sách pair now waits on Tam Sách.
        int[] after = [24, 24, 9, 9, 10, 10, 12, 12, 14, 14, 1, 17, 2, 18, 5, 21, 15, 23];
        var laid = new LaidSet(LaidKind.Eaten, [Card.Of(F(0), 0)], Card.Of(F(16), 0), 1);
        var seat = Seat(after, laid: [laid], waits: [F(0)]);
        Assert.Equal([Fault.RankPairChangedWait], Faults.OnDiscard(seat, F(1)));

        // Not waiting before the rank pair: no fault.
        Assert.Empty(Faults.OnDiscard(Seat(after, laid: [laid]), F(1)));
    }

    [Fact]
    public void Every_fault_has_its_client_code_and_weight()
    {
        Assert.Equal(17, Enum.GetValues<Fault>().Length);
        foreach (var fault in Enum.GetValues<Fault>())
        {
            Assert.InRange((int)fault, 101, 131);
            Assert.True(Enum.IsDefined(Faults.WeightOf(fault)));
        }

        int[] flagging = [101, 102, 104, 105, 108, 110, 111, 112, 115, 116, 117];
        Assert.All(flagging, code => Assert.Equal(FaultWeight.Flags, Faults.WeightOf((Fault)code)));
    }
}
