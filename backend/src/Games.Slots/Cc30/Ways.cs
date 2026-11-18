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
/// the wilds that stand for it. A version whose wilds stand for some symbols and not others names them per symbol: Lân Sinh's gold
/// Wild <c>KS</c> stands for every symbol but the Scatter, which pays by ways too (docs/HOP-DONG-SLOT-CC30-WAYS.md §2.3-§2.4).
/// </summary>
/// <param name="Symbol">The symbol.</param>
/// <param name="Two">Coins for a run of two reels; 0 for most symbols of most versions.</param>
/// <param name="Three">Coins for a run of three reels.</param>
/// <param name="Four">Coins for a run of four reels.</param>
/// <param name="Five">Coins for a run of five reels.</param>
/// <param name="Wilds">The symbols that stand for this one on a reel.</param>
public sealed record WaysPay(short Symbol, int Two, int Three, int Four, int Five, IReadOnlyList<short> Wilds);

/// <summary>
/// The family's "all ways" reading (Na Tra's IMG 1: 243 ways on five reels of three): a paying symbol wins when it runs
/// from the first reel over three reels or more — two, for a symbol whose table pays a run of two (Lân Sinh's horse and
/// pouch) — each reel showing it or one of its wilds at least once; it takes as many ways as the product of those counts, and
/// pays its table's coins for the run's length once per way. Each symbol pays only its longest run. A run of wilds alone pays
/// nothing: the run must show the symbol itself at least once (the family's rule, <see cref="LinePays"/>; the base reels of Na
/// Tra have no Wild on the first reel, so it only reads in a free game). The rows are the caller's, read by read: Tây Du's paid
/// spin opens from three rows to six (docs/HOP-DONG-SLOT-CC30-WAYS.md §3.4). Cells are laid out by reel, as the client's
/// <c>mx</c>: reel <c>i</c> holds <c>cells[i·rows … i·rows + rows − 1]</c>.
/// </summary>
public sealed class WaysTable
{
    private readonly (short Symbol, int[] Pays, short[]? Wilds)[] _symbols;

    /// <param name="pays">
    /// Each paying symbol, in the order its wins are told, with its coins for a run of 3, 4 and 5 reels. A run of two pays nothing,
    /// and every symbol takes the one wild a read names (<see cref="Read(ReadOnlySpan{short}, int, short)"/>).
    /// </param>
    public WaysTable(IEnumerable<(short Symbol, int Three, int Four, int Five)> pays)
        : this(Entries(pays))
    {
    }

    /// <param name="pays">Each paying symbol, in the order its wins are told, with its pays and its own wilds.</param>
    public WaysTable(IEnumerable<WaysPay> pays)
        : this(Entries(pays))
    {
    }

    private WaysTable((short Symbol, int[] Pays, short[]? Wilds)[] symbols)
    {
        _symbols = symbols;
        if (_symbols.Length == 0 || _symbols.Select(entry => entry.Symbol).Distinct().Count() != _symbols.Length
            || _symbols.Any(entry => entry.Pays.Any(pay => pay < 0) || (entry.Wilds?.Contains(entry.Symbol) ?? false)))
        {
            throw new ArgumentException("Each paying symbol once, with pays not below zero and not a wild of itself.", nameof(symbols));
        }
    }

    private static (short Symbol, int[] Pays, short[]? Wilds)[] Entries(IEnumerable<(short Symbol, int Three, int Four, int Five)> pays)
    {
        ArgumentNullException.ThrowIfNull(pays);
        return [.. pays.Select(entry => (entry.Symbol, new[] { 0, entry.Three, entry.Four, entry.Five }, (short[]?)null))];
    }

    private static (short Symbol, int[] Pays, short[]? Wilds)[] Entries(IEnumerable<WaysPay> pays)
    {
        ArgumentNullException.ThrowIfNull(pays);
        return [.. pays.Select(entry => (entry.Symbol, new[] { entry.Two, entry.Three, entry.Four, entry.Five }, (short[]?)[.. entry.Wilds]))];
    }

    /// <summary>The paying symbols, in the order their wins are told.</summary>
    public IEnumerable<short> Symbols => _symbols.Select(entry => entry.Symbol);

    /// <summary>The coins of a run of this symbol over this many reels; 0 for a run that pays nothing.</summary>
    public int PayOf(short symbol, int reels)
    {
        foreach (var (paying, pays, _) in _symbols)
        {
            if (paying == symbol)
            {
                return reels is >= 2 and <= 5 ? pays[reels - 2] : 0;
            }
        }

        return 0;
    }

    /// <summary>What these cells win, symbol by symbol in the table's order, one wild standing for every symbol. Pure: the same cells always read the same.</summary>
    /// <param name="cells">The grid by reel, <paramref name="rows"/> cells a reel, five reels.</param>
    /// <param name="wild">The symbol that stands for every paying symbol.</param>
    /// <exception cref="InvalidOperationException">The table names its wilds per symbol: a wild of the read would be ignored.</exception>
    public IReadOnlyList<WayWin> Read(ReadOnlySpan<short> cells, int rows, short wild) =>
        PerSymbol
            ? throw new InvalidOperationException("This table names its wilds per symbol: read it with Read(cells, rows).")
            : (IReadOnlyList<WayWin>?)Wins(cells, rows, [wild]) ?? [];

    /// <summary>What these cells win, symbol by symbol in the table's order, each symbol taking its own wilds (<see cref="WaysPay.Wilds"/>).</summary>
    /// <param name="cells">The grid by reel, <paramref name="rows"/> cells a reel, five reels.</param>
    /// <exception cref="InvalidOperationException">The table takes the read's wild: read without one, it would read no wild at all.</exception>
    public IReadOnlyList<WayWin> Read(ReadOnlySpan<short> cells, int rows) =>
        PerSymbol
            ? (IReadOnlyList<WayWin>?)Wins(cells, rows, []) ?? []
            : throw new InvalidOperationException("This table takes the read's wild: read it with Read(cells, rows, wild).");

    // Built from WaysPay: every symbol has its own wilds (Entries); from the tuples: none has.
    private bool PerSymbol => _symbols[0].Wilds is not null;

    // Every symbol takes its own wilds when it has them, the read's otherwise; null for no win.
    private List<WayWin>? Wins(ReadOnlySpan<short> cells, int rows, ReadOnlySpan<short> wildOfTheRead)
    {
        if (rows < 1 || cells.Length != rows * 5)
        {
            throw new ArgumentException("Five reels of the given rows.", nameof(cells));
        }

        List<WayWin>? wins = null;
        foreach (var (symbol, pays, own) in _symbols)
        {
            var wilds = own is null ? wildOfTheRead : own;
            var ways = 1;
            var reels = 0;
            var shown = false;
            for (var reel = 0; reel < 5; reel++)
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
                    else if (wilds.Contains(cell))
                    {
                        count++;
                    }
                }

                if (count == 0)
                {
                    break;
                }

                ways *= count;
                reels++;
            }

            if (reels >= 2 && shown && pays[reels - 2] > 0)
            {
                (wins ??= []).Add(new WayWin(symbol, reels, ways, pays[reels - 2]));
            }
        }

        return wins;
    }
}
