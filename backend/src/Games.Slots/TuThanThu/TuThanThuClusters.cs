namespace Games.Slots.TuThanThu;

/// <summary>One cluster that pays, as a <c>pl</c> line tells it: its symbol, its cells in the order they are told, and its coins.</summary>
/// <param name="Cells">The cluster's cells, its Wilds among them, in the order the line tells them.</param>
public sealed record TuThanThuCluster(short Symbol, IReadOnlyList<int> Cells, int Coins)
{
    /// <summary>How many cells the cluster has, the Wilds counted: what it pays by and what it adds to the bar.</summary>
    public int Size => Cells.Count;
}

/// <summary>
/// Tứ Thần Thú's reading of a grid (Info_1; docs/HOP-DONG-SLOT-CC30-CASCADE.md §2.3), checked on every frame of the recording:
/// <list type="bullet">
/// <item>a cluster of a symbol is a region of its cells and Wilds joined side by side (above, left, below, right), holding one of its
/// cells at the least, of four cells or more, the Wilds counted;</item>
/// <item>a Wild belongs to every cluster it touches, of whatever symbol; Wilds alone are no cluster (TT2);</item>
/// <item>two regions of one symbol are two clusters, two lines.</item>
/// </list>
/// Lines are told symbol by symbol, in the order each symbol first shows scanning row 0 from the left, then row 1, and so on; a symbol's
/// clusters by their first cell; a cluster's cells as a breadth-first walk from its first cell, its neighbours taken above, left, below,
/// right — the recording's order (the client reads the lines whatever their order). Pure.
/// </summary>
public static class TuThanThuClusters
{
    private static readonly int[][] Neighbours =
        [.. Enumerable.Range(0, TuThanThuSymbols.Cells).Select(cell => TuThanThuSymbols.Beside(cell).ToArray())];

    /// <summary>The clusters of a grid that pay; empty when none does.</summary>
    public static IReadOnlyList<TuThanThuCluster> Read(ReadOnlySpan<short> grid)
    {
        if (grid.Length != TuThanThuSymbols.Cells)
        {
            throw new ArgumentException("Twenty-five cells.", nameof(grid));
        }

        List<TuThanThuCluster>? lines = null;
        Span<bool> seen = stackalloc bool[TuThanThuSymbols.Cells];
        Span<int> queue = stackalloc int[TuThanThuSymbols.Cells];
        Span<short> order = stackalloc short[TuThanThuSymbols.Paying.Count];
        var symbols = 0;

        // The symbols in the order they first show, row by row from the top, each row from the left.
        for (var row = 0; row < TuThanThuSymbols.Rows; row++)
        {
            for (var reel = 0; reel < TuThanThuSymbols.Reels; reel++)
            {
                var symbol = grid[(reel * TuThanThuSymbols.Rows) + row];
                if (symbol != TuThanThuSymbols.Wild && order[..symbols].IndexOf(symbol) < 0)
                {
                    order[symbols++] = symbol;
                }
            }
        }

        for (var at = 0; at < symbols; at++)
        {
            var symbol = order[at];
            seen.Clear();
            for (var first = 0; first < TuThanThuSymbols.Cells; first++)
            {
                if (grid[first] != symbol || seen[first])
                {
                    continue;
                }

                // The region of this symbol's cells and the Wilds, walked breadth first from its first cell.
                var head = 0;
                var tail = 0;
                queue[tail++] = first;
                seen[first] = true;
                while (head < tail)
                {
                    foreach (var next in Neighbours[queue[head++]])
                    {
                        if (!seen[next] && (grid[next] == symbol || grid[next] == TuThanThuSymbols.Wild))
                        {
                            seen[next] = true;
                            queue[tail++] = next;
                        }
                    }
                }

                var coins = TuThanThuPaytable.CoinsOf(symbol, tail);
                if (coins > 0)
                {
                    (lines ??= []).Add(new TuThanThuCluster(symbol, queue[..tail].ToArray(), coins));
                }
            }
        }

        return (IReadOnlyList<TuThanThuCluster>?)lines ?? [];
    }
}
