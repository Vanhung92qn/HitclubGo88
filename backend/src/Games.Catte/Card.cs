namespace Games.Catte;

/// <summary>A card's suit, as the client numbers it: the code's remainder by four (GameCardSprite.ts:131, :160).</summary>
public enum Suit : byte
{
    Spades = 0,
    Clubs = 1,
    Diamonds = 2,
    Hearts = 3,
}

/// <summary>
/// One card of the 52, by the client's code (docs/cong/go88/HOP-DONG-CATTE.md §3): face = code / 4 + 1 (1 is the ace),
/// suit = code % 4. In Catte the two stays the lowest card and the ace is the highest: <see cref="Rank"/> runs 2 to 14
/// (GameCardSprite.ts:126-142 keeps 2 as 2 for CATTE). Suits are not ranked: only cards of one suit are compared.
/// </summary>
public readonly record struct Card : IComparable<Card>
{
    public const int DeckSize = 52;

    public const int SuitCount = 4;

    public const int AceFace = 1;

    public const int KingFace = 13;

    /// <summary>The ace's rank: above the king.</summary>
    public const int AceRank = 14;

    private const int JackFace = 11;
    private const int QueenFace = 12;

    private readonly byte _code;

    public Card(int code)
    {
        if (code is < 0 or >= DeckSize)
        {
            throw new ArgumentOutOfRangeException(nameof(code), code, "A card's code is 0 to 51.");
        }

        _code = (byte)code;
    }

    public int Code => _code;

    public Suit Suit => (Suit)(_code % SuitCount);

    /// <summary>1 (A) to 13 (K), as printed.</summary>
    public int Face => (_code / SuitCount) + 1;

    /// <summary>2 to 14: the two lowest, the ace highest (the rule sheet: "2&lt;3&lt;…&lt;K&lt;A").</summary>
    public int Rank => Face == AceFace ? AceRank : Face;

    public bool IsAce => Face == AceFace;

    /// <summary>This card is of <paramref name="other"/>'s suit and above it: the only way one card beats another.</summary>
    public bool Beats(Card other) => Suit == other.Suit && Rank > other.Rank;

    public static bool operator <(Card left, Card right) => left.Code < right.Code;

    public static bool operator >(Card left, Card right) => left.Code > right.Code;

    public static bool operator <=(Card left, Card right) => left.Code <= right.Code;

    public static bool operator >=(Card left, Card right) => left.Code >= right.Code;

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

    /// <summary>By code: the order a set of cards is written in. Rank is <see cref="Rank"/>'s to say.</summary>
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
