namespace Games.Slots.Cc30;

/// <summary>A cell as the line reader sees it: its symbol, and whether it stands in for any symbol.</summary>
/// <param name="Symbol">The version's symbol; <see cref="Breaks"/> for one no line pays (a Scatter, a pin).</param>
/// <param name="Wild">The cell stands in for every symbol a line pays; its own symbol is the version's wild.</param>
public readonly record struct LineCell(int Symbol, bool Wild)
{
    /// <summary>The symbol of a cell no line reads past.</summary>
    public const int Breaks = -1;
}

/// <summary>What one line pays: its best combination, read from its first cell.</summary>
/// <param name="Line">The line's number, from 1, as the client numbers it (PAY_LINE_MATRIX).</param>
/// <param name="Symbol">What the combination is of: the version's wild for a run of wilds alone.</param>
/// <param name="Count">How many cells of the line, from the first, the combination takes.</param>
/// <param name="Cells">Those cells, the grid's indices, left to right.</param>
/// <param name="Value">What the version made of it (<see cref="PayLines.Read"/>'s value): above zero.</param>
public sealed record LinePay(int Line, int Symbol, int Count, IReadOnlyList<int> Cells, long Value);

/// <summary>
/// The fixed lines of a version (docs/THIET-KE-SLOT-CC30-RESPIN.md §4 L3): each line is a cell of each reel, left to right, and pays
/// one combination from its first cell — the one the version values most of the two it may be: the run of wilds it starts with, as
/// the wild's own combination, or the run of the first other symbol with the wilds before and among it. The version values a
/// combination (its table, and whatever multiplies it: Bí Ngô's wild multipliers, Momotaro's pheasants); this reads no money. The
/// family's 243 ways read otherwise (<see cref="WaysTable"/>).
/// </summary>
public sealed class PayLines
{
    private readonly int[][] _lines;

    /// <param name="lines">Each line's cells, the grid's indices, one per reel left to right; every line as long as the others.</param>
    /// <param name="cells">How many cells the grid has: every index of a line is one of them.</param>
    public PayLines(IReadOnlyList<IReadOnlyList<int>> lines, int cells)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Count == 0 || lines.Any(line => line.Count < 2 || line.Count != lines[0].Count || line.Any(cell => cell < 0 || cell >= cells)))
        {
            throw new ArgumentException("A version has lines, each a cell of every reel of its grid.", nameof(lines));
        }

        _lines = [.. lines.Select(line => line.ToArray())];
        Cells = cells;
    }

    /// <summary>How many lines the version pays.</summary>
    public int Count => _lines.Length;

    /// <summary>How many cells the grid has.</summary>
    public int Cells { get; }

    /// <summary>A line's cells, left to right; the line numbered from 1.</summary>
    public IReadOnlyList<int> CellsOf(int line) => _lines[line - 1];

    /// <summary>
    /// What each line of the grid pays: its best combination of at least <paramref name="least"/> cells, by
    /// <paramref name="value"/> — zero for one that pays nothing. A run of wilds and a run of a symbol that come to the same are told
    /// as the symbol's (Frankenstein's recorded frames). Lines that pay nothing are left out, the others in line order.
    /// </summary>
    /// <param name="grid">Every cell of the grid, by index.</param>
    /// <param name="wild">The symbol a run of wilds alone is told as.</param>
    /// <param name="value">What a combination is worth: its symbol, its count, its cells.</param>
    public IReadOnlyList<LinePay> Read(IReadOnlyList<LineCell> grid, int wild, int least, Func<int, int, IReadOnlyList<int>, long> value)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(value);
        if (grid.Count != Cells || least < 1)
        {
            throw new ArgumentException("A grid of the version's cells, and combinations of one cell or more.");
        }

        var pays = new List<LinePay>();
        for (var at = 0; at < _lines.Length; at++)
        {
            var line = _lines[at];
            var wilds = 0;
            while (wilds < line.Length && grid[line[wilds]].Wild)
            {
                wilds++;
            }

            LinePay? best = null;
            if (wilds >= least)
            {
                best = Pay(at + 1, wild, line, wilds, value);
            }

            if (wilds < line.Length && grid[line[wilds]].Symbol is var symbol and not LineCell.Breaks)
            {
                var count = wilds + 1;
                while (count < line.Length && (grid[line[count]].Wild || grid[line[count]].Symbol == symbol))
                {
                    count++;
                }

                if (count >= least && Pay(at + 1, symbol, line, count, value) is { } run && (best is null || run.Value >= best.Value))
                {
                    best = run;
                }
            }

            if (best is not null)
            {
                pays.Add(best);
            }
        }

        return pays;
    }

    private static LinePay? Pay(int number, int symbol, int[] line, int count, Func<int, int, IReadOnlyList<int>, long> value)
    {
        var cells = line[..count];
        var worth = value(symbol, count, cells);
        return worth > 0 ? new LinePay(number, symbol, count, cells, worth) : null;
    }
}
