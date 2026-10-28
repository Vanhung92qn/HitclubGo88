namespace Games.Poker;

/// <summary>
/// The four suits. The values are the client's (<c>S = code % 4 + 1</c>, MauBinh_CardLib.ts:48; names "B", "T", "R", "C"
/// at :67-69). Poker gives them no order: a suit only makes a flush, and two hands of the same value tie.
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
/// (<c>GameCard.decodeCard</c>, MauBinh_CardLib.ts:46-52 — for Poker the two keeps its face, :51). So A♠ = 0, 2♠ = 4, K♥ = 51.
/// <para>
/// Two scales, never to be mixed: <see cref="Code"/> travels on the wire; <see cref="Rank"/> is a face's strength, 2 lowest
/// and A highest — the ace also ends the lowest straight, A-2-3-4-5 (<see cref="HandEvaluator"/>).
/// </para>
/// </summary>
public readonly record struct Card
{
    public const int DeckSize = 52;

    public const int SuitCount = 4;

    public const int AceFace = 1;

    public const int JackFace = 11;

    public const int QueenFace = 12;

    public const int KingFace = 13;

    /// <summary>The two's <see cref="Rank"/>: the lowest.</summary>
    public const int LowestRank = 2;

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
