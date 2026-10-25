namespace Games.SamLoc;

/// <summary>
/// The four suits. The values are the client's (<c>S = code % 4 + 1</c>, MauBinh_CardLib.ts:48; names "B", "T", "R", "C"
/// at :67-69). In Sâm Lốc a suit never decides a play (Sam_CardLib.ts:163-168, 276-277: ranks alone are compared); it
/// only orders cards for the wire and tells a red card from a black one (<see cref="InstantWinKind.SameColor"/>).
/// </summary>
public enum Suit : byte
{
    Spades = 0,
    Clubs = 1,
    Diamonds = 2,
    Hearts = 3,
}

/// <summary>
/// One of the 52 cards, in the client's encoding: <c>code = (face − 1) × 4 + suit</c> with face 1 = A, 2 = 2, 3…13 = 3…K
/// (<c>GameCard.decodeCard</c>, MauBinh_CardLib.ts:46-52: <c>S = code % 4 + 1</c>, <c>N = floor(code / 4) + 1</c>, then
/// N 1 → 14 and, for Sâm as for Tiến Lên, N 2 → 15). So A♠ = 0, 2♠ = 4, 3♠ = 8, K♥ = 51.
/// <para>
/// Three scales, never to be mixed: <see cref="Code"/> travels on the wire and says nothing about strength (the two
/// strongest ranks have the smallest codes); <see cref="Rank"/> is the game's scale, 3 &lt; 4 &lt; … &lt; K &lt; A (14) &lt; 2
/// (15) — "thứ tự các quân bài là 3, 4, 5, 6, 7, 8, 9, 10, J, Q, K, A, 2" (lc_sam.png); <see cref="Order"/> is the total
/// order of the deck, rank first and suit second, 0 for 3♠ up to 51 for 2♥: the order cards go on the wire in, and
/// nothing else. A straight reads the ace and the two on a scale of its own (<see cref="Combination"/>).
/// </para>
/// </summary>
public readonly record struct Card : IComparable<Card>
{
    public const int DeckSize = 52;

    public const int SuitCount = 4;

    /// <summary>The lowest rank: the three.</summary>
    public const int LowestRank = 3;

    /// <summary>The ace, above the king. In a straight it is also the lowest card: "Sảnh nhỏ nhất bắt đầu từ A, sảnh lớn nhất kết thúc bởi A".</summary>
    public const int AceRank = 14;

    /// <summary>The two ("heo"), the highest rank. In a straight it sits right above the ace read low: A-2-3, 2-3-4 (Sam_CardLib.ts:191-198).</summary>
    public const int TwoRank = 15;

    public const int RankCount = TwoRank - LowestRank + 1;

    // The client's face numbers for the two ranks it moves above the king.
    private const int AceFace = 1;
    private const int TwoFace = 2;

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

    /// <summary>3 to 15: 11, 12, 13 are J, Q, K; 14 is the ace; 15 is the two.</summary>
    public int Rank => ((_code / SuitCount) + 1) switch
    {
        AceFace => AceRank,
        TwoFace => TwoRank,
        var face => face,
    };

    /// <summary>The card's place in the deck by strength: 0 for 3♠, 51 for 2♥.</summary>
    public int Order => ((Rank - LowestRank) * SuitCount) + (int)Suit;

    public bool IsTwo => Rank == TwoRank;

    /// <summary>Diamonds and hearts are red, spades and clubs black: the rule sheet's "cùng màu ♠♣ hoặc ♥♦".</summary>
    public bool IsRed => Suit is Suit.Diamonds or Suit.Hearts;

    public static bool operator <(Card left, Card right) => left.Order < right.Order;

    public static bool operator >(Card left, Card right) => left.Order > right.Order;

    public static bool operator <=(Card left, Card right) => left.Order <= right.Order;

    public static bool operator >=(Card left, Card right) => left.Order >= right.Order;

    /// <param name="rank">3 to 15, on the game's scale.</param>
    public static Card Of(int rank, Suit suit)
    {
        if (rank is < LowestRank or > TwoRank)
        {
            throw new ArgumentOutOfRangeException(nameof(rank), rank, "A rank is 3 to 15 (14 the ace, 15 the two).");
        }

        if (!Enum.IsDefined(suit))
        {
            throw new ArgumentOutOfRangeException(nameof(suit), suit, "Unknown suit.");
        }

        var face = rank switch
        {
            AceRank => AceFace,
            TwoRank => TwoFace,
            _ => rank,
        };
        return new Card(((face - 1) * SuitCount) + (int)suit);
    }

    /// <summary>The card at a place of <see cref="Order"/>, 0 to 51.</summary>
    public static Card FromOrder(int order)
    {
        if (order is < 0 or >= DeckSize)
        {
            throw new ArgumentOutOfRangeException(nameof(order), order, "A card's order is 0 to 51.");
        }

        return Of(LowestRank + (order / SuitCount), (Suit)(order % SuitCount));
    }

    public int CompareTo(Card other) => Order.CompareTo(other.Order);

    public override string ToString()
    {
        var rank = Rank switch
        {
            JackRank => "J",
            QueenRank => "Q",
            KingRank => "K",
            AceRank => "A",
            TwoRank => "2",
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
