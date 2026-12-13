namespace Games.SamLoc;

/// <summary>
/// The shapes of the family — Sunwin's rule sheet "KHÁI NIỆM VỀ QUÂN BÀI VÀ TỔ HỢP BÀI" (lc_sam.png) and exactly the
/// shapes Sunwin's PLAY button accepts (SamFullScreenGameView.ts:467): one card, a pair, three or four of a rank, a
/// straight, and two fours of a kind together. Sunwin's Sâm has no pair-straights: its client has no test for one
/// (Sam_CardLib.ts) and its sheet names none; the gen-B clients (Go88, Hitclub) have three and four pairs in a row, and no two
/// fours of a kind. Which shapes a round takes is its variant's (<see cref="SamLocRules.Classify"/>). The numbers stay in
/// this assembly: they are on no wire and in no table.
/// </summary>
public enum CombinationKind : byte
{
    /// <summary>"Bài lẻ (rác)": any one card.</summary>
    SingleCard = 1,

    /// <summary>"Đôi": two cards of one rank.</summary>
    Pair = 2,

    /// <summary>"Xám": three cards of one rank.</summary>
    Triple = 3,

    /// <summary>"Tứ quý": the four cards of one rank.</summary>
    FourOfAKind = 4,

    /// <summary>
    /// "Sảnh": three or more cards of consecutive values, one card a value, where the two is the value after the ace read
    /// low — "Sảnh nhỏ nhất bắt đầu từ A, sảnh lớn nhất kết thúc bởi A. Ví dụ: A23 &lt; 234 &lt; 345 &lt; JQK &lt; QKA". K-A-2
    /// is no straight: the run never goes round (Sam_CardLib.ts:191-204).
    /// </summary>
    Straight = 5,

    /// <summary>
    /// Two fours of a kind played together, eight cards: what beats a pair of twos ("Một tứ quý chỉ chặn được một quân
    /// 2"; Sam_CardLib.ts:174, 325-347) and nothing else. The client's PLAY button accepts it whatever lies on the table
    /// (SamFullScreenGameView.ts:467); FoursOnly takes it only on a pair of twos — never to lead (owner, answer S12).
    /// </summary>
    TwoFoursOfAKind = 6,

    /// <summary>
    /// "Ba đôi thông": three pairs of consecutive ranks, six cards — the two after the ace, never round to the three: K-K-A-A-2-2
    /// is one, A-A-2-2-3-3 is not (gen-B client, CardsTypeHelper.ts:45-51; owner, answer A10). Sunwin's Sâm has none; a variant
    /// that plays it builds it with <see cref="Combination.PairStraight"/>.
    /// </summary>
    ThreePairStraight = 7,

    /// <summary>"Bốn đôi thông": four pairs of consecutive ranks, eight cards, as <see cref="ThreePairStraight"/> (CardsTypeHelper.ts:52-58).</summary>
    FourPairStraight = 8,
}

/// <summary>A set of cards that is one of the playable shapes. Only <see cref="Classify"/> makes one.</summary>
public sealed record Combination
{
    /// <summary>"Độ dài của sảnh bắt buộc phải từ 3 lá trở lên."</summary>
    public const int ShortestStraight = 3;

    /// <summary>The value of the ace when it starts a straight: A-2-3.</summary>
    public const int AceLowValue = 1;

    /// <summary>The value of the two in a straight: right after the ace read low.</summary>
    public const int TwoValue = 2;

    private const int TwoFours = 2 * Card.SuitCount;

    private const int ThreePairs = 6;

    private const int FourPairs = 8;

    private Combination(CombinationKind kind, CardSet cards, int lowValue)
    {
        Kind = kind;
        Cards = cards;
        LowValue = lowValue;
    }

    public CombinationKind Kind { get; }

    public CardSet Cards { get; }

    public int Length => Cards.Count;

    /// <summary>
    /// What two combinations of one kind are compared by. A single, a pair, three or four of a kind: its rank (3 to 15).
    /// A straight: the value of its lowest card, the ace counted 1 when the straight holds a two and 14 otherwise, the two
    /// counted 2 (Sam_CardLib.ts:232-270: "sảnh phải LỚN HƠN và có ĐỘ DÀI BẰNG sảnh của người đi trước"). Two fours of a
    /// kind: the rank of the lower one (never compared: nothing of its kind is played on it). A pair-straight: its lowest rank.
    /// </summary>
    public int LowValue { get; }

    /// <summary>A single two, alone: what a four of a kind chops.</summary>
    public bool IsSingleTwo => Kind == CombinationKind.SingleCard && LowValue == Card.TwoRank;

    /// <summary>A pair of twos, alone.</summary>
    public bool IsPairOfTwos => Kind == CombinationKind.Pair && LowValue == Card.TwoRank;

    /// <summary>
    /// "Hàng" that a bot keeps back for chops while its hand is long: a four of a kind, or pairs in a row where the rules have them.
    /// Not two fours of a kind: they beat a pair of twos and nothing else, and a bot plays them when they chop it.
    /// </summary>
    internal static bool IsBomb(CombinationKind kind) =>
        kind is CombinationKind.FourOfAKind or CombinationKind.ThreePairStraight or CombinationKind.FourPairStraight;

    /// <summary>The shape these cards make, or null when they make none (no card at all included).</summary>
    public static Combination? Classify(CardSet cards)
    {
        if (cards.IsEmpty)
        {
            return null;
        }

        var lowest = cards.LowestRank;
        if (lowest == cards.HighestRank)
        {
            // One rank, twos included.
            var kind = cards.Count switch
            {
                1 => CombinationKind.SingleCard,
                2 => CombinationKind.Pair,
                3 => CombinationKind.Triple,
                _ => CombinationKind.FourOfAKind,
            };
            return new Combination(kind, cards, lowest);
        }

        if (cards.Count == TwoFours && IsTwoFoursOfAKind(cards))
        {
            return new Combination(CombinationKind.TwoFoursOfAKind, cards, lowest);
        }

        return StraightLowValue(cards) is { } low ? new Combination(CombinationKind.Straight, cards, low) : null;
    }

    /// <summary>
    /// The pair-straight these cards make, or null when they make none: three or four pairs of consecutive ranks, two cards of
    /// each rank, on the game's scale where the two (15) comes right after the ace (14) and nothing comes after the two — so
    /// K-K-A-A-2-2 and Q-Q-K-K-A-A-2-2 are pair-straights and A-A-2-2-3-3 is none. <see cref="LowValue"/> is its lowest rank.
    /// The family's <see cref="Classify"/> never makes one: a variant that plays them asks here.
    /// </summary>
    internal static Combination? PairStraight(CardSet cards)
    {
        var kind = cards.Count switch
        {
            ThreePairs => CombinationKind.ThreePairStraight,
            FourPairs => CombinationKind.FourPairStraight,
            _ => (CombinationKind?)null,
        };
        if (kind is not { } pairs)
        {
            return null;
        }

        var lowest = cards.LowestRank;
        var ranks = cards.Count / 2;
        for (var rank = lowest; rank < lowest + ranks; rank++)
        {
            if (rank > Card.TwoRank || cards.CountOfRank(rank) != 2)
            {
                return null;
            }
        }

        return new Combination(pairs, cards, lowest);
    }

    // Eight cards, two ranks, four of each.
    private static bool IsTwoFoursOfAKind(CardSet cards)
    {
        var ranks = 0;
        for (var rank = Card.LowestRank; rank <= Card.TwoRank; rank++)
        {
            var count = cards.CountOfRank(rank);
            if (count is not (0 or Card.SuitCount))
            {
                return false;
            }

            ranks += count == 0 ? 0 : 1;
        }

        return ranks == 2;
    }

    /// <summary>
    /// The straight's lowest value, or null when the cards are no straight: three or more cards, one a value, consecutive
    /// values. The two is worth 2; the ace 1 when a two is among the cards (A-2-3…) and 14 otherwise (…Q-K-A) — a straight
    /// that reaches the ace from below can hold no two, and one that starts with the ace must hold it. That is the client's
    /// two readings (Sam_CardLib.ts:191-198) with the one that could be a straight chosen.
    /// </summary>
    private static int? StraightLowValue(CardSet cards)
    {
        if (cards.Count < ShortestStraight)
        {
            return null;
        }

        var hasTwo = cards.CountOfRank(Card.TwoRank) > 0;
        ulong values = 0;
        foreach (var card in cards)
        {
            var value = card.Rank switch
            {
                Card.TwoRank => TwoValue,
                Card.AceRank when hasTwo => AceLowValue,
                var rank => rank,
            };
            var bit = 1UL << value;
            if ((values & bit) != 0)
            {
                return null;
            }

            values |= bit;
        }

        var low = System.Numerics.BitOperations.TrailingZeroCount(values);
        var high = System.Numerics.BitOperations.Log2(values);
        return high - low + 1 == cards.Count ? low : null;
    }
}
