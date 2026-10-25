using System.Collections.Immutable;

namespace Games.TienLen;

/// <summary>
/// The hands that win at the deal ("Ăn trắng: Thắng ngay khi sau khi chia bài (không cần đánh)"), as the rule sheet
/// lists them. The values are the client's <c>whR</c> codes, which pick its banner
/// (TienLenFullScreenGameView.ts:1009). The client knows three codes the sheet does not list — 3 (two four-of-a-kinds),
/// 6 (four pair-straights with 3♠), 11 (same-colour dragon straight): they have no rule here.
/// </summary>
public enum InstantWinKind : byte
{
    /// <summary>"Tứ quý 3": the four threes.</summary>
    FourThrees = 1,

    /// <summary>"Tứ quý heo": the four twos.</summary>
    FourTwos = 2,

    /// <summary>"Sáu đôi bất kỳ": six pairs of any ranks; four cards of one rank are two pairs.</summary>
    SixPairs = 4,

    /// <summary>"Ba Đôi Thông có 3♠": pairs of threes, fours and fives, the 3♠ among them.</summary>
    ThreePairStraightWithThreeOfSpades = 5,

    /// <summary>"Năm Đôi Thông": pairs of five consecutive ranks, never with twos.</summary>
    FivePairStraight = 7,

    /// <summary>"Sáu Đôi Thông": pairs of six consecutive ranks, never with twos.</summary>
    SixPairStraight = 8,

    /// <summary>"Đồng chất (đồng hoa): 13 lá bài cùng màu ♠♣ hoặc ♥♦": thirteen black cards or thirteen red ones.</summary>
    SameColor = 9,

    /// <summary>"Sảnh rồng (Từ 3 đến A)": a card of every rank from the three to the ace.</summary>
    DragonStraight = 10,
}

/// <summary>
/// Which hands win at the deal is DATA: a round is started with the list in force for it, and the two lists of the rule
/// sheet are below. A list's order is its priority — it names a hand that fits several kinds, and it decides between two
/// seats that both hold one (<see cref="Winner"/>).
/// </summary>
public static class InstantWins
{
    private const int CardsPerPair = 2;
    private const int SixPairsCount = 6;
    private const int ThreePairRun = 3;
    private const int FivePairRun = 5;
    private const int SixPairRun = 6;

    /// <summary>"Tại các ván khởi đầu": a table's opening round.</summary>
    public static ImmutableArray<InstantWinKind> OpeningRound { get; } =
        [InstantWinKind.FourThrees, InstantWinKind.ThreePairStraightWithThreeOfSpades];

    /// <summary>
    /// "Tại các ván khác": every other round. The sheet's order, except that six pair-straights come before five so that
    /// a hand is named by the most specific kind it fits.
    /// </summary>
    public static ImmutableArray<InstantWinKind> OtherRounds { get; } =
    [
        InstantWinKind.FourTwos,
        InstantWinKind.SixPairStraight,
        InstantWinKind.FivePairStraight,
        InstantWinKind.SixPairs,
        InstantWinKind.DragonStraight,
        InstantWinKind.SameColor,
    ];

    /// <summary>Whether a dealt hand of thirteen cards is an instant win of this kind.</summary>
    public static bool Holds(CardSet hand, InstantWinKind kind)
    {
        if (hand.Count != Deal.HandSize)
        {
            throw new ArgumentException($"An instant win is judged on the {Deal.HandSize} cards of a deal, not on {hand.Count}.", nameof(hand));
        }

        return kind switch
        {
            InstantWinKind.FourThrees => hand.ContainsAll(CardSet.AllOfRank(Card.LowestRank)),
            InstantWinKind.FourTwos => hand.ContainsAll(CardSet.AllOfRank(Card.TwoRank)),
            InstantWinKind.SixPairs => Pairs(hand) >= SixPairsCount,
            InstantWinKind.ThreePairStraightWithThreeOfSpades =>
                hand.Contains(Card.ThreeOfSpades) && LongestPairRun(hand, Card.LowestRank, Card.LowestRank + ThreePairRun - 1) == ThreePairRun,
            InstantWinKind.FivePairStraight => LongestPairRun(hand, Card.LowestRank, Card.AceRank) >= FivePairRun,
            InstantWinKind.SixPairStraight => LongestPairRun(hand, Card.LowestRank, Card.AceRank) >= SixPairRun,
            InstantWinKind.SameColor => hand.All(card => card.IsRed) || hand.All(card => !card.IsRed),
            InstantWinKind.DragonStraight => Enumerable.Range(Card.LowestRank, Card.AceRank - Card.LowestRank + 1).All(rank => hand.CountOfRank(rank) > 0),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown instant win."),
        };
    }

    /// <summary>The first kind of <paramref name="inForce"/> the hand fits, or null.</summary>
    public static InstantWinKind? Find(CardSet hand, IReadOnlyList<InstantWinKind> inForce)
    {
        ArgumentNullException.ThrowIfNull(inForce);
        foreach (var kind in inForce)
        {
            if (Holds(hand, kind))
            {
                return kind;
            }
        }

        return null;
    }

    /// <summary>
    /// The seat that wins at the deal, or null. When several seats hold an instant win, the kind that comes first in
    /// <paramref name="inForce"/> wins; between two seats with the same kind, the one that would have played first — the
    /// deal's first seat, then counter-clockwise (ascending seats). The sheet is silent on both.
    /// </summary>
    public static SeatInstantWin? Winner(Deal deal, IReadOnlyList<InstantWinKind> inForce)
    {
        ArgumentNullException.ThrowIfNull(deal);
        ArgumentNullException.ThrowIfNull(inForce);
        var first = deal.Hands.IndexOf(deal.Hands.Single(h => h.Seat == deal.FirstSeat));
        foreach (var kind in inForce)
        {
            for (var step = 0; step < deal.Hands.Length; step++)
            {
                var (seat, hand) = deal.Hands[(first + step) % deal.Hands.Length];
                if (Holds(hand, kind))
                {
                    return new SeatInstantWin(seat, kind);
                }
            }
        }

        return null;
    }

    // Pairs that can be made at once: four cards of a rank are two.
    private static int Pairs(CardSet hand)
    {
        var pairs = 0;
        for (var rank = Card.LowestRank; rank <= Card.TwoRank; rank++)
        {
            pairs += hand.CountOfRank(rank) / CardsPerPair;
        }

        return pairs;
    }

    // The longest run of consecutive ranks, within the given ranks, of which the hand holds at least a pair each.
    private static int LongestPairRun(CardSet hand, int lowestRank, int highestRank)
    {
        var longest = 0;
        var run = 0;
        for (var rank = lowestRank; rank <= highestRank; rank++)
        {
            run = hand.CountOfRank(rank) >= CardsPerPair ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }

        return longest;
    }
}

/// <summary>A seat and the instant win it holds.</summary>
public readonly record struct SeatInstantWin(int Seat, InstantWinKind Kind);
