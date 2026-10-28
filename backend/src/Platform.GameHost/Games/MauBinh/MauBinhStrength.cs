using System.Collections.Immutable;
using System.Numerics;
using Games.MauBinh;

namespace Platform.GameHost.Games.MauBinh;

/// <summary>
/// How strong thirteen dealt cards are, for the admin's deal levers (docs/THIET-KE-CAN-THIEP-GAME-BAI.md §5): a Mậu Binh
/// the hand can declare above any rows, the better paid first; any other hand by the marks of its rows laid out greedily —
/// the strongest five of the thirteen, the strongest five of the eight left, the three left (the client's own mark of a
/// row, <see cref="RowMark.Of"/>). About 1,350 marks a hand, where the machine's own layout
/// (<see cref="AutoArrange"/>) tries 72,072 splits: this only ORDERS hands for the levers, it lays out nothing.
/// </summary>
internal static class MauBinhStrength
{
    /// <summary>Every hand that can declare a Mậu Binh is above this; no rows reach it (three rows mark below 1,700).</summary>
    public const long Natural = 1_000_000;

    private const int PayoutWeight = 1_000;
    private const int Five = Arrangement.FiveRowSize;
    private const int Rest = Arrangement.Size - Five;

    private static readonly int[] FivesOfThirteen = Subsets(Arrangement.Size, Five);
    private static readonly int[] FivesOfEight = Subsets(Rest, Five);

    public static long Of(ImmutableArray<Card> hand)
    {
        if (NaturalOf(hand) is { } natural)
        {
            return Natural + ((long)Naturals.Payout(natural) * PayoutWeight);
        }

        var (back, rest) = Strongest(hand, FivesOfThirteen);
        var (middle, front) = Strongest(rest, FivesOfEight);
        return back + middle + RowMark.Of(front);
    }

    /// <summary>
    /// The Mậu Binh this hand can declare, or none: one of the cards alone (six pairs, five pairs and a triple, one colour,
    /// a dragon — any layout shows it), or three flushes when the suits split into rows of five, five and three.
    /// (Three straights is never looked for: no layout is tried.)
    /// </summary>
    public static NaturalKind? NaturalOf(ImmutableArray<Card> hand)
    {
        if (Naturals.Of(Arrangement.Of(hand)) is { } natural)
        {
            return natural;
        }

        return ThreeFlushes(hand) is { } flushes ? Naturals.Of(flushes) : null;
    }

    // The strongest row of the given size among the cards, and the cards it leaves.
    private static (int Mark, Card[] Left) Strongest(IReadOnlyList<Card> cards, int[] masks)
    {
        var row = new Card[Five];
        var best = -1;
        var bestMask = 0;
        foreach (var mask in masks)
        {
            var at = 0;
            for (var i = 0; i < cards.Count; i++)
            {
                if ((mask >> i & 1) != 0)
                {
                    row[at++] = cards[i];
                }
            }

            var mark = RowMark.Of(row);
            if (mark > best)
            {
                best = mark;
                bestMask = mask;
            }
        }

        var left = new Card[cards.Count - Five];
        var next = 0;
        for (var i = 0; i < cards.Count; i++)
        {
            if ((bestMask >> i & 1) == 0)
            {
                left[next++] = cards[i];
            }
        }

        return (best, left);
    }

    // Rows of one suit each — five, five, three in wire order — when the suits' counts allow it: 13, 10 + 3, 8 + 5 or 5 + 5 + 3.
    private static Arrangement? ThreeFlushes(ImmutableArray<Card> hand)
    {
        var suits = hand.GroupBy(card => card.Suit).Select(suit => suit.ToList()).OrderByDescending(suit => suit.Count).ToList();
        var counts = suits.Select(suit => suit.Count).ToArray();
        List<Card> layout = counts switch
        {
            [13] or [10, 3] or [5, 5, 3] => [.. suits.SelectMany(suit => suit)],
            [8, 5] => [.. suits[1], .. suits[0]],
            _ => [],
        };

        return layout.Count == Arrangement.Size ? Arrangement.Of(layout) : null;
    }

    // Every subset of the first n positions of a size, as bit masks.
    private static int[] Subsets(int n, int size) =>
        [.. Enumerable.Range(0, 1 << n).Where(mask => BitOperations.PopCount((uint)mask) == size)];
}
