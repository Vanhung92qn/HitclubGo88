namespace Games.Lieng;

/// <summary>
/// The four suits. The values are the client's (<c>S = code % 4 + 1</c>, MauBinh_CardLib.ts:48; names "B", "T", "R", "C"
/// at :67-69). They are NOT the order of strength: Liêng ranks ♦ &gt; ♥ &gt; ♣ &gt; ♠ (the rule sheet lc_lieng.png: "Chất
/// được tính theo thứ tự sau: ♦ &gt; ♥ &gt; ♣ &gt; ♠") — <see cref="Card.SuitStrength"/>.
/// </summary>
public enum Suit : byte
{
    Spades = 0,
    Clubs = 1,
    Diamonds = 2,
    Hearts = 3,
}

/// <summary>
/// One of the 52 cards, in the client's encoding: <c>code = (face − 1) × 4 + suit</c>, face 1 = A … 13 = K
/// (<c>GameCard.decodeCard</c>, MauBinh_CardLib.ts:46-52). So A♠ = 0, 2♠ = 4, K♥ = 51.
/// <para>
/// Four scales, never to be mixed: <see cref="Code"/> travels on the wire; <see cref="Face"/> is the card's face (A = 1),
/// which makes straights (A-2-3 … Q-K-A); <see cref="Rank"/> is a face's strength, 2 lowest and A highest ("Thứ tự các
/// lá bài bé nhất là 2 và lớn nhất là A"); <see cref="Points"/> is what it counts (A 1, 2 to 9 their face, 10 J Q K
/// nothing). Cards compare suit first, rank second: the order in which the rule sheet picks "lá bài có chất cao nhất".
/// </para>
/// </summary>
public readonly record struct Card : IComparable<Card>
{
    public const int DeckSize = 52;

    public const int SuitCount = 4;

    public const int AceFace = 1;

    public const int TenFace = 10;

    public const int JackFace = 11;

    public const int QueenFace = 12;

    public const int KingFace = 13;

    /// <summary>The ace's <see cref="Rank"/>: above the king.</summary>
    public const int AceRank = 14;

    private readonly byte _code;

    /// <param name="code">The client's code, 0 to 51.</param>
    public Card(int code)
    {
        if (code is < 0 or >= DeckSize)
        {
            throw new ArgumentOutOfRangeException(nameof(code), code, "A card's code is 0 to 51.");
        }

        _code = (byte)code;
    }

    /// <param name="face">1 (A) to 13 (K).</param>
    public static Card Of(int face, Suit suit)
    {
        if (face is < AceFace or > KingFace)
        {
            throw new ArgumentOutOfRangeException(nameof(face), face, "A face is 1 (A) to 13 (K).");
        }

        return new Card(((face - 1) * SuitCount) + (int)suit);
    }

    /// <summary>The code the client sends and receives.</summary>
    public int Code => _code;

    public Suit Suit => (Suit)(_code % SuitCount);

    /// <summary>1 (A) to 13 (K).</summary>
    public int Face => (_code / SuitCount) + 1;

    /// <summary>A face's strength: 2 (the two) to 13 (the king), 14 (the ace).</summary>
    public int Rank => Face == AceFace ? AceRank : Face;

    /// <summary>What the card counts towards its hand's points: "Các lá bài 2 … 9 sẽ được tính với số điểm tương ứng, lá A sẽ được tính 1, Các lá 10, J, Q, K sẽ tính 0 điểm."</summary>
    public int Points => Face < TenFace ? Face : 0;

    /// <summary>J, Q or K: a "lá bài Tây".</summary>
    public bool IsPicture => Face >= JackFace;

    /// <summary>A suit's strength: ♠ 0, ♣ 1, ♥ 2, ♦ 3.</summary>
    public int SuitStrength => Suit switch
    {
        Suit.Spades => 0,
        Suit.Clubs => 1,
        Suit.Hearts => 2,
        _ => 3,
    };

    /// <summary>Suit first (♦ &gt; ♥ &gt; ♣ &gt; ♠), rank second (A &gt; K &gt; … &gt; 2). Two different cards are never equal.</summary>
    public int CompareTo(Card other)
    {
        var bySuit = SuitStrength.CompareTo(other.SuitStrength);
        return bySuit != 0 ? bySuit : Rank.CompareTo(other.Rank);
    }

    public static bool operator <(Card left, Card right) => left.CompareTo(right) < 0;

    public static bool operator >(Card left, Card right) => left.CompareTo(right) > 0;

    public static bool operator <=(Card left, Card right) => left.CompareTo(right) <= 0;

    public static bool operator >=(Card left, Card right) => left.CompareTo(right) >= 0;

    public override string ToString()
    {
        var face = Face switch
        {
            AceFace => "A",
            JackFace => "J",
            QueenFace => "Q",
            KingFace => "K",
            var number => number.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        var suit = Suit switch
        {
            Suit.Spades => "♠",
            Suit.Clubs => "♣",
            Suit.Diamonds => "♦",
            _ => "♥",
        };
        return face + suit;
    }
}
