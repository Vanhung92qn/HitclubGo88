namespace Games.Slots.Cc30;

/// <summary>
/// The family's tumble (docs/THIET-KE-SLOT-CC30-CASCADE.md K1, HOP-DONG-SLOT-CC30-CASCADE.md §1.2): on a grid laid out by reel as the
/// client's <c>mx</c>, row 0 on top, the cells a step takes away go, the cells left fall to the bottom of their reel keeping their order,
/// and new cells fill the reel from row 0 down. Both clients of the family that tumble draw it exactly so and take only the new cells from
/// the next grid (cc30-tuthanthu-9948 SlotReel9948.ts:271-298, cc30-the-xmas-bag-9780 SlotReel9780.ts:123-226): a grid sent otherwise
/// shows the player other cells than the step's. Pure: what fills a cell is the caller's.
/// </summary>
public static class Tumble
{
    /// <summary>The grid after the taken cells go and the reels fill again.</summary>
    /// <typeparam name="T">A cell: a symbol, or a symbol with what it carries (Santa's Elf its multiplier), which falls with it.</typeparam>
    /// <param name="cells">The grid by reel, <paramref name="rows"/> cells a reel.</param>
    /// <param name="taken">The cells that go, by index into <paramref name="cells"/>.</param>
    /// <param name="fill">The new cell at (reel, row), asked reel by reel and, within a reel, row 0 first.</param>
    public static T[] Drop<T>(ReadOnlySpan<T> cells, int rows, ReadOnlySpan<bool> taken, Func<int, int, T> fill)
    {
        ArgumentNullException.ThrowIfNull(fill);
        if (rows < 1 || cells.Length % rows != 0 || taken.Length != cells.Length)
        {
            throw new ArgumentException("A grid of whole reels, and one mark a cell.", nameof(cells));
        }

        var after = new T[cells.Length];
        for (var reel = 0; reel < cells.Length / rows; reel++)
        {
            var top = reel * rows;
            var kept = 0;
            for (var row = 0; row < rows; row++)
            {
                kept += taken[top + row] ? 0 : 1;
            }

            var fresh = rows - kept;
            for (var row = 0; row < fresh; row++)
            {
                after[top + row] = fill(reel, row);
            }

            var at = top + fresh;
            for (var row = 0; row < rows; row++)
            {
                if (!taken[top + row])
                {
                    after[at++] = cells[top + row];
                }
            }
        }

        return after;
    }

    /// <summary>How many new cells a reel takes in a tumble: as many as it lost, at its top.</summary>
    public static int FreshOf(ReadOnlySpan<bool> taken, int rows, int reel)
    {
        var fresh = 0;
        for (var row = 0; row < rows; row++)
        {
            fresh += taken[(reel * rows) + row] ? 1 : 0;
        }

        return fresh;
    }
}
