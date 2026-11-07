using System.Collections.Frozen;

namespace Games.Chan;

/// <summary>
/// The 23 winning patterns (cước) a winner may call, with the client's ids (<c>CUOC_TYPE</c>, Config7992.ts:305-329; there is
/// no 17 or 19). Points and extra points from the help pictures IMG-CU1…7 (docs/HOP-DONG-CHAN.md §9.1).
/// </summary>
public enum Pattern
{
    /// <summary>Suông.</summary>
    Plain = 1,

    /// <summary>Thông: the winner of the table's previous round, who called it right, wins again.</summary>
    Streak = 2,

    /// <summary>Trì: the winning card lies in the winner's own spot (he drew it, or a claimer returned it there).</summary>
    OwnSpot = 3,

    /// <summary>Thiên Ù: the dealer's twenty cards win as dealt.</summary>
    HeavenWin = 4,

    /// <summary>Địa Ù: the win on the round's first card drawn from the stock, or a claim win before any card was drawn.</summary>
    EarthWin = 5,

    /// <summary>Chíu: one per claim the winner made in the round (not the claim he won on).</summary>
    Claim = 6,

    /// <summary>Chíu Ù: three of a face in hand, the win on the fourth.</summary>
    ClaimWin = 7,

    /// <summary>Bòn: two same pairs of one face eaten (a same pair split to eat the third and the fourth card).</summary>
    DoublePair = 8,

    /// <summary>Ù Bòn: the win on the card that would have eaten a second same pair of a face.</summary>
    DoublePairWin = 9,

    /// <summary>Thiên Khai: four of a face in hand when dealt (still held at the win).</summary>
    HeavenFour = 10,

    /// <summary>Phá Thiên: no same pair in the hand when dealt, and still a win.</summary>
    NoPairStart = 11,

    /// <summary>Bạch Thủ: five same pairs, four rank pairs and one loose card; the win pairs the loose card into a sixth same pair.</summary>
    LoneWait = 12,

    /// <summary>Bạch Thủ Chi: a <see cref="LoneWait"/> on Chi Chi.</summary>
    LoneWaitChiChi = 13,

    /// <summary>Thập Thành: ten same pairs.</summary>
    TenPairs = 14,

    /// <summary>Bạch Định: no red card.</summary>
    AllBlack = 15,

    /// <summary>Tám Đỏ: exactly eight red cards.</summary>
    EightRed = 16,

    /// <summary>Cá Lội Sân Đình: a pair with Ngũ Vạn eaten, an own-spot lone wait won on Bát Vạn.</summary>
    FishInCourtyard = 18,

    /// <summary>Kính Tứ Chi: the four Chi Chi are the only red cards.</summary>
    FourChiChi = 20,

    /// <summary>Lèo: Cửu Vạn, Bát Sách and Chi Chi.</summary>
    RedTrio = 21,

    /// <summary>Tôm: Tam Vạn, Tam Sách and Thất Văn.</summary>
    Shrimp = 22,

    /// <summary>Hoa Rơi Cửa Phật: a pair with Ngũ Vạn eaten, an own-spot lone wait won on Nhị Vạn.</summary>
    FlowerAtTemple = 23,

    /// <summary>Ngư Ông Bắt Cá: same pairs of Chi Chi and Ngũ Sách in hand, an own-spot lone wait won on Bát Vạn.</summary>
    Fisherman = 24,

    /// <summary>Nhà Lầu Xe Hơi Hoa Rơi Cửa Phật: same pairs of Tứ Vạn and Ngũ Vạn in hand, an own-spot lone wait won on Nhị Vạn.</summary>
    MansionFlower = 25,
}

/// <summary>What a pattern is worth and how it may be called (docs/HOP-DONG-CHAN.md §9.1, §12.6).</summary>
/// <param name="Points">Its points when it is the highest called.</param>
/// <param name="ExtraPoints">Its dịch: what it adds when another called pattern is higher.</param>
/// <param name="MostTimes">How many times one win may carry it.</param>
/// <param name="Mandatory">Whether a winner who has it must call it (calling short of it is a wrong call).</param>
public sealed record PatternRule(int Points, int ExtraPoints, int MostTimes, bool Mandatory);

public static class Patterns
{
    /// <summary>
    /// The table of the help pictures. The two 30-point patterns show no extra points: 27, by the pattern of the others
    /// (owner decision Q2, 2026-11-07) — it only counts when a higher pattern is called beside them, which never happens.
    /// </summary>
    public static FrozenDictionary<Pattern, PatternRule> Rules { get; } = new Dictionary<Pattern, PatternRule>
    {
        [Pattern.Plain] = new(2, 0, 1, false),
        [Pattern.Streak] = new(3, 1, 1, false),
        [Pattern.OwnSpot] = new(3, 1, 1, false),
        [Pattern.HeavenWin] = new(4, 1, 1, true),
        [Pattern.EarthWin] = new(4, 1, 1, false),
        [Pattern.Claim] = new(3, 1, 5, false),
        [Pattern.ClaimWin] = new(4, 1, 1, true),
        [Pattern.DoublePair] = new(3, 1, 5, false),
        [Pattern.DoublePairWin] = new(4, 1, 1, true),
        [Pattern.HeavenFour] = new(3, 1, 5, false),
        [Pattern.NoPairStart] = new(12, 9, 1, false),
        [Pattern.LoneWait] = new(4, 1, 1, true),
        [Pattern.LoneWaitChiChi] = new(6, 3, 1, true),
        [Pattern.TenPairs] = new(12, 9, 1, false),
        [Pattern.AllBlack] = new(7, 4, 1, false),
        [Pattern.EightRed] = new(8, 5, 1, false),
        [Pattern.FishInCourtyard] = new(20, 17, 1, false),
        [Pattern.FourChiChi] = new(12, 9, 1, false),
        [Pattern.RedTrio] = new(5, 2, 4, false),
        [Pattern.Shrimp] = new(4, 1, 4, false),
        [Pattern.FlowerAtTemple] = new(20, 17, 1, false),
        [Pattern.Fisherman] = new(30, 27, 1, false),
        [Pattern.MansionFlower] = new(30, 27, 1, false),
    }.ToFrozenDictionary();

    /// <summary>The picture patterns (Hoa, Nhà, Cá) that may be left uncalled if the lone wait is called, and that pay alone when called beside it.</summary>
    public static FrozenSet<Pattern> Pictures { get; } =
        new[] { Pattern.FishInCourtyard, Pattern.FlowerAtTemple, Pattern.Fisherman, Pattern.MansionFlower }.ToFrozenSet();
}
