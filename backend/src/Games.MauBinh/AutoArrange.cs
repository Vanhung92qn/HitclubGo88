using System.Numerics;

namespace Games.MauBinh;

/// <summary>
/// Lays out thirteen cards for a seat that did not say "Xếp xong" in time (owner, 2026-10-27, L6: the server arranges,
/// and never into a foul — a seat that lags or walks away is not made to pay double for it). Every split of 13 into
/// 5 + 5 + 3 is tried — C(13,5) × C(8,5) = 72,072 — and the strongest sound one is kept: the highest "Chi 1" score, then
/// middle, then three-card row, each scored under the version (<see cref="IMauBinhRules.Mark"/>); the first found among equals. Each five- and three-card subset is scored once (1,287 +
/// 286), so a split costs two lookups. "Sound" is the version's judgement, its client's own (<see cref="IMauBinhRules.IsFouled"/>),
/// so the screen never shows "Binh Lủng" for it.
/// </summary>
public static class AutoArrange
{
    private const int Full = (1 << Arrangement.Size) - 1;

    private static readonly int[] Fives = Subsets(5);
    private static readonly int[] Threes = Subsets(3);

    public static Arrangement Best(IReadOnlyList<Card> hand, IMauBinhRules rules)
    {
        ArgumentNullException.ThrowIfNull(hand);
        ArgumentNullException.ThrowIfNull(rules);
        if (hand.Count != Arrangement.Size || hand.Distinct().Count() != Arrangement.Size)
        {
            throw new ArgumentException($"A hand is {Arrangement.Size} distinct cards.", nameof(hand));
        }

        var marks = new int[Full + 1];
        foreach (var mask in Fives)
        {
            marks[mask] = Score(hand, mask, rules);
        }

        foreach (var mask in Threes)
        {
            marks[mask] = Score(hand, mask, rules);
        }

        Arrangement? best = null;
        (int Back, int Middle, int Front) bestMarks = (-1, -1, -1);
        foreach (var back in Fives)
        {
            if (marks[back] < bestMarks.Back)
            {
                // Every split of the rest loses to the best already found.
                continue;
            }

            foreach (var middle in Fives)
            {
                if ((middle & back) != 0)
                {
                    continue;
                }

                var front = Full ^ back ^ middle;
                var tuple = (marks[back], marks[middle], marks[front]);
                if (best is not null && !Above(tuple, bestMarks))
                {
                    continue;
                }

                var candidate = Arrangement.Of([.. Pick(hand, back), .. Pick(hand, middle), .. Pick(hand, front)]);
                if (rules.IsFouled(candidate))
                {
                    continue;
                }

                best = candidate;
                bestMarks = tuple;
            }
        }

        // Every hand has a sound layout, so this never fails; if the scoring ever changed so it did, refusing beats
        // handing the player a foul.
        return best ?? throw new InvalidOperationException("No sound arrangement of these thirteen cards: did the row scoring change?");
    }

    private static bool Above((int Back, int Middle, int Front) a, (int Back, int Middle, int Front) b) =>
        a.Back != b.Back ? a.Back > b.Back : a.Middle != b.Middle ? a.Middle > b.Middle : a.Front > b.Front;

    private static int Score(IReadOnlyList<Card> hand, int mask, IMauBinhRules rules)
    {
        Span<Card> row = stackalloc Card[BitOperations.PopCount((uint)mask)];
        var at = 0;
        for (var i = 0; i < Arrangement.Size; i++)
        {
            if ((mask >> i & 1) != 0)
            {
                row[at++] = hand[i];
            }
        }

        return rules.Mark(row);
    }

    private static IEnumerable<Card> Pick(IReadOnlyList<Card> hand, int mask) =>
        Enumerable.Range(0, Arrangement.Size).Where(i => (mask >> i & 1) != 0).Select(i => hand[i]);

    // Every subset of the thirteen positions of a size, in ascending order of its bit mask.
    private static int[] Subsets(int size) =>
        [.. Enumerable.Range(0, Full + 1).Where(mask => BitOperations.PopCount((uint)mask) == size)];
}
