using System.Collections.Immutable;
using System.Numerics;

namespace Games.Poker;

/// <summary>
/// The kinds of a five-card hand, weakest first. The numbers are the client's: they travel as <c>rh</c> and it names them
/// "Mậu thầu", "Đôi", "Thú", "Xám", "Sảnh", "Thùng", "Cù lũ", "Tứ Quý", "Thùng Phá Sảnh", "TPS Thượng"
/// (AlonePokerFullScreenGameView.ts:2116-2120; AlonePokerMessageCode.ts:43-52).
/// </summary>
public enum HandCategory : byte
{
    HighCard = 0,
    Pair = 1,
    TwoPair = 2,
    Triple = 3,
    Straight = 4,
    Flush = 5,
    FullHouse = 6,
    FourOfAKind = 7,
    StraightFlush = 8,

    /// <summary>10-J-Q-K-A of one suit: the highest straight flush, named on its own. It compares as one.</summary>
    RoyalFlush = 9,
}

/// <summary>
/// What a hand is worth, as one number: of two hands the greater value wins, equal values tie. A five-card hand has one of
/// exactly 7,462 values (Games.Poker.Tests.HandEvaluatorTests counts them over all 2,598,960).
/// </summary>
/// <remarks>
/// The bits: the kind (0 to 8, the royal flush being the straight flush to the ace) above five ranks of 4 bits each, most
/// significant first — the ranks that decide within the kind, in the order they decide it: the four of a kind then its
/// kicker; the three then the pair; the top card of a straight (5 for A-2-3-4-5); the two pairs, high first, then the
/// kicker; the pair then three kickers; the five cards of a flush or of a high card, high first. Unused ranks are 0.
/// </remarks>
public readonly record struct HandValue : IComparable<HandValue>
{
    internal const int RankBits = 4;
    internal const int Ranks = 5;

    private const int RankMask = (1 << RankBits) - 1;
    private const int KindShift = RankBits * Ranks;

    internal HandValue(int value) => Value = value;

    /// <summary>The value itself: a greater number is a better hand.</summary>
    public int Value { get; }

    /// <summary>The kind, as the client names it — a straight flush to the ace is <see cref="HandCategory.RoyalFlush"/>.</summary>
    public HandCategory Category
    {
        get
        {
            var kind = (HandCategory)(Value >> KindShift);
            return kind == HandCategory.StraightFlush && ((Value >> (KindShift - RankBits)) & RankMask) == Card.AceRank ? HandCategory.RoyalFlush : kind;
        }
    }

    public int CompareTo(HandValue other) => Value.CompareTo(other.Value);

    public static bool operator <(HandValue left, HandValue right) => left.Value < right.Value;

    public static bool operator >(HandValue left, HandValue right) => left.Value > right.Value;

    public static bool operator <=(HandValue left, HandValue right) => left.Value <= right.Value;

    public static bool operator >=(HandValue left, HandValue right) => left.Value >= right.Value;

    internal static HandValue Of(HandCategory kind, ReadOnlySpan<int> ranks)
    {
        var value = (int)kind;
        for (var i = 0; i < Ranks; i++)
        {
            value = (value << RankBits) | (i < ranks.Length ? ranks[i] : 0);
        }

        return new HandValue(value);
    }
}

/// <summary>
/// The value of the best five cards among five to seven (two of a seat's own and the board's): Texas Hold'em's ranking,
/// suits never compared. The ace is high, and low only in A-2-3-4-5; a straight does not turn the corner (K-A-2-3-4 is none).
/// </summary>
public static class HandEvaluator
{
    /// <summary>The cards a hand is made of.</summary>
    public const int HandSize = 5;

    /// <summary>The most cards a hand is chosen from: two of the seat's own and five of the board.</summary>
    public const int MostCards = 7;

    private const int Run = 0b11111;

    /// <summary>The value of the best five of <paramref name="cards"/>: five to seven different cards.</summary>
    public static HandValue Evaluate(ReadOnlySpan<Card> cards)
    {
        if (cards.Length is < HandSize or > MostCards)
        {
            throw new ArgumentException($"A hand is chosen from {HandSize} to {MostCards} cards, not {cards.Length}.", nameof(cards));
        }

        // Bit r of a mask is rank r (2 to 14).
        Span<int> counts = stackalloc int[Card.AceRank + 1];
        Span<int> suits = stackalloc int[Card.SuitCount];
        var ranks = 0;
        var seen = 0UL;
        foreach (var card in cards)
        {
            var bit = 1UL << card.Code;
            if ((seen & bit) != 0)
            {
                throw new ArgumentException($"{card} is given twice.", nameof(cards));
            }

            seen |= bit;
            counts[card.Rank]++;
            suits[(int)card.Suit] |= 1 << card.Rank;
            ranks |= 1 << card.Rank;
        }

        // Seven cards hold five of one suit at most once.
        var flush = 0;
        foreach (var suit in suits)
        {
            if (BitOperations.PopCount((uint)suit) >= HandSize)
            {
                flush = suit;
            }
        }

        Span<int> order = stackalloc int[HandValue.Ranks];
        if (flush != 0 && StraightTop(flush) is var flushTop and > 0)
        {
            order[0] = flushTop;
            return HandValue.Of(HandCategory.StraightFlush, order[..1]);
        }

        var four = Highest(counts, 4, besides: 0);
        if (four > 0)
        {
            order[0] = four;
            var kicker = Take(ranks & ~(1 << four), order[1..], 1);
            return HandValue.Of(HandCategory.FourOfAKind, order[..(1 + kicker)]);
        }

        var three = Highest(counts, 3, besides: 0);
        var pairToThree = three > 0 ? Highest(counts, 2, besides: three) : 0;
        if (pairToThree > 0)
        {
            order[0] = three;
            order[1] = pairToThree;
            return HandValue.Of(HandCategory.FullHouse, order[..2]);
        }

        if (flush != 0)
        {
            return HandValue.Of(HandCategory.Flush, order[..Take(flush, order, HandSize)]);
        }

        if (StraightTop(ranks) is var top and > 0)
        {
            order[0] = top;
            return HandValue.Of(HandCategory.Straight, order[..1]);
        }

        if (three > 0)
        {
            order[0] = three;
            return HandValue.Of(HandCategory.Triple, order[..(1 + Take(ranks & ~(1 << three), order[1..], 2))]);
        }

        var high = Highest(counts, 2, besides: 0);
        var low = high > 0 ? Highest(counts, 2, besides: high) : 0;
        if (low > 0)
        {
            order[0] = high;
            order[1] = low;
            return HandValue.Of(HandCategory.TwoPair, order[..(2 + Take(ranks & ~(1 << high) & ~(1 << low), order[2..], 1))]);
        }

        if (high > 0)
        {
            order[0] = high;
            return HandValue.Of(HandCategory.Pair, order[..(1 + Take(ranks & ~(1 << high), order[1..], 3))]);
        }

        return HandValue.Of(HandCategory.HighCard, order[..Take(ranks, order, HandSize)]);
    }

    /// <summary>
    /// The five cards of <paramref name="cards"/> that make its value (the client lights them up: <c>ph</c>,
    /// AlonePokerFullScreenGameView.ts:1125-1167). When several fives make it, the first in the order of the cards given —
    /// the same cards always give the same five.
    /// </summary>
    public static ImmutableArray<Card> BestFive(ReadOnlySpan<Card> cards)
    {
        var best = Evaluate(cards);
        Span<int> at = stackalloc int[HandSize];
        Span<Card> five = stackalloc Card[HandSize];
        for (var i = 0; i < HandSize; i++)
        {
            at[i] = i;
        }

        while (true)
        {
            for (var i = 0; i < HandSize; i++)
            {
                five[i] = cards[at[i]];
            }

            if (Evaluate(five) == best)
            {
                return [.. five];
            }

            // The next five indices in lexicographic order; the value is always made by one of them.
            var move = HandSize - 1;
            while (at[move] == cards.Length - HandSize + move)
            {
                move--;
            }

            at[move]++;
            for (var i = move + 1; i < HandSize; i++)
            {
                at[i] = at[i - 1] + 1;
            }
        }
    }

    // The top card of the highest five ranks in a row in the mask, the ace also below the two; 0 when there is none.
    private static int StraightTop(int mask)
    {
        var withLowAce = mask | (((mask >> Card.AceRank) & 1) << 1);
        for (var top = Card.AceRank; top >= HandSize; top--)
        {
            if (((withLowAce >> (top - (HandSize - 1))) & Run) == Run)
            {
                return top;
            }
        }

        return 0;
    }

    // The highest rank held at least `times` times, other than `besides`; 0 when there is none.
    private static int Highest(ReadOnlySpan<int> counts, int times, int besides)
    {
        for (var rank = Card.AceRank; rank >= Card.LowestRank; rank--)
        {
            if (rank != besides && counts[rank] >= times)
            {
                return rank;
            }
        }

        return 0;
    }

    // Writes the `count` highest ranks of the mask into `into`, high first; says how many it wrote.
    private static int Take(int mask, Span<int> into, int count)
    {
        var written = 0;
        for (var rank = Card.AceRank; rank >= Card.LowestRank && written < count; rank--)
        {
            if ((mask & (1 << rank)) != 0)
            {
                into[written++] = rank;
            }
        }

        return written;
    }
}
