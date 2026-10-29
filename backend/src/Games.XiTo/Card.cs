using System.Collections.Immutable;

namespace Games.XiTo;

/// <summary>
/// The four suits. The values are the client's (<c>S = code % 4 + 1</c>, MauBinh_CardLib.ts:48; names "B", "T", "R", "C"
/// at :67-69). They are NOT the order of strength: Xì Tố ranks ♠ &gt; ♥ &gt; ♦ &gt; ♣ (the rule sheet lc_xito.png: "Về phần
/// chất sẽ từ ♠ &gt; ♥ &gt; ♦ &gt; ♣") — <see cref="Card.SuitStrength"/>.
/// </summary>
public enum Suit : byte
{
    Spades = 0,
    Clubs = 1,
    Diamonds = 2,
    Hearts = 3,
}

/// <summary>
/// One of the 32 cards of Xì Tố — "chỉ sử dụng 32 lá bài bao gồm các quân bài từ 7 đến A … Các lá bài từ 2 đến 6 sẽ bị loại
/// bỏ" (lc_xito.png) — in the client's encoding of the 52: <c>code = (face − 1) × 4 + suit</c>, face 1 = A … 13 = K
/// (<c>GameCard.decodeCard</c>, MauBinh_CardLib.ts:46-52). So A♠ = 0, 7♠ = 24, K♥ = 51; the codes 4 to 23 (2 to 6) are
/// no card of this game.
/// <para>
/// Two scales, never to be mixed: <see cref="Code"/> travels on the wire; <see cref="Rank"/> is a card's strength, 7 lowest
/// and A highest ("quân bài cao nhất là quân A và thấp nhất sẽ là quân 7"). Two cards compare rank first, suit second
/// ("so sánh phần số sau đó đến phần chất").
/// </para>
/// </summary>
public readonly record struct Card : IComparable<Card>
{
    /// <summary>The client's codes run over the 52 cards of a full deck.</summary>
    public const int CodeCount = 52;

    public const int DeckSize = 32;

    public const int SuitCount = 4;

    public const int AceFace = 1;

    /// <summary>The lowest face of the deck: 2 to 6 are left out.</summary>
    public const int SevenFace = 7;

    public const int TenFace = 10;

    public const int JackFace = 11;

    public const int QueenFace = 12;

    public const int KingFace = 13;

    /// <summary>The ace's <see cref="Rank"/>: above the king.</summary>
    public const int AceRank = 14;

    /// <summary>The seven's <see cref="Rank"/>: the lowest.</summary>
    public const int LowestRank = SevenFace;

    private readonly byte _code;

    /// <param name="code">The client's code of a card of the deck: 0 to 3 (the aces) or 24 to 51 (7 to K).</param>
    public Card(int code)
    {
        if (!IsOfDeck(code))
        {
            throw new ArgumentOutOfRangeException(nameof(code), code, "A card of Xì Tố is coded 0 to 3 (an ace) or 24 to 51 (7 to K).");
        }

        _code = (byte)code;
    }

    /// <summary>The 32 cards, by ascending code.</summary>
    public static ImmutableArray<Card> Deck { get; } = [.. Enumerable.Range(0, CodeCount).Where(code => IsOfDeck(code)).Select(code => new Card(code))];

    /// <param name="face">1 (A), or 7 to 13 (K).</param>
    public static Card Of(int face, Suit suit)
    {
        if (face != AceFace && face is < SevenFace or > KingFace)
        {
            throw new ArgumentOutOfRangeException(nameof(face), face, "A face of Xì Tố is 1 (A) or 7 to 13 (K).");
        }

        return new Card(((face - 1) * SuitCount) + (int)suit);
    }

    /// <summary>Whether <paramref name="code"/> is a card of the deck: what a player sends is read through this, never thrown on.</summary>
    public static bool IsOfDeck(long code) =>
        code is >= 0 and < CodeCount && ((code / SuitCount) + 1 is AceFace or >= SevenFace);

    /// <summary>The code the client sends and receives.</summary>
    public int Code => _code;

    public Suit Suit => (Suit)(_code % SuitCount);

    /// <summary>1 (A), or 7 to 13 (K).</summary>
    public int Face => (_code / SuitCount) + 1;

    /// <summary>A face's strength: 7 (the seven) to 13 (the king), 14 (the ace).</summary>
    public int Rank => Face == AceFace ? AceRank : Face;

    /// <summary>A suit's strength: ♣ 0, ♦ 1, ♥ 2, ♠ 3.</summary>
    public int SuitStrength => Suit switch
    {
        Suit.Clubs => 0,
        Suit.Diamonds => 1,
        Suit.Hearts => 2,
        _ => 3,
    };

    /// <summary>Rank first (A &gt; K &gt; … &gt; 7), suit second (♠ &gt; ♥ &gt; ♦ &gt; ♣). Two different cards are never equal.</summary>
    public int CompareTo(Card other)
    {
        var byRank = Rank.CompareTo(other.Rank);
        return byRank != 0 ? byRank : SuitStrength.CompareTo(other.SuitStrength);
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
