namespace Games.Phom;

/// <summary>
/// The four suits, with the client's values (<c>S = code % 4 + 1</c>, MauBinh_CardLib.ts:48; names "B", "T", "R", "C" at
/// :67-69). In Phỏm a suit has no strength: it only says which cards may make a run together.
/// </summary>
public enum Suit : byte
{
    Spades = 0,
    Clubs = 1,
    Diamonds = 2,
    Hearts = 3,
}

/// <summary>
/// One of the 52 cards, in the client's encoding: <c>code = (face − 1) × 4 + suit</c> with face 1 = A, 2…10, 11 = J,
/// 12 = Q, 13 = K (<c>GameCard.decodeCard</c>, MauBinh_CardLib.ts:46-52; the client moves A and 2 to 14 and 15 for its
/// pictures only). So A♠ = 0, 2♠ = 4, K♥ = 51 — the same codes as Tiến Lên's wire.
/// <para>
/// In Phỏm the ace is low and never above the king (a run A-2-3 is one, Q-K-A is not), and a card counts its face in
/// points at the end of a round: A = 1 … K = 13 (owner decision 2026-10-26). Cards order by <see cref="Code"/>: face
/// first, suit second.
/// </para>
/// </summary>
public readonly record struct Card : IComparable<Card>
{
    public const int DeckSize = 52;

    public const int SuitCount = 4;

    public const int AceFace = 1;

    public const int KingFace = 13;

    private const int JackFace = 11;
    private const int QueenFace = 12;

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

    /// <summary>The code the client sends and receives.</summary>
    public int Code => _code;

    public Suit Suit => (Suit)(_code % SuitCount);

    /// <summary>1 (A) to 13 (K).</summary>
    public int Face => (_code / SuitCount) + 1;

    /// <summary>What the card costs a seat that still holds it at the end of a round: its face.</summary>
    public int Points => Face;

    public static bool operator <(Card left, Card right) => left.Code < right.Code;

    public static bool operator >(Card left, Card right) => left.Code > right.Code;

    public static bool operator <=(Card left, Card right) => left.Code <= right.Code;

    public static bool operator >=(Card left, Card right) => left.Code >= right.Code;

    /// <param name="face">1 (A) to 13 (K).</param>
    public static Card Of(int face, Suit suit)
    {
        if (face is < AceFace or > KingFace)
        {
            throw new ArgumentOutOfRangeException(nameof(face), face, "A face is 1 (A) to 13 (K).");
        }

        if (!Enum.IsDefined(suit))
        {
            throw new ArgumentOutOfRangeException(nameof(suit), suit, "Unknown suit.");
        }

        return new Card(((face - 1) * SuitCount) + (int)suit);
    }

    public int CompareTo(Card other) => Code.CompareTo(other.Code);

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
