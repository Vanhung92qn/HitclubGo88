namespace Games.XiDach;

/// <summary>
/// What a hand is, as the rules image names it (docs/lich-su/HOP-DONG-XI-HOANG-GIA.md §11.3) — each maps to one of the client's strengths
/// (Config3966.ts:217-226). Whether a <see cref="Point"/> hand is under age ("non") depends on whose it is: a player needs 16, the
/// dealer 15 (<see cref="Hand.IsUnderage"/>).
/// </summary>
public enum HandKind
{
    /// <summary>2 to 4 cards, not above 21 — "điểm" (POINT); under age is "non" (LOWER_POINT).</summary>
    Point = 0,

    /// <summary>Above 21, below 28 at its lowest — "quắc" (BUSTED).</summary>
    Busted = 1,

    /// <summary>28 or more even at its lowest: lost whatever the dealer does (the rules image) — OVER_POINT.</summary>
    OverPoint = 2,

    /// <summary>Five cards not above 21 — "ngũ linh" (FIVE_CARD).</summary>
    FiveCards = 3,

    /// <summary>The first two cards: an ace and a ten, jack, queen or king — "xì dách" (BLACKJACK).</summary>
    Blackjack = 4,

    /// <summary>The first two cards: two aces — "xì bàng" (DOUBLE_ACES).</summary>
    DoubleAces = 5,
}

/// <summary>
/// What 2 to 5 cards count under the owner's ace rule (Q3, 2026-11-06): with two cards an ace counts 10 or 11, with three 1 or 10, with
/// four or five 1. The hand counts the best total not above 21 that its aces allow, else its lowest. Pure and total; a hand's cards are
/// distinct (one deck).
/// </summary>
public sealed class Hand
{
    /// <summary>21: above it a hand is "quắc".</summary>
    public const int Best = 21;

    /// <summary>A hand holds at most five cards (the client lays out five, CardManager3966.ts:197, 660).</summary>
    public const int MostCards = 5;

    /// <summary>A player under 16 when the dealer checks is "non" and loses (the rules image).</summary>
    public const int PlayerAge = 16;

    /// <summary>The dealer needs only 15 to check every hand (the rules image).</summary>
    public const int DealerAge = 15;

    /// <summary>From 28 — at its lowest — a hand loses whatever the dealer does (the rules image).</summary>
    public const int OverPointFrom = 28;

    private Hand(IReadOnlyList<Card> cards, int total, int low, int lowest, HandKind kind)
    {
        Cards = cards;
        Total = total;
        Low = low;
        Lowest = lowest;
        Kind = kind;
    }

    /// <summary>The cards, in the order they came.</summary>
    public IReadOnlyList<Card> Cards { get; }

    /// <summary>The best total not above 21 the aces allow; when none is, the lowest.</summary>
    public int Total { get; }

    /// <summary>The lowest total not above 21 the aces allow (equal to <see cref="Total"/> when there is one choice); when none is, <see cref="Total"/>.</summary>
    public int Low { get; }

    /// <summary>The lowest total whatever the aces: what decides <see cref="HandKind.OverPoint"/>.</summary>
    public int Lowest { get; }

    public HandKind Kind { get; }

    /// <summary>A Xì Bàng or a Xì Dách: decided at the deal, the hand never draws.</summary>
    public bool IsNatural => Kind is HandKind.Blackjack or HandKind.DoubleAces;

    /// <summary>Above 21: "quắc", of either weight.</summary>
    public bool IsBusted => Kind is HandKind.Busted or HandKind.OverPoint;

    /// <summary>The aces left a choice between two totals not above 21: the client shows them as <c>"low/high"</c>.</summary>
    public bool HasTwoTotals => Low != Total;

    /// <summary>
    /// The hand may take another card: not a natural, under five cards, not at 21, not above it — at 21, at five cards and above 21 a
    /// hand stops by itself (THIET-KE R13).
    /// </summary>
    public bool CanDraw => !IsNatural && Cards.Count < MostCards && Total < Best;

    /// <summary>A plain hand under <paramref name="age"/>: "non" (a player's age is 16, the dealer's 15).</summary>
    public bool IsUnderage(int age) => Kind == HandKind.Point && Total < age;

    /// <summary>The hand <paramref name="cards"/> make: 2 to 5 distinct cards.</summary>
    public static Hand Of(IReadOnlyList<Card> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        if (cards.Count is < 2 or > MostCards)
        {
            throw new ArgumentException($"A hand has 2 to {MostCards} cards, not {cards.Count}.", nameof(cards));
        }

        if (cards.Distinct().Count() != cards.Count)
        {
            throw new ArgumentException("A hand's cards are distinct: one deck.", nameof(cards));
        }

        var owned = cards.ToArray();
        var aces = 0;
        var faces = 0;
        foreach (var card in owned)
        {
            if (card.IsAce)
            {
                aces++;
            }
            else
            {
                faces += card.FacePoints;
            }
        }

        var (lowAce, highAce) = AceValues(owned.Length);
        var best = -1;
        var low = int.MaxValue;
        var lowest = int.MaxValue;
        for (var high = 0; high <= aces; high++)
        {
            var total = faces + (high * highAce) + ((aces - high) * lowAce);
            lowest = Math.Min(lowest, total);
            if (total <= Best)
            {
                best = Math.Max(best, total);
                low = Math.Min(low, total);
            }
        }

        var counted = best >= 0 ? best : lowest;
        var kind = KindOf(owned, aces, counted, lowest);
        return new Hand(owned, counted, best >= 0 ? low : counted, lowest, kind);
    }

    /// <summary>The hand with one more card.</summary>
    public Hand With(Card card) => Of([.. Cards, card]);

    /// <summary>What an ace may count in a hand of <paramref name="cards"/> cards (Q3): two cards 10 or 11, three 1 or 10, four or five 1.</summary>
    public static (int Low, int High) AceValues(int cards) => cards switch
    {
        2 => (10, 11),
        3 => (1, 10),
        4 or 5 => (1, 1),
        _ => throw new ArgumentOutOfRangeException(nameof(cards), cards, $"A hand has 2 to {MostCards} cards."),
    };

    private static HandKind KindOf(Card[] cards, int aces, int total, int lowest)
    {
        if (cards.Length == 2 && aces == 2)
        {
            return HandKind.DoubleAces;
        }

        if (cards.Length == 2 && aces == 1 && (cards[0].IsTenValued || cards[1].IsTenValued))
        {
            return HandKind.Blackjack;
        }

        if (lowest >= OverPointFrom)
        {
            return HandKind.OverPoint;
        }

        if (total > Best)
        {
            return HandKind.Busted;
        }

        return cards.Length == MostCards ? HandKind.FiveCards : HandKind.Point;
    }
}
