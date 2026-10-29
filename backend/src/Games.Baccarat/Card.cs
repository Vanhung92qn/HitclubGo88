namespace Games.Baccarat;

/// <summary>
/// A card's suit, numbered as the Kim Tài client numbers its card art (docs/HOP-DONG-BACCARAT.md §6): hearts 0, diamonds 1,
/// clubs 2, spades 3. NOT the Simms card games' order (spades first) — a different client, a different numbering.
/// </summary>
public enum Suit
{
    Heart = 0,
    Diamond = 1,
    Club = 2,
    Spade = 3,
}

/// <summary>
/// One card, by the number the client draws it with: <c>suit × 13 + (rank − 1)</c>, 0 to 51 — skin <c>card_00</c> is the ace
/// of hearts, <c>card_12</c> the king of hearts, <c>card_13</c> the ace of diamonds, <c>card_39</c> the ace of spades,
/// <c>card_51</c> the king of spades (3971_anim_nanbai.json; the history atlas cardC5.plist numbers its frames the same
/// way). 52 is the card's back (<see cref="Back"/>), never a card. An invalid card cannot exist.
/// </summary>
public readonly record struct Card
{
    /// <summary>The cards of one deck.</summary>
    public const int Count = 52;

    /// <summary>The number the client shows a face-down card with (CFG CARD_DEFAULT_SPRITE, skin <c>card_52</c>).</summary>
    public const int Back = 52;

    public Card(int code)
    {
        Code = code is >= 0 and < Count
            ? code
            : throw new ArgumentOutOfRangeException(nameof(code), code, "A card is numbered 0 to 51.");
    }

    /// <summary>The number on the wire.</summary>
    public int Code { get; }

    /// <summary>Ace 1, two 2 … ten 10, jack 11, queen 12, king 13.</summary>
    public int Rank => (Code % 13) + 1;

    public Suit Suit => (Suit)(Code / 13);

    /// <summary>
    /// What the card counts (the rules image, "Cách tính điểm"): 2 to 9 their face, the ace 1, a ten, jack, queen or king
    /// 10 — and a hand drops its tens, so they count nothing.
    /// </summary>
    public int Points => Rank >= 10 ? 0 : Rank;

    public static Card Of(int rank, Suit suit)
    {
        if (rank is < 1 or > 13)
        {
            throw new ArgumentOutOfRangeException(nameof(rank), rank, "A rank is 1 (ace) to 13 (king).");
        }

        if (!Enum.IsDefined(suit))
        {
            throw new ArgumentOutOfRangeException(nameof(suit), suit, "Unknown suit.");
        }

        return new Card(((int)suit * 13) + rank - 1);
    }

    public override string ToString() => $"{Rank switch { 1 => "A", 11 => "J", 12 => "Q", 13 => "K", _ => Rank.ToString(System.Globalization.CultureInfo.InvariantCulture) }}{Suit switch { Suit.Heart => "h", Suit.Diamond => "d", Suit.Club => "c", _ => "s" }}";
}
