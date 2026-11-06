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
/// The family's "all ways" reading (Na Tra's IMG 1: 243 ways on five reels of three): a paying symbol wins when it runs
/// from the first reel over three reels or more, each reel showing it or the Wild at least once; it takes as many ways as
/// the product of those counts, and pays its table's coins for the run's length once per way. Each symbol pays only its
/// longest run. A run of Wilds alone pays nothing: the run must show the symbol itself at least once (the family's rule,
/// <see cref="LinePays"/>; the base reels of Na Tra have no Wild on the first reel, so it only reads in a free game).
/// Cells are laid out by reel, as the client's <c>mx</c>: reel <c>i</c> holds <c>cells[i·rows … i·rows + rows − 1]</c>.
/// </summary>
public sealed class WaysTable
{
    private readonly (short Symbol, int[] Pays)[] _symbols;

    /// <param name="pays">Each paying symbol, in the order its wins are told, with its coins for a run of 3, 4 and 5 reels.</param>
    public WaysTable(IEnumerable<(short Symbol, int Three, int Four, int Five)> pays)
    {
        ArgumentNullException.ThrowIfNull(pays);
        _symbols = [.. pays.Select(entry => (entry.Symbol, new[] { entry.Three, entry.Four, entry.Five }))];
        if (_symbols.Length == 0 || _symbols.Select(entry => entry.Symbol).Distinct().Count() != _symbols.Length
            || _symbols.Any(entry => entry.Pays.Any(pay => pay < 0)))
        {
            throw new ArgumentException("Each paying symbol once, with pays not below zero.", nameof(pays));
        }
    }

    /// <summary>The paying symbols, in the order their wins are told.</summary>
    public IEnumerable<short> Symbols => _symbols.Select(entry => entry.Symbol);

    /// <summary>The coins of a run of this symbol over this many reels; 0 for a run that pays nothing.</summary>
    public int PayOf(short symbol, int reels)
    {
        foreach (var (paying, pays) in _symbols)
        {
            if (paying == symbol)
            {
                return reels is >= 3 and <= 5 ? pays[reels - 3] : 0;
            }
        }

        return 0;
    }

    /// <summary>What these cells win, symbol by symbol in the table's order. Pure: the same cells always read the same.</summary>
    /// <param name="cells">The grid by reel, <paramref name="rows"/> cells a reel, five reels.</param>
    /// <param name="wild">The symbol that stands for every paying symbol.</param>
    public IReadOnlyList<WayWin> Read(ReadOnlySpan<short> cells, int rows, short wild)
    {
        if (rows < 1 || cells.Length != rows * 5)
        {
            throw new ArgumentException("Five reels of the given rows.", nameof(cells));
        }

        List<WayWin>? wins = null;
        foreach (var (symbol, pays) in _symbols)
        {
            var ways = 1;
            var reels = 0;
            var own = false;
            for (var reel = 0; reel < 5; reel++)
            {
                var count = 0;
                for (var row = 0; row < rows; row++)
                {
                    var cell = cells[(reel * rows) + row];
                    if (cell == symbol)
                    {
                        count++;
                        own = true;
                    }
                    else if (cell == wild)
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

            if (reels >= 3 && own && pays[reels - 3] > 0)
            {
                (wins ??= []).Add(new WayWin(symbol, reels, ways, pays[reels - 3]));
            }
        }

        return (IReadOnlyList<WayWin>?)wins ?? [];
    }
}
