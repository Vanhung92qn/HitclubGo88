namespace Games.Slots.Cc30;

/// <summary>
/// What one pay line won, as the frames tell it back to the client (<c>payLines</c> / <c>pl</c>).
/// </summary>
/// <remarks>
/// Named for the client's own <c>payLines</c>, and not <c>LineWin</c>: <see cref="Games.Slots.LineWin"/>, of the older big-slot
/// family, holds that name in the enclosing namespace, which wins over a file's <c>using</c>, so a <c>LineWin</c> here would read
/// as that other record in every file of this family.
/// </remarks>
/// <param name="Line">The line's number, 1-based, in the order the version declares its lines: the client's own <c>PAY_LINE_MATRIX</c> index, which it reads back to draw the line.</param>
/// <param name="Symbol">The symbol that paid, in the version's own codes; the Wild where a run of Wilds alone paid best.</param>
/// <param name="Run">How many cells the win runs from the first reel, the Wilds that stood in counted.</param>
/// <param name="Coins">What the line paid, in coins.</param>
public readonly record struct PayLineWin(int Line, short Symbol, int Run, long Coins);

/// <summary>
/// A cc30 version's fixed pay lines: which cell of each reel a line takes, on a grid of any size, and what those cells pay. The
/// reading itself is <see cref="LinePays"/>, the one reader of the line (docs/THIET-KE-SLOT-LON.md §3): from the first reel
/// rightwards, the Wild standing in and running on its own, one pay a line, the best of its readings.
/// </summary>
/// <remarks>
/// <see cref="LinePays"/> knows one Wild. A version with several Wild cells of its own (the Mascots of Nhịp Điệu Sân Cỏ) folds
/// them into that one code before it reads, and tells its own codes back in its frames.
/// </remarks>
public sealed class LineTable
{
    private readonly int[][] _lines;
    private readonly LinePays _pays;

    /// <param name="pays">What a line's cells pay.</param>
    /// <param name="reels">How many reels the grid shows.</param>
    /// <param name="rows">How many rows a reel shows.</param>
    /// <param name="lines">The lines in the version's own order, the first of them line 1: each the row it takes on reel 0, reel 1, … , one entry a reel, row 0 at the top.</param>
    public LineTable(LinePays pays, int reels, int rows, IEnumerable<IReadOnlyList<int>> lines)
    {
        ArgumentNullException.ThrowIfNull(pays);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentOutOfRangeException.ThrowIfLessThan(reels, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(rows, 1);

        _pays = pays;
        Reels = reels;
        Rows = rows;
        _lines = [.. lines.Select(line => Row(line, reels, rows))];
        if (_lines.Length == 0)
        {
            throw new ArgumentException("A table has at least one line.", nameof(lines));
        }
    }

    /// <summary>How many reels the grid shows.</summary>
    public int Reels { get; }

    /// <summary>How many rows a reel shows.</summary>
    public int Rows { get; }

    /// <summary>How many lines the version pays on.</summary>
    public int Count => _lines.Length;

    /// <summary>The row a line takes on each reel; <paramref name="line"/> is 1-based, as <see cref="PayLineWin.Line"/> tells it.</summary>
    public IReadOnlyList<int> Of(int line)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(line, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(line, _lines.Length);
        return _lines[line - 1];
    }

    /// <summary>
    /// What these cells win, line by line in the version's order; a line that pays nothing is left out. Pure: the same cells
    /// always win the same.
    /// </summary>
    /// <param name="cells">The grid by reel, <see cref="Rows"/> cells a reel: cell (reel, row) is <c>cells[(reel * Rows) + row]</c>.</param>
    /// <param name="coinsPerLine">The coins staked on one line; one coin a line on every cc30 version so far.</param>
    /// <exception cref="InvalidOperationException">The pay table pops a jackpot on a full line. No cc30 version does: its pop would be dropped here, so the table is refused.</exception>
    public IReadOnlyList<PayLineWin> Read(ReadOnlySpan<short> cells, long coinsPerLine = 1)
    {
        if (cells.Length != Reels * Rows)
        {
            throw new ArgumentException($"A grid of {Reels} reels of {Rows} rows.", nameof(cells));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(coinsPerLine, 1);

        var wins = new List<PayLineWin>();
        Span<short> run = stackalloc short[Reels];
        for (var at = 0; at < _lines.Length; at++)
        {
            var rows = _lines[at];
            for (var reel = 0; reel < Reels; reel++)
            {
                run[reel] = cells[(reel * Rows) + rows[reel]];
            }

            var read = _pays.Read(run);
            if (read.Pops)
            {
                throw new InvalidOperationException("A cc30 line never pops the jackpot: a version that pops reads its own pop, so this table names no jackpot symbol.");
            }

            if (read.RateBp > 0)
            {
                wins.Add(new PayLineWin(at + 1, read.Symbol, read.Run, PayRates.Pay(coinsPerLine, read.RateBp)));
            }
        }

        return wins;
    }

    /// <summary>The cells one win covers: its line's cell on each of the reels its run reaches, ascending.</summary>
    public IReadOnlyList<int> Lit(PayLineWin win)
    {
        var rows = Of(win.Line);
        if (win.Run < 1 || win.Run > Reels)
        {
            throw new ArgumentOutOfRangeException(nameof(win), win.Run, $"A win runs over one to {Reels} reels.");
        }

        var lit = new int[win.Run];
        for (var reel = 0; reel < win.Run; reel++)
        {
            lit[reel] = (reel * Rows) + rows[reel];
        }

        Array.Sort(lit);
        return lit;
    }

    /// <summary>The cells these wins cover between them, ascending, each once: what <c>Cc30SlotGrid.Lit</c> is told.</summary>
    public IReadOnlyList<int> Lit(IEnumerable<PayLineWin> wins)
    {
        ArgumentNullException.ThrowIfNull(wins);
        var lit = new SortedSet<int>();
        foreach (var win in wins)
        {
            lit.UnionWith(Lit(win));
        }

        return [.. lit];
    }

    private static int[] Row(IReadOnlyList<int> line, int reels, int rows)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.Count != reels)
        {
            throw new ArgumentException($"A line takes one cell on each of the {reels} reels.", nameof(line));
        }

        foreach (var row in line)
        {
            if (row < 0 || row >= rows)
            {
                throw new ArgumentException($"A line takes a row of the {rows} a reel shows.", nameof(line));
            }
        }

        return [.. line];
    }
}
