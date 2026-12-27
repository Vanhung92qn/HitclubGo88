namespace Games.Slots;

/// <summary>What one line reads as: the rate it pays, the reading that paid it, and whether it is the jackpot's line.</summary>
/// <param name="RateBp">The best pay of the line, in parts of ten thousand of its stake. On the jackpot's line, what it pays when it does not pop.</param>
/// <param name="Pops">Every cell is the jackpot symbol itself: the line pops the jackpot.</param>
/// <param name="Symbol">The symbol of the reading that paid: the Wild where a run of Wilds alone paid best. Zero, and meaningless, when the line pays nothing.</param>
/// <param name="Run">
/// How far that reading runs from the first cell, the Wilds that stood in counted: the <c>run</c> of <see cref="LinePays.RateOf"/>, not
/// the count from the symbol's own first cell. Zero when the line pays nothing.
/// </param>
public readonly record struct LineRead(long RateBp, bool Pops, short Symbol = 0, int Run = 0);

/// <summary>
/// A big slot's pay table read the way its lines are read (docs/THIET-KE-SLOT-LON.md §3, Q5, Q6, TC1): from the first reel
/// rightwards, as long as the cells run on; the Wild, if the version has one, stands for the symbols it may, and runs on its own
/// too; a line pays one pay, the best of its readings. A run of a symbol holds that symbol at least once, so a run of Wilds alone
/// pays as Wilds. The table is data: each symbol's pay by the length of its run, as whole multiples of the line's stake.
/// </summary>
public sealed class LinePays
{
    private readonly short? _wild;
    private readonly short? _jackpot;
    private readonly HashSet<short> _wildStandsFor;
    private readonly (short Symbol, long[] RateBp)[] _symbols;
    private readonly long[] _wildRateBp;

    /// <param name="wild">The Wild: it runs on its own, and stands for the symbols in <paramref name="wildStandsFor"/>. Null for a version without one.</param>
    /// <param name="jackpot">The symbol whose full line pops the jackpot; the Wild stands for it only where <paramref name="wildStandsForJackpot"/> says so. Null for a table without one: a chain's free spins (docs/THIET-KE-SLOT-LON.md HT7).</param>
    /// <param name="multiples">Each paying symbol, the Wild among them, with its pay by run length (index = length), as whole multiples of the stake; 0 where a run pays nothing.</param>
    /// <param name="wildStandsFor">The symbols the Wild may stand for: not the scatter or the bonus symbol, nor the jackpot but where <paramref name="wildStandsForJackpot"/> says so; none without a Wild.</param>
    /// <param name="wildStandsForJackpot">
    /// The Wild stands for the jackpot symbol too, which <paramref name="wildStandsFor"/> then lists: a line of jackpot symbols and Wilds, the jackpot
    /// symbol at least once, pops (Thần Tài WildPops, docs/cong/SO-LUAT-NHOM-A.md §22). Off, the jackpot symbol is never stood for (Q5): every
    /// other table, and a table that lists it by mistake is refused.
    /// </param>
    public LinePays(short? wild, short? jackpot, IReadOnlyDictionary<short, int[]> multiples, IEnumerable<short> wildStandsFor, bool wildStandsForJackpot = false)
    {
        ArgumentNullException.ThrowIfNull(multiples);
        ArgumentNullException.ThrowIfNull(wildStandsFor);
        _wild = wild;
        _jackpot = jackpot;
        _wildStandsFor = [.. wildStandsFor];
        if (wild is null ? _wildStandsFor.Count > 0 : _wildStandsFor.Contains(wild.Value))
        {
            throw new ArgumentException("The Wild never stands for itself; without a Wild, nothing is stood for.", nameof(wildStandsFor));
        }

        if (wildStandsForJackpot
                ? wild is null || jackpot is not { } stoodFor || !_wildStandsFor.Contains(stoodFor)
                : jackpot is { } popping && _wildStandsFor.Contains(popping))
        {
            throw new ArgumentException("The Wild stands for the jackpot symbol exactly where the table says so, and then lists it.", nameof(wildStandsFor));
        }

        long[] wildRateBp = [];
        if (wild is { } theWild)
        {
            if (!multiples.TryGetValue(theWild, out var wildMultiples))
            {
                throw new ArgumentException("The Wild has a pay of its own, if only zeros.", nameof(multiples));
            }

            wildRateBp = Rates(wildMultiples);
        }

        if (jackpot is { } theJackpot && !multiples.ContainsKey(theJackpot))
        {
            // A full line of it is found by reading its run: it has a row of the table, if only zeros.
            throw new ArgumentException("The jackpot symbol has a row of the table.", nameof(multiples));
        }

        _wildRateBp = wildRateBp;
        _symbols = [.. multiples.Where(entry => entry.Key != wild).OrderBy(entry => entry.Key).Select(entry => (entry.Key, Rates(entry.Value)))];
    }

    /// <summary>The rate, in parts of ten thousand of the stake, of a run of this symbol this long; 0 for none.</summary>
    public long RateOf(short symbol, int run)
    {
        if (symbol == _wild)
        {
            return At(_wildRateBp, run);
        }

        foreach (var (paying, rates) in _symbols)
        {
            if (paying == symbol)
            {
                return At(rates, run);
            }
        }

        return 0;
    }

    /// <summary>
    /// The best a line's cells read as, from the first reel, with the symbol and the run length that paid it. Pure: the same cells
    /// always read the same. Readings that pay the same are settled the way they always were: the Wild's own run first, then the
    /// paying symbols by their code.
    /// </summary>
    public LineRead Read(ReadOnlySpan<short> cells)
    {
        var best = 0L;
        short bestSymbol = 0;
        var bestRun = 0;
        if (_wild is { } wild)
        {
            var wildRun = Run(cells, wild, standsIn: false);
            best = At(_wildRateBp, wildRun);
            if (best > 0)
            {
                bestSymbol = wild;
                bestRun = wildRun;
            }
        }

        var pops = false;
        foreach (var (symbol, rates) in _symbols)
        {
            var run = Run(cells, symbol, standsIn: _wildStandsFor.Contains(symbol));
            if (symbol == _jackpot && run == cells.Length)
            {
                // A full line of the jackpot symbol: the pop. Read without it, the line is the longest run that pays.
                pops = true;
                run--;
            }

            var rate = At(rates, run);
            if (rate > best)
            {
                best = rate;
                bestSymbol = symbol;
                bestRun = run;
            }
        }

        return new LineRead(best, pops, bestSymbol, bestRun);
    }

    /// <summary>How far a symbol runs from the first cell, the Wild standing in if it may; 0 when the run holds no cell of the symbol itself.</summary>
    private int Run(ReadOnlySpan<short> cells, short symbol, bool standsIn)
    {
        var run = 0;
        var own = false;
        foreach (var cell in cells)
        {
            if (cell == symbol)
            {
                own = true;
            }
            else if (!(standsIn && cell == _wild))
            {
                break;
            }

            run++;
        }

        return own ? run : 0;
    }

    private static long At(long[] rates, int run) => run < rates.Length ? rates[run] : 0;

    private static long[] Rates(int[] multiples)
    {
        if (multiples.Any(multiple => multiple < 0))
        {
            throw new ArgumentException("A pay is never below zero.", nameof(multiples));
        }

        return [.. multiples.Select(multiple => (long)multiple * PayRates.Scale)];
    }
}
