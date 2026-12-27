namespace Games.Slots.Cc30;

/// <summary>
/// One symbol's win over the ways, as the client's <c>pl</c> entry tells it (SlotUtils.ts:94-108): the symbol, how many
/// reels its run covers, how many ways it takes, and the coins of the table for that run. It pays <see cref="Coins"/> coins.
/// </summary>
public readonly record struct WayWin(short Symbol, int Reels, int Ways, int Pay)
{
    public long Coins => (long)Ways * Pay;
}

/// <summary>
/// A paying symbol of a <see cref="WaysTable"/>: its coins for a run of 2, 3, 4 and 5 reels (0 for a length that pays nothing), and
/// the wilds that stand for it. A version whose wilds stand for some symbols and not others names them per symbol. A version of six
/// reels names its table with the tuples instead (<see cref="WaysTable(IEnumerable{ValueTuple{short, int, int, int, int}})"/>).
/// </summary>
/// <param name="Symbol">The symbol.</param>
/// <param name="Two">Coins for a run of two reels; 0 for most symbols of most versions.</param>
/// <param name="Three">Coins for a run of three reels.</param>
/// <param name="Four">Coins for a run of four reels.</param>
/// <param name="Five">Coins for a run of five reels.</param>
/// <param name="Wilds">The symbols that stand for this one on a reel.</param>
public sealed record WaysPay(short Symbol, int Two, int Three, int Four, int Five, IReadOnlyList<short> Wilds);

/// <summary>
/// A wild of a read, and how many of the symbol one of its cells stands for: 1 for an ordinary wild; more for a wild that counts
/// for several, as the Witcher's Triss and Yennefer count for the free game's multiplier (Info_3.png; TDATA free spins, where a
/// reel of two of them takes 2 × the multiplier of the ways).
/// </summary>
public readonly record struct WildCount(short Symbol, int Counts);

/// <summary>
/// The family's "all ways" reading (Na Tra's IMG 1: 243 ways on five reels of three): a paying symbol wins when it runs
/// from the first reel over three reels or more — two, for a symbol whose table pays a run of two — each reel showing it or
/// one of its wilds at least once; it takes as many ways as the product of those counts, and pays its table's coins for the
/// run's length once per way. Each symbol pays only its longest run. A run of wilds alone pays
/// nothing: the run must show the symbol itself at least once (the family's rule, <see cref="LinePays"/>; the base reels of Na
/// Tra have no Wild on the first reel, so it only reads in a free game). The rows are the caller's, read by read: a version may
/// show more rows on one spin than another. So are the REELS: they are the cells' own, <c>cells.Length / rows</c>, so a version of
/// six of them (Sắc Xuân Chợ Tết 9906, whose table has a sixth step) reads by this same code. Cells are laid out by reel, as the
/// client's <c>mx</c>: reel <c>i</c> holds <c>cells[i·rows … i·rows + rows − 1]</c>. A grid whose reels are not all the same height
/// comes as a rectangle of the tallest reel's rows with <see cref="Cc30SlotGrid.NoCell"/> where a reel has no cell; that cell is
/// no symbol and no wild of any version, so it neither takes a way nor breaks a run.
/// </summary>
public sealed class WaysTable
{
    private readonly (short Symbol, int[] Pays, WildCount[]? Wilds)[] _symbols;

    /// <param name="pays">
    /// Each paying symbol, in the order its wins are told, with its coins for a run of 3, 4 and 5 reels. A run of two pays nothing,
    /// and every symbol takes the one wild a read names (<see cref="Read(ReadOnlySpan{short}, int, short)"/>).
    /// </param>
    public WaysTable(IEnumerable<(short Symbol, int Three, int Four, int Five)> pays)
        : this(Entries(pays))
    {
    }

    /// <param name="pays">
    /// Each paying symbol of a version of SIX reels, in the order its wins are told, with its coins for a run of 3, 4, 5 and 6 of
    /// them (Sắc Xuân Chợ Tết 9906's Info_4.png, where every symbol has a sixth step). A run of two pays nothing, and every symbol
    /// takes the one wild a read names.
    /// </param>
    public WaysTable(IEnumerable<(short Symbol, int Three, int Four, int Five, int Six)> pays)
        : this(Entries(pays))
    {
    }

    /// <param name="pays">Each paying symbol, in the order its wins are told, with its pays and its own wilds.</param>
    public WaysTable(IEnumerable<WaysPay> pays)
        : this(Entries(pays))
    {
    }

    private WaysTable((short Symbol, int[] Pays, WildCount[]? Wilds)[] symbols)
    {
        _symbols = symbols;
        if (_symbols.Length == 0 || _symbols.Select(entry => entry.Symbol).Distinct().Count() != _symbols.Length
            || _symbols.Any(entry => entry.Pays.Any(pay => pay < 0) || (entry.Wilds?.Any(wild => wild.Symbol == entry.Symbol) ?? false)))
        {
            throw new ArgumentException("Each paying symbol once, with pays not below zero and not a wild of itself.", nameof(symbols));
        }
    }

    private static (short Symbol, int[] Pays, WildCount[]? Wilds)[] Entries(IEnumerable<(short Symbol, int Three, int Four, int Five)> pays)
    {
        ArgumentNullException.ThrowIfNull(pays);
        return [.. pays.Select(entry => (entry.Symbol, new[] { 0, entry.Three, entry.Four, entry.Five }, (WildCount[]?)null))];
    }

    private static (short Symbol, int[] Pays, WildCount[]? Wilds)[] Entries(IEnumerable<(short Symbol, int Three, int Four, int Five, int Six)> pays)
    {
        ArgumentNullException.ThrowIfNull(pays);
        return [.. pays.Select(entry => (entry.Symbol, new[] { 0, entry.Three, entry.Four, entry.Five, entry.Six }, (WildCount[]?)null))];
    }

    private static (short Symbol, int[] Pays, WildCount[]? Wilds)[] Entries(IEnumerable<WaysPay> pays)
    {
        ArgumentNullException.ThrowIfNull(pays);
        return [.. pays.Select(entry => (entry.Symbol, new[] { entry.Two, entry.Three, entry.Four, entry.Five }, (WildCount[]?)[.. entry.Wilds.Select(wild => new WildCount(wild, 1))]))];
    }

    /// <summary>The paying symbols, in the order their wins are told.</summary>
    public IEnumerable<short> Symbols => _symbols.Select(entry => entry.Symbol);

    /// <summary>
    /// The coins of a run of this symbol over this many reels; 0 for a run that pays nothing, and for one longer than the table has a
    /// step for (a table of five steps says nothing of a run of six).
    /// </summary>
    public int PayOf(short symbol, int reels)
    {
        foreach (var (paying, pays, _) in _symbols)
        {
            if (paying == symbol)
            {
                return reels >= 2 && reels - 2 < pays.Length ? pays[reels - 2] : 0;
            }
        }

        return 0;
    }

    /// <summary>What these cells win, symbol by symbol in the table's order, one wild standing for every symbol. Pure: the same cells always read the same.</summary>
    /// <param name="cells">The grid by reel, <paramref name="rows"/> cells a reel, as many reels as that makes.</param>
    /// <param name="wild">The symbol that stands for every paying symbol.</param>
    /// <exception cref="InvalidOperationException">The table names its wilds per symbol: a wild of the read would be ignored.</exception>
    public IReadOnlyList<WayWin> Read(ReadOnlySpan<short> cells, int rows, short wild) =>
        PerSymbol
            ? throw new InvalidOperationException("This table names its wilds per symbol: read it with Read(cells, rows).")
            : (IReadOnlyList<WayWin>?)Wins(cells, rows, [new WildCount(wild, 1)]) ?? [];

    /// <summary>
    /// What these cells win when a wild cell stands for more than one of the symbol (<see cref="WildCount"/>): a reel's count is
    /// the symbol's own cells plus each wild cell's <see cref="WildCount.Counts"/>. Pure.
    /// </summary>
    /// <param name="cells">The grid by reel, <paramref name="rows"/> cells a reel, as many reels as that makes.</param>
    /// <param name="wilds">The wilds that stand for every paying symbol, each with what one of its cells counts for.</param>
    /// <exception cref="InvalidOperationException">The table names its wilds per symbol: the read's would be ignored.</exception>
    public IReadOnlyList<WayWin> Read(ReadOnlySpan<short> cells, int rows, ReadOnlySpan<WildCount> wilds) =>
        PerSymbol
            ? throw new InvalidOperationException("This table names its wilds per symbol: read it with Read(cells, rows).")
            : (IReadOnlyList<WayWin>?)Wins(cells, rows, wilds) ?? [];

    /// <summary>What these cells win, symbol by symbol in the table's order, each symbol taking its own wilds (<see cref="WaysPay.Wilds"/>).</summary>
    /// <param name="cells">The grid by reel, <paramref name="rows"/> cells a reel, as many reels as that makes.</param>
    /// <exception cref="InvalidOperationException">The table takes the read's wild: read without one, it would read no wild at all.</exception>
    public IReadOnlyList<WayWin> Read(ReadOnlySpan<short> cells, int rows) =>
        PerSymbol
            ? (IReadOnlyList<WayWin>?)Wins(cells, rows, []) ?? []
            : throw new InvalidOperationException("This table takes the read's wild: read it with Read(cells, rows, wild).");

    /// <summary>
    /// The cells a win covers: on each of the reels its run reaches, every cell that is the symbol itself or one of the wilds that
    /// stood for it, ascending. Pure, and it reads the same wilds the <see cref="Read(ReadOnlySpan{short}, int, ReadOnlySpan{WildCount})"/>
    /// that told the win read: a symbol with its own wilds takes those, every other the read's.
    /// </summary>
    /// <remarks>
    /// The reels are the cells' own, <c>cells.Length / rows</c>, not five: a version of six reels reads the same way. A grid whose
    /// reels are not all the same height comes as a rectangle <paramref name="rows"/> tall — the tallest reel's — with
    /// <see cref="Cc30SlotGrid.NoCell"/> where a reel has no cell, and a cell that is not there is never lit.
    /// </remarks>
    /// <param name="cells">The grid the win was read from, by reel, <paramref name="rows"/> cells a reel.</param>
    /// <param name="wilds">The wilds of that read; empty when the table names its wilds per symbol.</param>
    public IReadOnlyList<int> Lit(ReadOnlySpan<short> cells, int rows, WayWin win, ReadOnlySpan<WildCount> wilds)
    {
        if (rows < 1 || cells.Length < rows || cells.Length % rows != 0)
        {
            throw new ArgumentException("Whole reels of the given rows.", nameof(cells));
        }

        var reels = cells.Length / rows;
        if (win.Reels < 1 || win.Reels > reels)
        {
            throw new ArgumentOutOfRangeException(nameof(win), win.Reels, "A win runs over one reel to as many as the cells hold.");
        }

        var own = wilds;
        foreach (var (symbol, _, entry) in _symbols)
        {
            if (symbol == win.Symbol && entry is not null)
            {
                own = entry;
                break;
            }
        }

        var lit = new List<int>();
        for (var reel = 0; reel < win.Reels; reel++)
        {
            for (var row = 0; row < rows; row++)
            {
                var at = (reel * rows) + row;
                var cell = cells[at];
                if (cell == Cc30SlotGrid.NoCell)
                {
                    continue;
                }

                if (cell == win.Symbol)
                {
                    lit.Add(at);
                    continue;
                }

                foreach (var wild in own)
                {
                    if (wild.Symbol == cell)
                    {
                        lit.Add(at);
                        break;
                    }
                }
            }
        }

        return lit;
    }

    // Built from WaysPay: every symbol has its own wilds (Entries); from the tuples: none has.
    private bool PerSymbol => _symbols[0].Wilds is not null;

    // Every symbol takes its own wilds when it has them, the read's otherwise; null for no win.
    private List<WayWin>? Wins(ReadOnlySpan<short> cells, int rows, ReadOnlySpan<WildCount> wildOfTheRead)
    {
        if (rows < 1 || cells.Length < rows || cells.Length % rows != 0)
        {
            throw new ArgumentException("Whole reels of the given rows.", nameof(cells));
        }

        var over = cells.Length / rows;
        List<WayWin>? wins = null;
        foreach (var (symbol, pays, own) in _symbols)
        {
            var wilds = own is null ? wildOfTheRead : own;
            var ways = 1;
            var reels = 0;
            var shown = false;
            for (var reel = 0; reel < over; reel++)
            {
                var count = 0;
                for (var row = 0; row < rows; row++)
                {
                    var cell = cells[(reel * rows) + row];
                    if (cell == symbol)
                    {
                        count++;
                        shown = true;
                    }
                    else
                    {
                        foreach (var wild in wilds)
                        {
                            if (wild.Symbol == cell)
                            {
                                count += wild.Counts;
                                break;
                            }
                        }
                    }
                }

                if (count == 0)
                {
                    break;
                }

                ways *= count;
                reels++;
            }

            if (reels >= 2 && shown && reels - 2 < pays.Length && pays[reels - 2] > 0)
            {
                (wins ??= []).Add(new WayWin(symbol, reels, ways, pays[reels - 2]));
            }
        }

        return wins;
    }
}
