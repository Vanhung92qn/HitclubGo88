using System.Collections.Immutable;

namespace Games.SamLoc;

/// <summary>
/// The hands that win at the deal ("tới trắng"). The rule sheet (lc_sam.png) names none; the client draws a banner for
/// six (<c>wcr</c>, SamFullScreenGameView.ts:1112) and the owner put all six in force (answer S9). The values are the
/// client's <c>wcr</c> codes.
/// </summary>
public enum InstantWinKind : byte
{
    /// <summary>"Đồng Hoa": the ten cards all black (♠♣) or all red (♦♥).</summary>
    SameColor = 1,

    /// <summary>"Tứ Quý 2": the four twos.</summary>
    FourTwos = 2,

    /// <summary>"3 Xám": three cards or more of each of three ranks.</summary>
    ThreeTriples = 3,

    /// <summary>"5 Đôi": five pairs; the four cards of a rank are two pairs.</summary>
    FivePairs = 4,

    /// <summary>"Sảnh Rồng": the ten cards are one straight (<see cref="Combination"/>: A-2-3…10 to 5…K-A).</summary>
    DragonStraight = 5,

    /// <summary>"Sảnh Rồng Đồng Hoa": a dragon straight of one colour.</summary>
    SameColorDragonStraight = 6,
}

/// <summary>
/// Which hands win at the deal, and which seat wins when several do. All six of the client's are in force in every round
/// (there is no "opening round" in Sâm). The order of <see cref="InForce"/> names a hand that fits several kinds — every
/// kind pays the same (<see cref="SamLocPrices.InstantWinCards"/>), so it only picks the banner.
/// </summary>
public static class InstantWins
{
    private const int CardsPerPair = 2;
    private const int TriplesNeeded = 3;
    private const int TripleSize = 3;
    private const int PairsNeeded = 5;

    /// <summary>The kinds, the one that names a hand first: the rarer before the more common (agent's choice: the sheet is silent).</summary>
    public static ImmutableArray<InstantWinKind> InForce { get; } =
    [
        InstantWinKind.SameColorDragonStraight,
        InstantWinKind.DragonStraight,
        InstantWinKind.FourTwos,
        InstantWinKind.SameColor,
        InstantWinKind.ThreeTriples,
        InstantWinKind.FivePairs,
    ];

    /// <summary>Whether a dealt hand of ten cards is an instant win of this kind.</summary>
    public static bool Holds(CardSet hand, InstantWinKind kind)
    {
        if (hand.Count != Deal.HandSize)
        {
            throw new ArgumentException($"An instant win is judged on the {Deal.HandSize} cards of a deal, not on {hand.Count}.", nameof(hand));
        }

        return kind switch
        {
            InstantWinKind.SameColor => IsOneColor(hand),
            InstantWinKind.FourTwos => hand.ContainsAll(CardSet.AllOfRank(Card.TwoRank)),
            InstantWinKind.ThreeTriples => RanksWithAtLeast(hand, TripleSize) >= TriplesNeeded,
            InstantWinKind.FivePairs => Pairs(hand) >= PairsNeeded,
            InstantWinKind.DragonStraight => IsDragonStraight(hand),
            InstantWinKind.SameColorDragonStraight => IsDragonStraight(hand) && IsOneColor(hand),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown instant win."),
        };
    }

    /// <summary>The first kind of <see cref="InForce"/> the hand fits, or null.</summary>
    public static InstantWinKind? Find(CardSet hand)
    {
        foreach (var kind in InForce)
        {
            if (Holds(hand, kind))
            {
                return kind;
            }
        }

        return null;
    }

    /// <summary>
    /// The seat that wins at the deal, or null. When several seats hold one, the seat that would play first wins — the
    /// deal's first seat, then on in the order of play (owner, answer S9) — whatever the kinds.
    /// </summary>
    public static SeatInstantWin? Winner(Deal deal)
    {
        ArgumentNullException.ThrowIfNull(deal);
        var first = deal.Hands.IndexOf(deal.Hands.Single(h => h.Seat == deal.FirstSeat));
        for (var step = 0; step < deal.Hands.Length; step++)
        {
            var (seat, hand) = deal.Hands[(first + step) % deal.Hands.Length];
            if (Find(hand) is { } kind)
            {
                return new SeatInstantWin(seat, kind);
            }
        }

        return null;
    }

    private static bool IsOneColor(CardSet hand) => hand.All(card => card.IsRed) || hand.All(card => !card.IsRed);

    private static bool IsDragonStraight(CardSet hand) => Combination.Classify(hand) is { Kind: CombinationKind.Straight };

    private static int RanksWithAtLeast(CardSet hand, int count)
    {
        var ranks = 0;
        for (var rank = Card.LowestRank; rank <= Card.TwoRank; rank++)
        {
            ranks += hand.CountOfRank(rank) >= count ? 1 : 0;
        }

        return ranks;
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
}

/// <summary>A seat and the instant win it holds.</summary>
public readonly record struct SeatInstantWin(int Seat, InstantWinKind Kind);
