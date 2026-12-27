namespace Games.RongHo.Ktek;

/// <summary>
/// The card numbers of the Ktek bundle's wire. 🔴 NOT the family's <see cref="Card.Kind"/>: the Dual version's client numbers
/// the cards rank-major with Bích first (4 × (rank − 1) + suit), while this bundle numbers them SUIT-major with Cơ first —
/// subgames/ktek_rng_3919/scripts/T365/Config3919.js MAP_SKIN_CARD maps 0 to "Co_A", 13 to "Ro_A", 26 to "Ch_A" and 39 to
/// "Bi_A", so the code is <c>suit × 13 + rank − 1</c> over the suits Cơ, Rô, Chuồn, Bích. Sending the family's number would
/// draw a different card on the table and nothing would say so.
/// </summary>
public static class RongHoKtekCards
{
    /// <summary>The suits in the bundle's order: Cơ (hearts) 0, Rô (diamonds) 1, Chuồn (clubs) 2, Bích (spades) 3.</summary>
    public static int SuitIndex(Suit suit) =>
        Enum.IsDefined(suit) ? 3 - (int)suit : throw new ArgumentOutOfRangeException(nameof(suit), suit, "A suit is 0 to 3.");

    /// <summary>The suit the bundle's suit index names.</summary>
    public static Suit SuitOf(int suitIndex) =>
        suitIndex is >= 0 and < Card.Suits ? (Suit)(3 - suitIndex) : throw new ArgumentOutOfRangeException(nameof(suitIndex), suitIndex, "A suit index is 0 to 3.");

    /// <summary>The card's number on this bundle's wire: 0 (A♥) to 51 (K♠).</summary>
    public static int Code(Card card) => (SuitIndex(card.Suit) * Card.Ranks) + card.Rank - 1;

    /// <summary>The card a wire number names.</summary>
    public static Card Of(int code) =>
        code is >= 0 and < Card.Kinds
            ? new Card((code % Card.Ranks) + 1, SuitOf(code / Card.Ranks))
            : throw new ArgumentOutOfRangeException(nameof(code), code, "A card code is 0 to 51.");
}
