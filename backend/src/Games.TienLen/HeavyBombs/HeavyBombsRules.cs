namespace Games.TienLen.HeavyBombs;

/// <summary>
/// Tiến Lên "Đếm Lá" as the Hitclub and Go88 clients' rule sheet plays it (resources/Help/luatCHoiTldl.png, the same in
/// both; their gid 1): card counting like <see cref="LightBombs.LightBombsRules"/>, the bombs priced heavy — three
/// pair-straights 14, a four of a kind 14, four pair-straights 18 — eleven instant wins in force in every round, and a
/// chain of chops paid to its last chopper.
/// <para>
/// "LUẬT TÍNH TIỀN: Mỗi lá bài là 1 lần tiền cược. Heo đỏ: Phạt 6 lá. Heo đen: Phạt 3 lá. Ba Đôi Thông: Phạt 14 lá. Đút mù
/// 3 Bích: Mỗi lá còn lại x2 + tính thối. Tứ Quý: Phạt 14 lá. Bốn Đôi Thông: Phạt 18 lá. Cóng: Phạt 26 lá + tính thối. Tới
/// trắng: Mỗi người còn lại sẽ bị phạt 26 lá." The family's settlement reads it as it reads Sunwin's (owner decision
/// 2026-12-12: "cóng" and "đút mù 3 bích" together are 52 and the penalties, as on Sunwin); a chop costs what the same
/// cards cost held (owner decision 2026-12-12, "bằng giá thối"); a chain of chops is paid to its last chopper, each seat
/// paying for its own cards ("A không hoàn", owner decision 2026-12-12). docs/cong/SO-LUAT-NHOM-A.md has the comparison.
/// </para>
/// </summary>
public static class HeavyBombsRules
{
    // What a two or a bomb costs the seat that HOLDS it at the end of a round, and the seat it is CHOPPED out of: one list
    // for both, as for LightBombs, because the proof that nobody owes more than MaximumBillInCards rests on it
    // (HeavyBombsMaximumLossTests). A price of its own for a chop, or a change here, must be proved again.

    /// <summary>"Heo đỏ: Phạt 6 lá."</summary>
    public const int CardsPerHeldRedTwo = 6;

    /// <summary>"Heo đen: Phạt 3 lá."</summary>
    public const int CardsPerHeldBlackTwo = 3;

    /// <summary>"Ba Đôi Thông: Phạt 14 lá."</summary>
    public const int CardsPerHeldThreePairStraight = 14;

    /// <summary>"Tứ Quý: Phạt 14 lá."</summary>
    public const int CardsPerHeldFourOfAKind = 14;

    /// <summary>"Bốn Đôi Thông: Phạt 18 lá."</summary>
    public const int CardsPerHeldFourPairStraight = 18;

    /// <summary>"Cóng: Phạt 26 lá + tính thối."</summary>
    public const int NeverPlayedCards = 26;

    /// <summary>"Tới trắng: Mỗi người còn lại sẽ bị phạt 26 lá."</summary>
    public const int InstantWinCards = 26;

    /// <summary>
    /// 2% of what the winner collects. [SUY] The client shows no rake; 2% is what was measured on Go88's Tiến Lên in the old
    /// system (docs/cong/SO-LUAT-NHOM-A.md), the owner's rule being "what Hitclub and Go88 take".
    /// </summary>
    public const int DefaultRakeBasisPoints = 200;

    /// <summary>
    /// The most a seat can OWE in a round, in cards — its end-of-round bill and its chop debts together — whatever is dealt,
    /// however the round is played and whichever instant wins are in force: it never played (26), the winner went out on
    /// the 3♠ alone (26 more), and it holds the four twos — two red, two black, a four of a kind — and two more fours of a
    /// kind. A seat pays for its own cards chopped and for nothing else, a chain of chops included, and what is chopped
    /// costs what it would cost held: a seat that was chopped has played and owes less. HeavyBombsMaximumLossTests proves it
    /// on every hand and every family of chops. The eleven instant wins make the four twos, or two fours of a kind, a win at
    /// the deal, so a round played under <see cref="Rules"/> bills less than this; the hold does not rest on the list.
    /// </summary>
    public const int MaximumBillInCards =
        NeverPlayedCards + NeverPlayedCards
        + (TwosOfAColor * CardsPerHeldRedTwo) + (TwosOfAColor * CardsPerHeldBlackTwo)
        + (FoursOfAKindInAHand * CardsPerHeldFourOfAKind);

    private const int TwosOfAColor = 2;

    /// <summary>Thirteen cards hold three fours of a kind at most.</summary>
    private const int FoursOfAKindInAHand = 3;

    /// <summary>The numbers above, for the family's settlement.</summary>
    public static CardCountPrices Prices { get; } = new(
        CardsPerHeldRedTwo,
        CardsPerHeldBlackTwo,
        CardsPerHeldThreePairStraight,
        CardsPerHeldFourOfAKind,
        CardsPerHeldFourPairStraight,
        NeverPlayedCards,
        InstantWinCards,
        MaximumBillInCards);

    /// <summary>
    /// Every round, the first round of a table included: "Ăn trắng: Sảnh rồng đồng hoa &gt; Sảnh rồng &gt; Đồng hoa &gt; 6 đôi
    /// thông &gt; 5 đôi thông &gt; 4 đôi thông có 3 bích &gt; 3 đôi thông có 3 bích &gt; 6 đôi &gt; 2 tứ quý &gt; tứ quý heo &gt; tứ quý
    /// 3", in that order (owner decision 2026-12-12: the hands with the 3♠ win in every round).
    /// </summary>
    public static TienLenRules Rules { get; } = new(
        [
            InstantWinKind.SameColorDragonStraight,
            InstantWinKind.DragonStraight,
            InstantWinKind.SameColor,
            InstantWinKind.SixPairStraight,
            InstantWinKind.FivePairStraight,
            InstantWinKind.FourPairStraightWithThreeOfSpades,
            InstantWinKind.ThreePairStraightWithThreeOfSpades,
            InstantWinKind.SixPairs,
            InstantWinKind.TwoFoursOfAKind,
            InstantWinKind.FourTwos,
            InstantWinKind.FourThrees,
        ],
        Prices,
        ChainedChopPayee.LastChopper);
}
