using System.Collections;
using System.Numerics;

namespace Games.Catte;

/// <summary>
/// A set of distinct cards — a hand, what is left of a deck. An immutable value: every operation returns a new set, and two
/// sets of the same cards are equal. Cards come out in ascending <see cref="Card.Code"/> (A♠ first, K♥ last), which is also
/// the order a set is put on the wire in.
/// </summary>
public readonly record struct CardSet : IEnumerable<Card>
{
    private const ulong FaceMask = (1UL << Card.SuitCount) - 1;
    private const ulong DeckMask = (1UL << Card.DeckSize) - 1;

    // Bit i is the card whose Code is i.
    private readonly ulong _bits;

    private CardSet(ulong bits) => _bits = bits;

    public static CardSet Empty => default;

    public static CardSet FullDeck => new(DeckMask);

    public int Count => BitOperations.PopCount(_bits);

    public bool IsEmpty => _bits == 0;

    /// <summary>The lowest card by <see cref="Card.Rank"/>, the lowest suit first among equal ranks.</summary>
    public Card LowestRank => IsEmpty
        ? throw new InvalidOperationException("An empty set has no lowest card.")
        : this.MinBy(card => (card.Rank * Card.SuitCount) + (int)card.Suit);

    /// <summary>The 52 bits of the set, bit i for code i: a key for tables, never a value on the wire.</summary>
    internal ulong Bits => _bits;

    /// <summary>The set of these cards; a card given twice is an error of the caller.</summary>
    public static CardSet Of(params ReadOnlySpan<Card> cards)
    {
        ulong bits = 0;
        foreach (var card in cards)
        {
            var bit = 1UL << card.Code;
            if ((bits & bit) != 0)
            {
                throw new ArgumentException($"{card} is given twice.", nameof(cards));
            }

            bits |= bit;
        }

        return new CardSet(bits);
    }

    public bool Contains(Card card) => (_bits & (1UL << card.Code)) != 0;

    public bool Overlaps(CardSet other) => (_bits & other._bits) != 0;

    public CardSet Union(CardSet other) => new(_bits | other._bits);

    public CardSet Except(CardSet other) => new(_bits & ~other._bits);

    public CardSet With(Card card) => new(_bits | (1UL << card.Code));

    public CardSet Without(Card card) => new(_bits & ~(1UL << card.Code));

    /// <summary>How many cards of a face (1 to 13) the set holds: 0 to 4.</summary>
    public int CountOfFace(int face) => face is >= Card.AceFace and <= Card.KingFace
        ? BitOperations.PopCount((_bits >> ((face - 1) * Card.SuitCount)) & FaceMask)
        : throw new ArgumentOutOfRangeException(nameof(face), face, "A face is 1 (A) to 13 (K).");

    /// <summary>The cards of one suit.</summary>
    public CardSet OfSuit(Suit suit)
    {
        var bits = 0UL;
        for (var face = 0; face < Card.KingFace; face++)
        {
            bits |= 1UL << ((face * Card.SuitCount) + (int)suit);
        }

        return new CardSet(_bits & bits);
    }

    public IEnumerator<Card> GetEnumerator()
    {
        for (var bits = _bits; bits != 0; bits &= bits - 1)
        {
            yield return new Card(BitOperations.TrailingZeroCount(bits));
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public override string ToString() => string.Join(' ', this);
}
