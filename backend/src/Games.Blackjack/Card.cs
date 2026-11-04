namespace Games.Blackjack;

/// <summary>
/// One card, by the number on the wire: <c>(rank − 1) × 4 + suit</c>, 0 to 51 — 0…3 aces, 4…7 twos, 36…39 tens, 40…43 jacks,
/// 44…47 queens, 48…51 kings (MauBinh_CardLib.ts:46-51, docs/HOP-DONG-BLACKJACK.md §1). An invalid card cannot exist.
/// </summary>
public readonly record struct Card
{
    /// <summary>The cards of one deck.</summary>
    public const int Count = 52;

    /// <summary>The first number of the ten-valued cards: the client splits any two of them (AloneBlackjackFullScreenGameView.ts:1517).</summary>
    public const int FirstTenValued = 36;

    public Card(int code)
    {
        Code = code is >= 0 and < Count
            ? code
            : throw new ArgumentOutOfRangeException(nameof(code), code, "A card is numbered 0 to 51.");
    }

    /// <summary>The number on the wire.</summary>
    public int Code { get; }

    /// <summary>Ace 1, two 2 … ten 10, jack 11, queen 12, king 13.</summary>
    public int Rank => (Code / 4) + 1;

    public bool IsAce => Rank == 1;

    /// <summary>Ten, jack, queen or king: each counts 10.</summary>
    public bool IsTenValued => Code >= FirstTenValued;

    public static Card Of(int rank, int suit)
    {
        if (rank is < 1 or > 13)
        {
            throw new ArgumentOutOfRangeException(nameof(rank), rank, "A rank is 1 (ace) to 13 (king).");
        }

        if (suit is < 0 or > 3)
        {
            throw new ArgumentOutOfRangeException(nameof(suit), suit, "A suit is 0 to 3.");
        }

        return new Card(((rank - 1) * 4) + suit);
    }
}
