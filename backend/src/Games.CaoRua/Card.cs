namespace Games.CaoRua;

/// <summary>A card's suit, as the client numbers it: the code's remainder by four (GameCardSprite.ts:131).</summary>
public enum Suit : byte
{
    Spades = 0,
    Clubs = 1,
    Diamonds = 2,
    Hearts = 3,
}

/// <summary>
/// One card of the 52, by the client's code (docs/cong/go88/HOP-DONG-CAO-RUA.md §3): face = code / 4 + 1 (1 is the ace, 13 the
/// king), suit = code % 4. Suits are never compared: only points are (the rule sheet).
/// </summary>
public readonly record struct Card
{
    public const int DeckSize = 52;

    public const int SuitCount = 4;

    public const int AceFace = 1;

    public const int TenFace = 10;

    public const int JackFace = 11;

    public const int QueenFace = 12;

    public const int KingFace = 13;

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

    /// <summary>
    /// A J, a Q or a K: a "tây". The ten is not one — the client counts the faces 11 to 13 alone (BaCayController.ts getTotalScore
    /// :1074-1094: <c>o.N &gt; 10 &amp;&amp; o.N &lt;= 13</c>).
    /// </summary>
    public bool IsFaceCard => Face >= JackFace;

    /// <summary>
    /// The card's points, in a hand and as the card drawn on a tie alike: the ace 1, two to nine their face, the ten and the
    /// faces 0 (getTotalScore :1074-1094, getScoreOfCard :1095-1108; the rule sheet: "K=Q=J=10 &lt; A &lt; 2 &lt; … &lt; 9").
    /// </summary>
    public int Points => Face < TenFace ? Face : 0;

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
