namespace Games.TienLen.StakeMultiples;

/// <summary>
/// Tiến Lên Miền Nam as the Hitclub and Go88 clients' rule sheet plays it (resources/Help/luatCHoiTlmn.png; their gid 11):
/// played until every place is taken (<see cref="RoundEnding.AllPlaced"/>), the places paid in multiples of the stake
/// (<see cref="PlaceSettlement"/>), the same eleven instant wins as <see cref="HeavyBombs.HeavyBombsRules"/> in every round,
/// four pair-straights never led on a free trick, and a chain of chops paid to its last chopper.
/// <para>
/// "LUẬT TÍNH TIỀN: Heo đỏ: 1 lần tiền cược. Heo đen: 1/2 lần tiền cược. Ba Đôi Thông: 3/2 lần tiền cược. Tứ Quý: 3 lần tiền
/// cược. Bốn Đôi Thông: 3 lần tiền cược. Cóng: Thua 2 lần tiền cược + tính thối heo, Tứ Quý, Đôi Thông (nếu có). Tới trắng:
/// Mỗi người còn lại sẽ bị thua 2 lần tiền cược. Tính thối heo, Tứ quý, Đôi thông (nếu có)." "Lưu ý: 4 Đôi Thông không vô
/// vòng tự do." What the places pay is not on the sheet: the owner's table (2026-12-12, confirmed 2026-12-13) is in
/// <see cref="PlaceSettlement"/>, and docs/cong/SO-LUAT-NHOM-A.md §11 has the comparison and every answer. The unit is half
/// a stake, so the stake is even.
/// </para>
/// </summary>
public static class StakeMultiplesRules
{
    // What a two or a bomb costs, in half stakes, the seat that pays thối for it and the seat it is CHOPPED out of: one list
    // for both, as in every variant, because the proof that nobody owes more than MaximumBillInUnits rests on it
    // (StakeMultiplesMaximumLossTests).

    /// <summary>"Heo đỏ: 1 lần tiền cược."</summary>
    public const int UnitsPerHeldRedTwo = 2;

    /// <summary>"Heo đen: 1/2 lần tiền cược."</summary>
    public const int UnitsPerHeldBlackTwo = 1;

    /// <summary>"Ba Đôi Thông: 3/2 lần tiền cược."</summary>
    public const int UnitsPerHeldThreePairStraight = 3;

    /// <summary>"Tứ Quý: 3 lần tiền cược."</summary>
    public const int UnitsPerHeldFourOfAKind = 6;

    /// <summary>"Bốn Đôi Thông: 3 lần tiền cược."</summary>
    public const int UnitsPerHeldFourPairStraight = 6;

    /// <summary>Last place pays first place one stake (owner's table, 2026-12-12).</summary>
    public const int LastPlaceUnits = 2;

    /// <summary>At a table of four, third place pays second place one stake, never doubled (owner's table, 2026-12-12).</summary>
    public const int ThirdPlaceUnits = 2;

    /// <summary>"Cóng: Thua 2 lần tiền cược + tính thối heo, Tứ Quý, Đôi Thông (nếu có)."</summary>
    public const int NeverPlayedUnits = 4;

    /// <summary>"Tới trắng: Mỗi người còn lại sẽ bị thua 2 lần tiền cược. Tính thối heo, Tứ quý, Đôi thông (nếu có)."</summary>
    public const int InstantWinUnits = 4;

    /// <summary>
    /// 2% of what each seat is paid at the end. [SUY] The client shows no rake; 2% was measured on Go88's Tiến Lên Miền Nam
    /// in the old system (docs/cong/SO-LUAT-NHOM-A.md §10.1), the owner's rule being "what Hitclub and Go88 take".
    /// </summary>
    public const int DefaultRakeBasisPoints = 200;

    /// <summary>
    /// The most a seat can OWE in a round, in half stakes — its end-of-round bill and its chop debts together — whatever is
    /// dealt, however the round is played and whichever instant wins are in force: it was knocked out for never playing (4),
    /// first place went out on the 3♠ alone (4 more), and its thirteen cards hold the four twos — two red, two black, a four
    /// of a kind — and two more fours of a kind. A seat pays for its own cards chopped and for nothing else, and what is
    /// chopped costs what it would cost held: a seat that was chopped has played, and is not knocked out.
    /// StakeMultiplesMaximumLossTests proves it on every hand and every family of chops. The eleven instant wins make the
    /// four twos, or two fours of a kind, a win at the deal, so a round played under <see cref="Rules"/> bills less than
    /// this; the hold does not rest on the list.
    /// </summary>
    public const int MaximumBillInUnits =
        NeverPlayedUnits + NeverPlayedUnits
        + (TwosOfAColor * UnitsPerHeldRedTwo) + (TwosOfAColor * UnitsPerHeldBlackTwo)
        + (FoursOfAKindInAHand * UnitsPerHeldFourOfAKind);

    private const int TwosOfAColor = 2;

    /// <summary>Thirteen cards hold three fours of a kind at most.</summary>
    private const int FoursOfAKindInAHand = 3;

    /// <summary>The numbers above, for the family's settlement by places.</summary>
    public static PlacePrices Prices { get; } = new(
        UnitsPerHeldRedTwo,
        UnitsPerHeldBlackTwo,
        UnitsPerHeldThreePairStraight,
        UnitsPerHeldFourOfAKind,
        UnitsPerHeldFourPairStraight,
        LastPlaceUnits,
        ThirdPlaceUnits,
        NeverPlayedUnits,
        InstantWinUnits,
        MaximumBillInUnits);

    /// <summary>
    /// Every round, the first round of a table included: "Ăn trắng: Sảnh rồng đồng hoa &gt; Sảnh rồng &gt; Đồng hoa &gt; 6 đôi
    /// thông &gt; 5 đôi thông &gt; 4 đôi thông có 3 bích &gt; 3 đôi thông có 3 bích &gt; 6 đôi &gt; 2 tứ quý &gt; tứ quý heo &gt; tứ quý
    /// 3" — the list of <see cref="HeavyBombs.HeavyBombsRules.Rules"/>, in that order (owner decision 2026-12-12: the hands
    /// with the 3♠ win in every round). Four pair-straights may not lead ("4 Đôi Thông không vô vòng tự do"), and a chain of
    /// chops is paid to its last chopper ("A không hoàn", owner decision 2026-12-13).
    /// </summary>
    public static TienLenRules Rules { get; } = new(HeavyBombs.HeavyBombsRules.Rules.InstantWins, Prices, ChainedChopPayee.LastChopper)
    {
        FourPairStraightMayLead = false,
    };
}
