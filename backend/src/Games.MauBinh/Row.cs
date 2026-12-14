using System.Collections.Immutable;

namespace Games.MauBinh;

/// <summary>
/// The three rows ("chi") of a hand, numbered as the wire and the client number them: the index of a row in a hand's
/// <c>cs</c> (<c>[0..4]</c>, <c>[5..9]</c>, <c>[10..12]</c>) and in a result's <c>gr</c>. The client labels them "Chi 1",
/// "Chi 2", "Chi 3" (BV:1718, 1556, 1391) and shows them in that order.
/// </summary>
public enum RowPosition
{
    /// <summary>"Chi 1": five cards, the strongest.</summary>
    Back = 0,

    /// <summary>"Chi 2": five cards.</summary>
    Middle = 1,

    /// <summary>"Chi 3": three cards, the weakest.</summary>
    Front = 2,
}

/// <summary>What a row is, by the bands of the client's score (BV:1601, 1762, 2910-2930).</summary>
public enum RowKind
{
    HighCard,
    Pair,
    TwoPair,
    Triple,
    Straight,
    Flush,
    FullHouse,
    FourOfAKind,
    StraightFlush,
}

/// <summary>
/// The client's score of a row ("mark", <c>getMark</c>): <c>band + the deciding rank</c>, rank on the client's scale
/// (2 … 14, the ace 14). Bands: 0 high card (always exactly 0) · 68 pair · 136 two pair (the higher pair) · 204 triple
/// · 272 straight (A-2-3-4-5 is 277, 10-J-Q-K-A 286) · 340 flush · 408 full house (the three) · 476 four of a kind ·
/// 544 straight flush. The labels on the screen come from this number. A version scores a row by it, or otherwise where its help
/// image orders rows otherwise (<see cref="IMauBinhRules.Mark"/>); a higher score under the round's version always wins a row.
/// </summary>
public static class RowMark
{
    public const int PairBand = 68;
    public const int TwoPairBand = 136;
    public const int TripleBand = 204;
    public const int StraightBand = 272;
    public const int FlushBand = 340;
    public const int FullHouseBand = 408;
    public const int FourOfAKindBand = 476;
    public const int StraightFlushBand = 544;

    /// <summary>The client's score of three or five cards.</summary>
    public static int Of(IReadOnlyList<Card> row)
    {
        Span<Card> cards = stackalloc Card[Size(row)];
        return ClientRules.Mark(Copy(row, cards));
    }

    /// <summary>The score of three or five cards under a version (<see cref="IMauBinhRules.Mark"/>).</summary>
    public static int Of(IReadOnlyList<Card> row, IMauBinhRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        Span<Card> cards = stackalloc Card[Size(row)];
        return rules.Mark(Copy(row, cards));
    }

    private static int Size(IReadOnlyList<Card> row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Count is 3 or 5 ? row.Count : throw new ArgumentException($"A row is three or five cards, not {row.Count}.", nameof(row));
    }

    private static Span<Card> Copy(IReadOnlyList<Card> row, Span<Card> cards)
    {
        for (var i = 0; i < cards.Length; i++)
        {
            cards[i] = row[i];
        }

        return cards;
    }

    /// <summary>The band a score falls in — the client's own thresholds, each strictly above the band's base.</summary>
    public static RowKind KindOf(int mark) => mark switch
    {
        > StraightFlushBand => RowKind.StraightFlush,
        > FourOfAKindBand => RowKind.FourOfAKind,
        > FullHouseBand => RowKind.FullHouse,
        > FlushBand => RowKind.Flush,
        > StraightBand => RowKind.Straight,
        > TripleBand => RowKind.Triple,
        > TwoPairBand => RowKind.TwoPair,
        > PairBand => RowKind.Pair,
        _ => RowKind.HighCard,
    };
}

/// <summary>
/// Two players' rows against each other. A higher score under the round's version (<see cref="IMauBinhRules.Mark"/>) wins, so
/// the arrow never contradicts the label the client prints over the row. Equal scores break ties the standard way — ranks
/// grouped by how many of each, more first, then higher first — and are a tie only when that is equal too.
/// <para>
/// [Server's own choice, docs/THIET-KE-MAU-BINH.md] The client also has comparisons of its own (<see cref="ClientRules"/>),
/// used live only to say "Binh Lủng" within one hand; between players it never compares anything (it sums the
/// <c>gr</c> the server sends). Those have a bug that calls K-Q-9 against K-Q-8 a tie, so they are not used here.
/// </para>
/// </summary>
public static class RowContest
{
    /// <summary>Positive: <paramref name="a"/> wins the row; negative: <paramref name="b"/> does; 0: a tie.</summary>
    /// <param name="rules">The round's version: what each row scores.</param>
    public static int Compare(IReadOnlyList<Card> a, IReadOnlyList<Card> b, IMauBinhRules rules)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (a.Count != b.Count)
        {
            throw new ArgumentException("Rows compared must be the same size.", nameof(b));
        }

        var byMark = RowMark.Of(a, rules).CompareTo(RowMark.Of(b, rules));
        if (byMark != 0)
        {
            return Math.Sign(byMark);
        }

        var ra = Grouped(a);
        var rb = Grouped(b);
        for (var i = 0; i < ra.Length; i++)
        {
            if (ra[i] != rb[i])
            {
                return ra[i] > rb[i] ? 1 : -1;
            }
        }

        return 0;
    }

    // The ranks in standard order: those held more often first, higher first among equals (a pair of 9s with A-K-2 is
    // 9 9 A K 2; two pair J-J-4-4-A is J J 4 4 A).
    private static ImmutableArray<int> Grouped(IReadOnlyList<Card> row) =>
    [
        .. row.GroupBy(c => c.Rank)
            .OrderByDescending(g => g.Count())
            .ThenByDescending(g => g.Key)
            .SelectMany(g => Enumerable.Repeat(g.Key, g.Count())),
    ];
}
