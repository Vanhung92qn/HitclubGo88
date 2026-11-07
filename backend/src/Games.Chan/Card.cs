namespace Games.Chan;

/// <summary>
/// The three money suits of Chắn's cards, in the client's order: ids 0–31 are Vạn, 32–63 Văn, 64–95 Sách
/// (<c>Math.ceil((id + 1) / 32)</c>, Utils7992.ts:20, 46-55). Chi Chi, the 25th face, has none.
/// </summary>
public enum Suit : byte
{
    /// <summary>Vạn.</summary>
    Myriads = 0,

    /// <summary>Văn.</summary>
    Coins = 1,

    /// <summary>Sách.</summary>
    Strings = 2,
}

/// <summary>
/// One of the 25 faces, four cards each: <c>face = id / 4</c> (CardItem7992.ts:84). Faces 0–7 are Nhị…Cửu Vạn, 8–15 Nhị…Cửu
/// Văn, 16–23 Nhị…Cửu Sách, 24 Chi Chi (Utils7992.ts:14-57). Two cards of one face are a <em>same pair</em> (chắn); two cards
/// of one rank and different suits are a <em>rank pair</em> (cạ); Chi Chi only ever makes a same pair (docs/HOP-DONG-CHAN.md §2).
/// </summary>
public readonly record struct Face : IComparable<Face>
{
    public const int Count = 25;

    public const int ChiChiValue = 24;

    public const int LowestRank = 2;

    public const int HighestRank = 9;

    private const int RanksPerSuit = 8;

    private readonly byte _value;

    /// <param name="value">0 to 24, as the client numbers its card pictures.</param>
    public Face(int value)
    {
        if (value is < 0 or >= Count)
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "A face is 0 to 24.");
        }

        _value = (byte)value;
    }

    public static Face ChiChi => new(ChiChiValue);

    /// <summary>The face as the client numbers it (its sprite in <c>listCardCode</c>).</summary>
    public int Value => _value;

    public bool IsChiChi => _value == ChiChiValue;

    /// <summary>The money suit; none for Chi Chi.</summary>
    public Suit? Suit => IsChiChi ? null : (Suit)(_value / RanksPerSuit);

    /// <summary>
    /// 2 (Nhị) to 9 (Cửu) for the money cards. Chi Chi has no money rank: it counts 1 here — its value when the dealer is
    /// counted (it points the drawer himself, like 5 and 9: DealState7992.ts:290-357) — and no money card has rank 1, so it
    /// never makes a rank pair.
    /// </summary>
    public int Rank => IsChiChi ? 1 : (_value % RanksPerSuit) + LowestRank;

    /// <summary>Bát Vạn, Cửu Vạn, Bát Sách, Cửu Sách and Chi Chi are red (<c>RED_CARDS</c>, Config7992.ts:434; the card table of the help).</summary>
    public bool IsRed => _value is 6 or 7 or 22 or 23 or ChiChiValue;

    public static bool operator <(Face left, Face right) => left.Value < right.Value;

    public static bool operator >(Face left, Face right) => left.Value > right.Value;

    public static bool operator <=(Face left, Face right) => left.Value <= right.Value;

    public static bool operator >=(Face left, Face right) => left.Value >= right.Value;

    /// <param name="rank">2 (Nhị) to 9 (Cửu).</param>
    public static Face Of(int rank, Suit suit)
    {
        if (rank is < LowestRank or > HighestRank)
        {
            throw new ArgumentOutOfRangeException(nameof(rank), rank, "A money card's rank is 2 to 9.");
        }

        if (!Enum.IsDefined(suit))
        {
            throw new ArgumentOutOfRangeException(nameof(suit), suit, "Unknown suit.");
        }

        return new Face(((int)suit * RanksPerSuit) + rank - LowestRank);
    }

    /// <summary>Whether two cards of these faces make a rank pair (cạ): same rank, different suits, neither Chi Chi.</summary>
    public bool MakesRankPairWith(Face other) =>
        !IsChiChi && !other.IsChiChi && _value != other._value && _value % RanksPerSuit == other._value % RanksPerSuit;

    /// <summary>Whether a card of this face pairs with a card of <paramref name="other"/> at all (same pair or rank pair).</summary>
    public bool PairsWith(Face other) => _value == other._value || MakesRankPairWith(other);

    public int CompareTo(Face other) => _value.CompareTo(other._value);

    public override string ToString() => IsChiChi ? "ChiChi" : $"{Rank}{Suit switch
    {
        Chan.Suit.Myriads => "M",
        Chan.Suit.Coins => "C",
        _ => "S",
    }}";
}

/// <summary>
/// One of the 100 cards, by the id the client sends and receives (0 to 99). Its face is <c>id / 4</c>; the four cards of a
/// face are interchangeable in play, the id only names which one moved.
/// </summary>
public readonly record struct Card : IComparable<Card>
{
    public const int DeckSize = 100;

    public const int CopiesPerFace = 4;

    private readonly byte _id;

    /// <param name="id">The client's id, 0 to 99.</param>
    public Card(int id)
    {
        if (id is < 0 or >= DeckSize)
        {
            throw new ArgumentOutOfRangeException(nameof(id), id, "A card's id is 0 to 99.");
        }

        _id = (byte)id;
    }

    public int Id => _id;

    public Face Face => new(_id / CopiesPerFace);

    /// <summary>All 100 cards in id order.</summary>
    public static IReadOnlyList<Card> Deck { get; } = Enumerable.Range(0, DeckSize).Select(id => new Card(id)).ToArray();

    /// <summary>The <paramref name="copy"/>-th card (0 to 3) of a face.</summary>
    public static Card Of(Face face, int copy)
    {
        if (copy is < 0 or >= CopiesPerFace)
        {
            throw new ArgumentOutOfRangeException(nameof(copy), copy, "A face has four cards, 0 to 3.");
        }

        return new Card((face.Value * CopiesPerFace) + copy);
    }

    public static bool operator <(Card left, Card right) => left.Id < right.Id;

    public static bool operator >(Card left, Card right) => left.Id > right.Id;

    public static bool operator <=(Card left, Card right) => left.Id <= right.Id;

    public static bool operator >=(Card left, Card right) => left.Id >= right.Id;

    public int CompareTo(Card other) => _id.CompareTo(other._id);

    public override string ToString() => $"{Face}#{Id}";
}
