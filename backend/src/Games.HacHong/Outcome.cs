namespace Games.HacHong;

/// <summary>
/// The three cards a round deals, in the order the dealer turns them (the wire's <c>rs.d</c>). Everything a bet is paid on is read
/// off them the way the client reads it (assets/scripts/T120/HHUtils.ts:101-150): two black cards or more make it black, all three of
/// one suit a flush, three different ranks in a row a straight, two of a rank a pair.
/// <para>
/// A fair round may deal any of the <see cref="HandCount"/> hands, the straight flush included: the jackpot's pattern is not a round's
/// to lay (docs/THIET-KE-HU.md §2, the lead's 2026-12-27), so a straight flush that comes on its own only pays its entries.
/// </para>
/// </summary>
public sealed class Outcome : IEquatable<Outcome>
{
    /// <summary>C(52,3): every set of three different cards.</summary>
    public const int HandCount = 22_100;

    /// <summary>How many of those are a straight flush — the jackpot's pattern: 12 straights × 4 suits.</summary>
    public const int StraightFlushCount = 48;

    private static readonly Lazy<IReadOnlyList<Outcome>> AllHands = new(ListHands);

    private static readonly Lazy<IReadOnlyList<int>> AllStraights = new(ListStraights);

    private readonly int[] _cards;

    private int _winners = -1;

    private Outcome(int[] cards)
    {
        _cards = cards;
    }

    /// <summary>The cards in the order they are dealt — the wire's <c>rs.d</c>.</summary>
    public IReadOnlyList<int> Cards => _cards;

    /// <summary>Two black cards or three: Hắc. Otherwise Hồng (assets/scripts/T120/HHUtils.ts:101-105).</summary>
    public bool IsBlack => _cards.Count(card => Deck.IsBlack(Deck.SuitOf(card))) >= 2;

    /// <summary>All three of one suit (assets/scripts/T120/HHUtils.ts:117-121).</summary>
    public bool IsFlush => _cards.All(card => Deck.SuitOf(card) == Deck.SuitOf(_cards[0]));

    /// <summary>Three different ranks in a row, or ace-queen-king (assets/scripts/T120/HHUtils.ts:122-129).</summary>
    public bool IsStraight => IsStraightOf([.. _cards.Select(Deck.RankOf)]);

    /// <summary>Two cards of the same rank, or three (assets/scripts/T120/HHUtils.ts:130-132).</summary>
    public bool IsPair => Deck.RankOf(_cards[0]) == Deck.RankOf(_cards[1])
        || Deck.RankOf(_cards[1]) == Deck.RankOf(_cards[2])
        || Deck.RankOf(_cards[0]) == Deck.RankOf(_cards[2]);

    /// <summary>A straight and a flush at once: the jackpot's pattern (docs/cong/go88/HOP-DONG-HAC-HONG.md §8.4).</summary>
    public bool IsStraightFlush => IsFlush && IsStraight;

    /// <summary>Every hand of three different cards, each once, sorted within the hand and in a fixed order between them.</summary>
    public static IReadOnlyList<Outcome> Hands => AllHands.Value;

    /// <summary>Whether <paramref name="entry"/> wins on these cards.</summary>
    public bool Wins(BetEntry entry) => entry switch
    {
        BetEntry.Red => !IsBlack,
        BetEntry.Black => IsBlack,
        BetEntry.Straight => IsStraight,
        BetEntry.Pair => IsPair,
        BetEntry.Flush => IsFlush,
        BetEntry.Spade or BetEntry.Club or BetEntry.Diamond or BetEntry.Heart =>
            _cards.Any(card => Deck.SuitOf(card) == Entries.SuitOf(entry)!.Value),
        _ => throw new ArgumentOutOfRangeException(nameof(entry), entry, "Not an entry."),
    };

    /// <summary>The entries this hand pays, by their number — the wire's <c>rs.e</c>.</summary>
    public IReadOnlyList<int> WinningEntries => [.. Entries.All.Where(Wins).Select(entry => (int)entry)];

    /// <summary>
    /// The same, as one bit per entry (bit <c>e</c> for entry <c>e</c>), worked out once: the auto-lose sweep reads it over every one
    /// of the <see cref="HandCount"/> hands.
    /// </summary>
    public int WinningMask
    {
        get
        {
            if (_winners < 0)
            {
                var mask = 0;
                foreach (var entry in Entries.All)
                {
                    mask |= Wins(entry) ? 1 << (int)entry : 0;
                }

                _winners = mask;
            }

            return _winners;
        }
    }

    /// <summary>
    /// Whether the third card could still have made the jackpot's pattern when it was turned: the first two are of one suit and some
    /// rank would have completed a straight. The dealer turns it slowly then (the wire's <c>rs.tc</c> 1, DRAMATIC_CARD;
    /// assets/subgames/hachong/scripts/T120/HHCardResult.ts:122-130). Only how it looks — no money hangs on it.
    /// </summary>
    public bool IsDramaticThirdCard
    {
        get
        {
            if (Deck.SuitOf(_cards[0]) != Deck.SuitOf(_cards[1]))
            {
                return false;
            }

            var (first, second) = (Deck.RankOf(_cards[0]), Deck.RankOf(_cards[1]));
            return first != second && AllStraights.Value.Any(mask => (mask & RankBit(first)) != 0 && (mask & RankBit(second)) != 0);
        }
    }

    public static Outcome Of(IReadOnlyList<int> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        if (cards.Count != Deck.Dealt)
        {
            throw new ArgumentException($"A round deals {Deck.Dealt} cards.", nameof(cards));
        }

        if (!cards.All(Deck.IsCard))
        {
            throw new ArgumentOutOfRangeException(nameof(cards), "Every card is 0..51.");
        }

        if (cards.Distinct().Count() != cards.Count)
        {
            throw new ArgumentException("The three cards are different.", nameof(cards));
        }

        return new Outcome([.. cards]);
    }

    /// <summary>A fair round: three different cards off a shuffled deck, every hand and every order equally likely.</summary>
    public static Outcome Draw(IRandomSource random) => new(Deck.DealWithout(random));

    /// <summary>
    /// The jackpot's pattern in <paramref name="suit"/>: one of the twelve straight flushes of that suit, drawn evenly, its cards in
    /// an order drawn evenly too, so a pop looks like any other deal.
    /// </summary>
    public static Outcome StraightFlush(Suit suit, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (!Deck.IsSuit((int)suit))
        {
            throw new ArgumentOutOfRangeException(nameof(suit), suit, "Not a suit.");
        }

        var straights = AllStraights.Value;
        var ranks = RanksOf(straights[random.NextBelow(straights.Count)]);
        var cards = ranks.Select(rank => Deck.CardOf(rank, suit)).ToArray();
        for (var at = cards.Length - 1; at > 0; at--)
        {
            var pick = random.NextBelow(at + 1);
            (cards[at], cards[pick]) = (cards[pick], cards[at]);
        }

        return new Outcome(cards);
    }

    /// <summary>Every straight flush, 48 of them, each hand sorted — for the tests and for the reconciliation.</summary>
    public static IReadOnlyList<Outcome> StraightFlushes => [.. Hands.Where(hand => hand.IsStraightFlush)];

    public bool Equals(Outcome? other) => other is not null && _cards.AsSpan().SequenceEqual(other._cards);

    public override bool Equals(object? obj) => Equals(obj as Outcome);

    public override int GetHashCode() => HashCode.Combine(_cards[0], _cards[1], _cards[2]);

    public override string ToString() => $"[{string.Join(", ", _cards)}]";

    private static int RankBit(int rank) => 1 << rank;

    /// <summary>Whether three ranks are a straight, read exactly as the client reads it.</summary>
    private static bool IsStraightOf(int[] ranks)
    {
        Array.Sort(ranks);
        return (ranks[2] - ranks[1] == 1 && ranks[1] - ranks[0] == 1)
            || (ranks[0] == 0 && ranks[1] == 11 && ranks[2] == 12);
    }

    /// <summary>The twelve straights as rank masks: ace-two-three up to jack-queen-king, and ace-queen-king.</summary>
    private static List<int> ListStraights()
    {
        var straights = new List<int>(12);
        for (var low = 0; low + 2 < Deck.Ranks; low++)
        {
            straights.Add(RankBit(low) | RankBit(low + 1) | RankBit(low + 2));
        }

        straights.Add(RankBit(0) | RankBit(11) | RankBit(12));
        return straights;
    }

    private static int[] RanksOf(int mask) => [.. Enumerable.Range(0, Deck.Ranks).Where(rank => (mask & RankBit(rank)) != 0)];

    private static List<Outcome> ListHands()
    {
        var hands = new List<Outcome>(HandCount);
        for (var first = 0; first < Deck.Cards; first++)
        {
            for (var second = first + 1; second < Deck.Cards; second++)
            {
                for (var third = second + 1; third < Deck.Cards; third++)
                {
                    hands.Add(new Outcome([first, second, third]));
                }
            }
        }

        return hands;
    }
}
