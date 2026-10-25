namespace Games.MauBinh;

/// <summary>
/// The four suits, in the client's encoding (<c>S = code % 4 + 1</c>, MauBinh_CardLib.ts:48; names "B", "T", "R", "C"
/// at :67-69). Mậu Binh never ranks suits: they only make flushes and colours.
/// </summary>
public enum Suit : byte
{
    Spades = 0,
    Clubs = 1,
    Diamonds = 2,
    Hearts = 3,
}

/// <summary>
/// One of the 52 cards, in the client's encoding: <c>code = (face − 1) × 4 + suit</c> with face 1 = A, 2 = 2 … 13 = K
/// (<c>GameCard.decodeCard</c>, MauBinh_CardLib.ts:46-52). So A♠ = 0, 2♠ = 4, K♥ = 51.
/// <para>
/// <see cref="Rank"/> is the client's <c>N</c> for this game: 2 … 13, and the ace above the king as 14 (the two stays 2 for
/// Binh, MauBinh_CardLib.ts:51). Every score of the client is built on it. <see cref="Code"/> travels on the wire and says
/// nothing about strength.
/// </para>
/// </summary>
public readonly record struct Card
{
    public const int DeckSize = 52;

    public const int SuitCount = 4;

    public const int LowestRank = 2;

    public const int AceRank = 14;

    private const int AceFace = 1;
    private const int JackRank = 11;
    private const int QueenRank = 12;
    private const int KingRank = 13;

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

    /// <summary>2 to 14: 11, 12, 13 are J, Q, K; 14 is the ace.</summary>
    public int Rank => (_code / SuitCount) + 1 is var face && face == AceFace ? AceRank : face;

    /// <summary>Spades and clubs are black, diamonds and hearts red: "Đồng Hoa" is thirteen of one colour.</summary>
    public bool IsRed => Suit is Suit.Diamonds or Suit.Hearts;

    /// <param name="rank">2 to 14, the ace 14.</param>
    public static Card Of(int rank, Suit suit)
    {
        if (rank is < LowestRank or > AceRank)
        {
            throw new ArgumentOutOfRangeException(nameof(rank), rank, "A rank is 2 to 14 (14 the ace).");
        }

        if (!Enum.IsDefined(suit))
        {
            throw new ArgumentOutOfRangeException(nameof(suit), suit, "Unknown suit.");
        }

        var face = rank == AceRank ? AceFace : rank;
        return new Card(((face - 1) * SuitCount) + (int)suit);
    }

    public override string ToString()
    {
        var rank = Rank switch
        {
            JackRank => "J",
            QueenRank => "Q",
            KingRank => "K",
            AceRank => "A",
            var number => number.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        var suit = Suit switch
        {
            Suit.Spades => "♠",
            Suit.Clubs => "♣",
            Suit.Diamonds => "♦",
            _ => "♥",
        };
        return rank + suit;
    }
}
