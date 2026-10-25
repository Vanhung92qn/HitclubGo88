using System.Collections.Immutable;

namespace Games.Lieng;

/// <summary>
/// What three cards make, weakest first — the rule sheet's "THỨ HẠNG CÁC BỘ BÀI TRONG LIÊNG": Sáp, Liêng, Ảnh, Điểm.
/// </summary>
public enum HandKind
{
    /// <summary>"Điểm": none of the three below; the cards' points, modulo 10.</summary>
    Points = 0,

    /// <summary>
    /// "Ảnh" — the client's "Bộ Đội" (AloneLiengFullScreenGameView.ts:136): three pictures (J, Q, K) that are neither a
    /// triple nor J-Q-K, which is a straight (the client checks the straight first, :501). So: a pair of pictures and a
    /// third picture.
    /// </summary>
    Pictures = 1,

    /// <summary>"Liêng": three faces in a row, any suits — A-2-3 the lowest, Q-K-A the highest, K-A-2 none.</summary>
    Straight = 2,

    /// <summary>"Sáp" ("Xám"): three cards of one face.</summary>
    Triple = 3,
}

/// <summary>
/// Three cards, judged. Two hands compare by kind, then within the kind (decided by the owner, docs/THIET-KE-LIENG.md §3):
/// <list type="bullet">
/// <item>Sáp — by the face's rank, 2 lowest and A highest;</item>
/// <item>Liêng — by its height, A-2-3 (1) up to Q-K-A (12), then by the hand's <see cref="BestCard"/>;</item>
/// <item>Ảnh — by the hand's best card;</item>
/// <item>Điểm — by the points, then by the hand's best card.</item>
/// </list>
/// The best card is the hand's card of the strongest suit, the higher rank among two of that suit. Two hands of one deck
/// hold different cards, so they are never equal: every pot has exactly one winner.
/// </summary>
public sealed class Hand
{
    public const int Size = 3;

    /// <summary>The client's number for a hand of pictures, a straight, a triple (<c>rankToText</c>, AloneLiengFullScreenGameView.ts:134-138).</summary>
    public const int PicturesLabel = 10;

    public const int StraightLabel = 11;

    public const int TripleLabel = 12;

    private const int PointsModulus = 10;

    // The straight of the queen, the king and the ace: the ace stands at both ends of the run.
    private const int AceHighStraightHeight = 12;

    /// <param name="cards">Three different cards, in the order they were dealt.</param>
    public Hand(IReadOnlyList<Card> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        if (cards.Count != Size || cards[0] == cards[1] || cards[0] == cards[2] || cards[1] == cards[2])
        {
            throw new ArgumentException("A hand is three different cards.", nameof(cards));
        }

        Cards = [.. cards];
        Points = cards.Sum(c => c.Points) % PointsModulus;
        BestCard = cards.Max();

        var faces = cards.Select(c => c.Face).Order().ToArray();
        if (faces[0] == faces[2])
        {
            Kind = HandKind.Triple;
            Height = cards[0].Rank;
        }
        else if (StraightHeight(faces) is { } height)
        {
            Kind = HandKind.Straight;
            Height = height;
        }
        else if (cards.All(c => c.IsPicture))
        {
            Kind = HandKind.Pictures;
        }
        else
        {
            Kind = HandKind.Points;
            Height = Points;
        }
    }

    public static Hand Of(Card first, Card second, Card third) => new([first, second, third]);

    /// <summary>The cards, in the order they were dealt.</summary>
    public ImmutableArray<Card> Cards { get; }

    public HandKind Kind { get; }

    /// <summary>The cards' points, modulo 10, whatever the kind.</summary>
    public int Points { get; }

    /// <summary>What decides first within the kind: a triple's rank, a straight's height (1 to 12), the points; 0 for pictures.</summary>
    public int Height { get; }

    /// <summary>The card of the strongest suit, the higher rank of two such: what equal hands are told apart by.</summary>
    public Card BestCard { get; }

    /// <summary>
    /// The client's number for the hand — the <c>rh</c> of a result: 0 to 9 the points, 10 pictures ("Bộ Đội"), 11 a
    /// straight ("Liêng"), 12 a triple ("Sáp"). It is the label the client gives the same three cards on its own
    /// (AloneLiengFullScreenGameView.ts:501, checked on all 22,100 hands by tools/lieng-diff).
    /// </summary>
    public int Label => Kind switch
    {
        HandKind.Triple => TripleLabel,
        HandKind.Straight => StraightLabel,
        HandKind.Pictures => PicturesLabel,
        _ => Points,
    };

    /// <summary>Hands weakest first: the order of the class's summary. Hands of one deck are never equal.</summary>
    public static IComparer<Hand> Strength { get; } = Comparer<Hand>.Create(Compare);

    public bool Contains(Card card) => Cards.Contains(card);

    /// <summary>Below 0 when <paramref name="left"/> is the weaker hand, above 0 when it is the stronger, 0 for the same cards' worth.</summary>
    public static int Compare(Hand? left, Hand? right)
    {
        if (left is null || right is null)
        {
            return left is null ? (right is null ? 0 : -1) : 1;
        }

        var byKind = left.Kind.CompareTo(right.Kind);
        if (byKind != 0)
        {
            return byKind;
        }

        var byHeight = left.Height.CompareTo(right.Height);
        return byHeight != 0 ? byHeight : left.BestCard.CompareTo(right.BestCard);
    }

    public override string ToString() => $"{string.Join(' ', Cards)} ({Kind} {Height})";

    // Faces ascending, A = 1: a run of three from A-2-3 (1) to J-Q-K (11), or Q-K-A (12). K-A-2 is no straight.
    private static int? StraightHeight(int[] faces)
    {
        if (faces[1] == faces[0] + 1 && faces[2] == faces[1] + 1)
        {
            return faces[0];
        }

        return faces is [Card.AceFace, Card.QueenFace, Card.KingFace] ? AceHighStraightHeight : null;
    }
}
