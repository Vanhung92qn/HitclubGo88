using System.Collections;
using System.Numerics;

namespace Games.SamLoc;

/// <summary>
/// A set of distinct cards — a hand, a play, what is left of a deck. An immutable value: every operation returns a new
/// set, and two sets of the same cards are equal. Cards come out in ascending <see cref="Card.Order"/> (3♠ first, 2♥
/// last), which is also the order to put them on the wire: the client shows a hand and a play in the order it receives
/// them and never sorts a hand (SamFullScreenGameView.ts:1288-1302, 923-941).
/// </summary>
public readonly record struct CardSet : IEnumerable<Card>
{
    private const ulong RankMask = (1UL << Card.SuitCount) - 1;
    private const ulong DeckMask = (1UL << Card.DeckSize) - 1;

    // Bit i is the card whose Order is i.
    private readonly ulong _bits;

    private CardSet(ulong bits) => _bits = bits;

    public static CardSet Empty => default;

    public static CardSet FullDeck => new(DeckMask);

    public int Count => BitOperations.PopCount(_bits);

    public bool IsEmpty => _bits == 0;

    /// <summary>The weakest card of the set.</summary>
    public Card Lowest => IsEmpty
        ? throw new InvalidOperationException("An empty set has no lowest card.")
        : Card.FromOrder(BitOperations.TrailingZeroCount(_bits));

    /// <summary>The strongest card of the set.</summary>
    public Card Highest => IsEmpty
        ? throw new InvalidOperationException("An empty set has no highest card.")
        : Card.FromOrder(BitOperations.Log2(_bits));

    /// <summary>The rank (3 to 15) of the weakest card.</summary>
    public int LowestRank => IsEmpty
        ? throw new InvalidOperationException("An empty set has no lowest rank.")
        : Card.LowestRank + (BitOperations.TrailingZeroCount(_bits) / Card.SuitCount);

    /// <summary>The rank (3 to 15) of the strongest card.</summary>
    public int HighestRank => IsEmpty
        ? throw new InvalidOperationException("An empty set has no highest rank.")
        : Card.LowestRank + (BitOperations.Log2(_bits) / Card.SuitCount);

    /// <summary>The set of these cards; a card given twice is an error of the caller.</summary>
    public static CardSet Of(params ReadOnlySpan<Card> cards)
    {
        ulong bits = 0;
        foreach (var card in cards)
        {
            var bit = 1UL << card.Order;
            if ((bits & bit) != 0)
            {
                throw new ArgumentException($"{card} is given twice.", nameof(cards));
            }

            bits |= bit;
        }

        return new CardSet(bits);
    }

    /// <summary>All four cards of a rank (3 to 15).</summary>
    public static CardSet AllOfRank(int rank) => new(RankMask << RankShift(rank));

    public bool Contains(Card card) => (_bits & (1UL << card.Order)) != 0;

    public bool ContainsAll(CardSet other) => (other._bits & ~_bits) == 0;

    public bool Overlaps(CardSet other) => (_bits & other._bits) != 0;

    public CardSet Union(CardSet other) => new(_bits | other._bits);

    public CardSet Intersect(CardSet other) => new(_bits & other._bits);

    public CardSet Except(CardSet other) => new(_bits & ~other._bits);

    /// <summary>How many cards of a rank (3 to 15) the set holds: 0 to 4.</summary>
    public int CountOfRank(int rank) => BitOperations.PopCount((_bits >> RankShift(rank)) & RankMask);

    public IEnumerator<Card> GetEnumerator()
    {
        for (var bits = _bits; bits != 0; bits &= bits - 1)
        {
            yield return Card.FromOrder(BitOperations.TrailingZeroCount(bits));
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public override string ToString() => string.Join(' ', this);

    private static int RankShift(int rank) => rank is >= Card.LowestRank and <= Card.TwoRank
        ? (rank - Card.LowestRank) * Card.SuitCount
        : throw new ArgumentOutOfRangeException(nameof(rank), rank, "A rank is 3 to 15 (14 the ace, 15 the two).");
}
