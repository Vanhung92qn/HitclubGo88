namespace Games.TienLen;

/// <summary>
/// The seven things that can be played — the rule sheet's "KHÁI NIỆM VỀ QUÂN BÀI VÀ TỔ HỢP BÀI" and exactly the shapes
/// the client's PLAY button accepts (TienLenFullScreenGameView.ts:461). Five and six pair-straights are not among them:
/// they exist only as instant wins (<see cref="InstantWinKind"/>).
/// </summary>
public enum CombinationKind : byte
{
    /// <summary>"Quân Bài Đơn": any one card.</summary>
    SingleCard = 1,

    /// <summary>"Đôi": two cards of one rank.</summary>
    Pair = 2,

    /// <summary>"Xám": three cards of one rank.</summary>
    Triple = 3,

    /// <summary>"Tứ Quý": the four cards of one rank. A bomb.</summary>
    FourOfAKind = 4,

    /// <summary>"Sảnh": three or more cards of consecutive ranks, never with a two; the longest is 3…A.</summary>
    Straight = 5,

    /// <summary>"Ba Đôi Thông": three pairs of consecutive ranks, never with twos. A bomb.</summary>
    ThreePairStraight = 6,

    /// <summary>"Tứ Đôi Thông": four pairs of consecutive ranks, never with twos. A bomb.</summary>
    FourPairStraight = 7,
}

/// <summary>A set of cards that is one of the seven playable shapes. Only <see cref="Classify"/> makes one.</summary>
public sealed record Combination
{
    /// <summary>"Sảnh ngắn nhất là 3-4-5".</summary>
    public const int ShortestStraight = 3;

    private const int CardsPerPair = 2;
    private const int ThreePairs = 3;
    private const int FourPairs = 4;

    private Combination(CombinationKind kind, CardSet cards)
    {
        Kind = kind;
        Cards = cards;
    }

    public CombinationKind Kind { get; }

    public CardSet Cards { get; }

    public int Length => Cards.Count;

    /// <summary>The strongest card: what two combinations of one kind and one length are compared by.</summary>
    public Card Top => Cards.Highest;

    /// <summary>"Hàng": the three shapes that chop.</summary>
    public bool IsBomb => Kind is CombinationKind.ThreePairStraight or CombinationKind.FourOfAKind or CombinationKind.FourPairStraight;

    /// <summary>
    /// What a chop can take: a single two, a pair of twos, or a bomb. (Nothing chops three twos, nor any other card.)
    /// </summary>
    public bool CanBeChopped => IsBomb || IsSingleTwo || IsPairOfTwos;

    /// <summary>
    /// The fewest cards a bomb that chops this can have: four — a four of a kind chops a two, a pair of twos, three
    /// pair-straights and a smaller four of a kind — and eight for the four twos and for four pair-straights, which
    /// nothing but four pair-straights chop (<see cref="Chops"/>). A settlement uses it to check that a seat said to have
    /// chopped had the cards for it.
    /// </summary>
    public int FewestCardsOfABombThatChopsIt =>
        Kind == CombinationKind.FourPairStraight || (Kind == CombinationKind.FourOfAKind && Top.IsTwo) ? FourPairs * CardsPerPair : Card.SuitCount;

    private bool IsSingleTwo => Kind == CombinationKind.SingleCard && Top.IsTwo;

    private bool IsPairOfTwos => Kind == CombinationKind.Pair && Top.IsTwo;

    /// <summary>The shape these cards make, or null when they make none (no card at all included).</summary>
    public static Combination? Classify(CardSet cards)
    {
        if (cards.IsEmpty)
        {
            return null;
        }

        var lowest = cards.LowestRank;
        var highest = cards.HighestRank;
        if (lowest == highest)
        {
            // One rank, twos included: a pair of twos, three twos and four twos are plain combinations.
            return cards.Count switch
            {
                1 => new Combination(CombinationKind.SingleCard, cards),
                2 => new Combination(CombinationKind.Pair, cards),
                3 => new Combination(CombinationKind.Triple, cards),
                _ => new Combination(CombinationKind.FourOfAKind, cards),
            };
        }

        // Several ranks: a run. "K-A-2 không phải là sảnh", "KK-AA-22 không phải là Ba Đôi Thông", "QQ-KK-AA-22 không
        // phải là Tứ Đôi Thông": a two is never inside one.
        if (highest == Card.TwoRank)
        {
            return null;
        }

        var ranks = highest - lowest + 1;
        if (ranks >= ShortestStraight && EveryRankHas(cards, lowest, highest, 1))
        {
            return new Combination(CombinationKind.Straight, cards);
        }

        if (ranks == ThreePairs && EveryRankHas(cards, lowest, highest, CardsPerPair))
        {
            return new Combination(CombinationKind.ThreePairStraight, cards);
        }

        if (ranks == FourPairs && EveryRankHas(cards, lowest, highest, CardsPerPair))
        {
            return new Combination(CombinationKind.FourPairStraight, cards);
        }

        return null;
    }

    /// <summary>
    /// Whether this may be played on <paramref name="other"/> — the rule sheet's "CÁCH CHƠI":
    /// <list type="bullet">
    /// <item>the same kind and the same number of cards with a stronger top card (rank, then suit) — including two
    ///   pair-straights of the same ranks, decided by their highest card (owner decision 2026-10-09; the client cannot
    ///   send one such play, DemLa_CardLib.ts:331-333, 343-345);</item>
    /// <item>or a chop ("Chặt hàng"), <see cref="Chops"/>.</item>
    /// </list>
    /// </summary>
    public bool Beats(Combination other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (Kind == other.Kind)
        {
            return Length == other.Length && Top > other.Top;
        }

        return Chops(other);
    }

    /// <summary>
    /// Whether playing this on <paramref name="other"/> is a CHOP ("chặt"), which costs the seat that played
    /// <paramref name="other"/> its price (owner decision 2026-10-10): a bomb played on a single two, a pair of twos or
    /// another bomb — every line of the sheet's "Chặt hàng" paragraph, the "… nhỏ hơn" halves included, so also a bomb on
    /// a smaller bomb of its own kind. A two beaten by a higher two is not a chop: a bomb beats nothing but these.
    /// </summary>
    public bool IsChopOf(Combination other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return IsBomb && Beats(other);
    }

    /// <summary>
    /// The chop table, one row per sentence of the sheet (and the same table as the client's, DemLa_CardLib.ts:145-193):
    /// "Ba Đôi Thông chặt được: một cây 2 hoặc Ba Đôi Thông nhỏ hơn. Tứ Quý chặt được: một cây 2, Đôi 2, Ba Đôi Thông hoặc
    /// Tứ Quý nhỏ hơn. Tứ Đôi Thông chặt được: một cây 2, Đôi 2, Ba Đôi Thông, Tứ Quý, hoặc Tứ Đôi Thông nhỏ hơn." The
    /// "smaller of the same kind" halves are <see cref="Beats"/>' first rule. Nothing chops three twos, and three
    /// pair-straights do not chop a pair of twos.
    /// </summary>
    private bool Chops(Combination other) => Kind switch
    {
        CombinationKind.ThreePairStraight => other.IsSingleTwo,
        CombinationKind.FourOfAKind => other.IsSingleTwo || other.IsPairOfTwos || other.Kind == CombinationKind.ThreePairStraight,
        CombinationKind.FourPairStraight => other.IsSingleTwo || other.IsPairOfTwos
            || other.Kind is CombinationKind.ThreePairStraight or CombinationKind.FourOfAKind,
        _ => false,
    };

    private static bool EveryRankHas(CardSet cards, int lowest, int highest, int count)
    {
        for (var rank = lowest; rank <= highest; rank++)
        {
            if (cards.CountOfRank(rank) != count)
            {
                return false;
            }
        }

        return true;
    }
}
