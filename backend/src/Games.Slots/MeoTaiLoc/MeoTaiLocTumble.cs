using System.Diagnostics.CodeAnalysis;

namespace Games.Slots.MeoTaiLoc;

/// <summary>One symbol that paid on one tier of a tumble: the client's <c>{sbId, sbC, crd}</c> (RollerCandy.ts:53-66).</summary>
/// <param name="Symbol">Its code: every cell showing it is cleared together (ColumnCandy.ts:120-133).</param>
/// <param name="Count">How many cells showed it.</param>
/// <param name="Amount">What it paid, the free spin's multiplier already in it.</param>
public readonly record struct MeoTaiLocWin(short Symbol, int Count, long Amount);

/// <summary>
/// A spin of the family read whole: every grid the client draws, what each tier paid, and what the Scatters and Jackpots
/// collected. Pure — the same symbols always read the same, which is what lets the store, the wire, the history and the
/// reconciliation read one spin back without storing any of this.
/// </summary>
/// <param name="Grids">The first grid, then one refill a tier: exactly <see cref="Tiers"/>.Count + 1 of them.</param>
/// <param name="Tiers">What each tumble tier paid, in order; none of them empty.</param>
/// <param name="Multiplier">What a free spin multiplied the pay by: 1, or 2 to 4.</param>
/// <param name="ScatterCount">The Scatters on the FINAL grid — every Scatter the spin ever drew, for none is ever cleared.</param>
/// <param name="JackpotCount">The Jackpots on the final grid, read the same way.</param>
/// <param name="ScatterPay">What those Scatters paid, the multiplier already in it; 0 below <see cref="MeoTaiLocGrid.SpecialCount"/>.</param>
/// <param name="Won">Every tier and the Scatters together: what the spin pays without the pool.</param>
public sealed record MeoTaiLocRead(
    IReadOnlyList<short[]> Grids,
    IReadOnlyList<IReadOnlyList<MeoTaiLocWin>> Tiers,
    int Multiplier,
    int ScatterCount,
    int JackpotCount,
    long ScatterPay,
    long Won)
{
    /// <summary>The grid the tumble came to rest on: what the Scatters and Jackpots are counted on.</summary>
    public short[] Final => Grids[^1];

    /// <summary>Whether the Jackpots collected pop the pool (help page 4).</summary>
    public bool Pops => JackpotCount >= MeoTaiLocGrid.SpecialCount;

    /// <summary>Whether the Scatters collected award free spins (help page 3).</summary>
    public bool AwardsFreeSpins => ScatterCount >= MeoTaiLocGrid.SpecialCount;
}

/// <summary>What one version pays by count, and how it draws. Parts of ten thousand of the TOTAL bet (help page 2: "nhân với TỔNG CƯỢC").</summary>
public sealed class MeoTaiLocPays
{
    private readonly IReadOnlyDictionary<short, int[]> _rates;
    private readonly int[] _scatter;

    /// <param name="rates">Each paying symbol's five rates, for 8, 9, 10, 11 and 12-or-more cells.</param>
    /// <param name="scatter">The Scatter's three rates, for 4, 5 and 6-or-more cells.</param>
    public MeoTaiLocPays(IReadOnlyDictionary<short, int[]> rates, int[] scatter)
    {
        ArgumentNullException.ThrowIfNull(rates);
        ArgumentNullException.ThrowIfNull(scatter);
        if (scatter.Length != 3 || scatter.Any(rate => rate <= 0))
        {
            throw new ArgumentException("The Scatter pays three rates, for 4, 5 and 6 cells or more.", nameof(scatter));
        }

        foreach (var symbol in MeoTaiLocGrid.Paying)
        {
            if (!rates.TryGetValue(symbol, out var table) || table.Length != 5 || table.Any(rate => rate <= 0))
            {
                throw new ArgumentException($"Symbol {symbol} needs five rates above zero, for 8, 9, 10, 11 and 12 cells or more.", nameof(rates));
            }
        }

        _rates = rates;
        _scatter = [.. scatter];
    }

    /// <summary>What <paramref name="count"/> cells of a paying symbol pay at this total bet; 0 below <see cref="MeoTaiLocGrid.WinningCount"/>.</summary>
    public long Pay(long totalBet, short symbol, int count)
    {
        if (count < MeoTaiLocGrid.WinningCount)
        {
            return 0;
        }

        var table = _rates[symbol];
        return PayRates.Pay(totalBet, table[Math.Min(count - MeoTaiLocGrid.WinningCount, table.Length - 1)]);
    }

    /// <summary>What <paramref name="count"/> Scatters pay at this total bet; 0 below <see cref="MeoTaiLocGrid.SpecialCount"/>.</summary>
    public long PayScatter(long totalBet, int count) =>
        count < MeoTaiLocGrid.SpecialCount
            ? 0
            : PayRates.Pay(totalBet, _scatter[Math.Min(count - MeoTaiLocGrid.SpecialCount, _scatter.Length - 1)]);
}

/// <summary>
/// How the family draws and reads a tumble. A spin's draw is laid flat as the store keeps it and the wire sends it:
/// <c>[grid, refill, refill, …, multiplier]</c> — thirty cells a grid, then the free spin's multiplier last. A refill holds the
/// cells that fell into each column packed from its index 0 (<c>refill[6 × i + column]</c>, ColumnCandy.ts:144-152), the rest
/// <see cref="MeoTaiLocGrid.Empty"/>. Nothing here knows a round, an account or a socket.
/// </summary>
public static class MeoTaiLocTumble
{
    /// <summary>The multipliers a free spin may be paid at, besides 1.</summary>
    public static readonly IReadOnlyList<int> Multipliers = [2, 3, 4];

    /// <summary>How long a flat draw of this many tiers is.</summary>
    public static int Length(int tiers) => (MeoTaiLocGrid.Cells * (tiers + 1)) + 1;

    /// <summary>
    /// A spin read from its flat draw. Throws <see cref="ArgumentException"/> on anything that is not one: a length no tumble
    /// has, a cell no grid may hold, a multiplier the family never pays at, a refill that does not match what the tier cleared,
    /// or a tumble deeper than <paramref name="maxTiers"/>. A broken row says so instead of paying something made up
    /// (CLAUDE.md rule 20).
    /// </summary>
    public static MeoTaiLocRead Read(IReadOnlyList<short> symbols, long totalBet, MeoTaiLocPays pays, int maxTiers)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        ArgumentNullException.ThrowIfNull(pays);
        ArgumentOutOfRangeException.ThrowIfNegative(maxTiers);
        if (!TryRead(symbols, totalBet, pays, maxTiers, out var read, out var why))
        {
            throw new ArgumentException(why, nameof(symbols));
        }

        return read;
    }

    /// <summary>Whether these are a spin of the family, and what it reads as. Never throws on a broken draw.</summary>
    public static bool TryRead(
        IReadOnlyList<short> symbols,
        long totalBet,
        MeoTaiLocPays pays,
        int maxTiers,
        [NotNullWhen(true)] out MeoTaiLocRead? read,
        [NotNullWhen(false)] out string? why)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        ArgumentNullException.ThrowIfNull(pays);
        read = null;
        var cells = MeoTaiLocGrid.Cells;
        if (symbols.Count < Length(0) || (symbols.Count - 1) % cells != 0)
        {
            why = $"A draw is {cells} cells a grid and a multiplier last, not {symbols.Count} numbers.";
            return false;
        }

        var grids = (symbols.Count - 1) / cells;
        if (grids > maxTiers + 1)
        {
            why = $"A tumble runs {maxTiers} tiers at the most, not {grids - 1}.";
            return false;
        }

        var multiplier = symbols[^1];
        if (multiplier != 1 && !Multipliers.Contains(multiplier))
        {
            why = $"A spin pays at 1 or one of {string.Join(", ", Multipliers)} times, not {multiplier}.";
            return false;
        }

        var grid = new short[cells];
        for (var at = 0; at < cells; at++)
        {
            grid[at] = symbols[at];
            if (!MeoTaiLocGrid.IsSymbol(grid[at]))
            {
                why = $"Cell {at} of the first grid is {grid[at]}, no symbol of the family.";
                return false;
            }
        }

        var laid = new List<short[]>(grids) { grid };
        var tiers = new List<IReadOnlyList<MeoTaiLocWin>>(grids - 1);
        long won = 0;
        var counts = new int[MeoTaiLocGrid.Jack + 1];
        while (true)
        {
            Array.Clear(counts);
            foreach (var cell in grid)
            {
                counts[cell]++;
            }

            var winners = new List<short>();
            foreach (var symbol in MeoTaiLocGrid.Paying.Order())
            {
                if (counts[symbol] >= MeoTaiLocGrid.WinningCount)
                {
                    winners.Add(symbol);
                }
            }

            if (winners.Count == 0)
            {
                break;
            }

            if (tiers.Count + 1 >= grids)
            {
                why = $"Tier {tiers.Count} pays and the draw carries no grid to refill it from.";
                return false;
            }

            var wins = new MeoTaiLocWin[winners.Count];
            for (var at = 0; at < winners.Count; at++)
            {
                var symbol = winners[at];
                var amount = checked(pays.Pay(totalBet, symbol, counts[symbol]) * multiplier);
                wins[at] = new MeoTaiLocWin(symbol, counts[symbol], amount);
                won = checked(won + amount);
            }

            tiers.Add(wins);
            var from = (tiers.Count * cells);
            if (!Fall(grid, winners, symbols, from, out var next, out why))
            {
                return false;
            }

            grid = next;
            laid.Add(grid);
        }

        if (laid.Count != grids)
        {
            why = $"The tumble came to rest after {laid.Count} grids and the draw carries {grids}.";
            return false;
        }

        Array.Clear(counts);
        foreach (var cell in grid)
        {
            counts[cell]++;
        }

        var scatters = counts[MeoTaiLocGrid.Scatter];
        var scatterPay = checked(pays.PayScatter(totalBet, scatters) * multiplier);
        read = new MeoTaiLocRead(
            laid,
            tiers,
            multiplier,
            scatters,
            counts[MeoTaiLocGrid.Jackpot],
            scatterPay,
            checked(won + scatterPay));
        why = null;
        return true;
    }

    /// <summary>
    /// The grid once every cell of <paramref name="winners"/> is cleared and the column has fallen: what is left keeps its order
    /// at the bottom, and the refill at <paramref name="from"/> drops in above it, each column reading from its own index 0.
    /// </summary>
    private static bool Fall(
        short[] grid,
        List<short> winners,
        IReadOnlyList<short> symbols,
        int from,
        [NotNullWhen(true)] out short[]? next,
        [NotNullWhen(false)] out string? why)
    {
        next = null;
        var laid = new short[MeoTaiLocGrid.Cells];
        var taken = new int[MeoTaiLocGrid.Columns];
        for (var column = 0; column < MeoTaiLocGrid.Columns; column++)
        {
            var row = 0;
            for (var at = 0; at < MeoTaiLocGrid.Rows; at++)
            {
                var cell = grid[(at * MeoTaiLocGrid.Columns) + column];
                if (!winners.Contains(cell))
                {
                    laid[(row++ * MeoTaiLocGrid.Columns) + column] = cell;
                }
            }

            taken[column] = MeoTaiLocGrid.Rows - row;
            for (var at = 0; at < taken[column]; at++)
            {
                var cell = symbols[from + (at * MeoTaiLocGrid.Columns) + column];
                if (!MeoTaiLocGrid.IsSymbol(cell))
                {
                    why = $"The refill of column {column} is {cell} where the tier cleared {taken[column]} cells.";
                    return false;
                }

                laid[(row++ * MeoTaiLocGrid.Columns) + column] = cell;
            }
        }

        // Every place the refill does not fill is empty, so one tumble reads one way only.
        for (var column = 0; column < MeoTaiLocGrid.Columns; column++)
        {
            for (var at = taken[column]; at < MeoTaiLocGrid.Rows; at++)
            {
                var cell = symbols[from + (at * MeoTaiLocGrid.Columns) + column];
                if (cell != MeoTaiLocGrid.Empty)
                {
                    why = $"The refill of column {column} carries {cell} at {at} where the tier cleared only {taken[column]} cells.";
                    return false;
                }
            }
        }

        next = laid;
        why = null;
        return true;
    }

    /// <summary>
    /// A fresh draw: a grid of cells, tumbled to rest, at this multiplier. Drawn again whole while the tumble would run past
    /// <paramref name="maxTiers"/>, so a spin is always one the store, the wire and the client can carry.
    /// </summary>
    /// <param name="jackpots">
    /// Jackpots to lay on the first grid before it tumbles, at places drawn evenly: how an operator's forced pop is laid
    /// (<see cref="ISlotMachine.DrawJackpot"/>). None of them is ever cleared, so the spin collects at least this many. Zero for
    /// a plain draw, where the cells' own table decides.
    /// </param>
    /// <param name="opening">
    /// The first grid, thirty cells, where it is given instead of drawn: the grid an operator laid on the admin page
    /// (<see cref="ISlotMachine.Complete"/>). What falls into it is drawn as ever, so a laid grid tumbles by the game's own
    /// rules; null draws the first grid too.
    /// </param>
    public static short[] Draw(
        IRandomSource random, WeightedSymbols cells, MeoTaiLocPays pays, int maxTiers, int multiplier, int jackpots = 0, IReadOnlyList<short>? opening = null)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentNullException.ThrowIfNull(pays);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(jackpots, MeoTaiLocGrid.Cells);
        if (opening is not null && (opening.Count != MeoTaiLocGrid.Cells || opening.Any(cell => !MeoTaiLocGrid.IsSymbol(cell))))
        {
            throw new ArgumentException($"An opening grid is {MeoTaiLocGrid.Cells} cells of the family, not {opening.Count} numbers.", nameof(opening));
        }

        for (var attempt = 0; attempt < SpinChooser.LosingDraws; attempt++)
        {
            if (TryDraw(random, cells, maxTiers, multiplier, jackpots, opening) is { } drawn)
            {
                return drawn;
            }
        }

        throw new InvalidOperationException($"No tumble of {maxTiers} tiers or fewer in {SpinChooser.LosingDraws} draws.");
    }

    /// <summary>One attempt: null when the tumble would run deeper than the version allows.</summary>
    private static short[]? TryDraw(IRandomSource random, WeightedSymbols cells, int maxTiers, int multiplier, int jackpots, IReadOnlyList<short>? opening)
    {
        var drawn = new List<short>(MeoTaiLocTumble.Length(1));
        var grid = new short[MeoTaiLocGrid.Cells];
        for (var at = 0; at < grid.Length; at++)
        {
            grid[at] = opening is null ? cells.Draw(random) : opening[at];
        }

        // Laid by a walk over the places still free, so every set of places is as likely as any other.
        for (var laid = 0; laid < jackpots; laid++)
        {
            var free = grid.Count(cell => cell != MeoTaiLocGrid.Jackpot);
            var wanted = random.NextBelow(free);
            for (var at = 0; at < grid.Length; at++)
            {
                if (grid[at] != MeoTaiLocGrid.Jackpot && wanted-- == 0)
                {
                    grid[at] = MeoTaiLocGrid.Jackpot;
                    break;
                }
            }
        }

        drawn.AddRange(grid);
        var counts = new int[MeoTaiLocGrid.Jack + 1];
        for (var tier = 0; ; tier++)
        {
            Array.Clear(counts);
            foreach (var cell in grid)
            {
                counts[cell]++;
            }

            var winners = MeoTaiLocGrid.Paying.Order().Where(symbol => counts[symbol] >= MeoTaiLocGrid.WinningCount).ToList();
            if (winners.Count == 0)
            {
                drawn.Add(checked((short)multiplier));
                return [.. drawn];
            }

            if (tier + 1 > maxTiers)
            {
                return null;
            }

            var refill = new short[MeoTaiLocGrid.Cells];
            Array.Fill(refill, MeoTaiLocGrid.Empty);
            var next = new short[MeoTaiLocGrid.Cells];
            for (var column = 0; column < MeoTaiLocGrid.Columns; column++)
            {
                var row = 0;
                for (var at = 0; at < MeoTaiLocGrid.Rows; at++)
                {
                    var cell = grid[(at * MeoTaiLocGrid.Columns) + column];
                    if (!winners.Contains(cell))
                    {
                        next[(row++ * MeoTaiLocGrid.Columns) + column] = cell;
                    }
                }

                for (var at = 0; row < MeoTaiLocGrid.Rows; at++)
                {
                    var cell = cells.Draw(random);
                    refill[(at * MeoTaiLocGrid.Columns) + column] = cell;
                    next[(row++ * MeoTaiLocGrid.Columns) + column] = cell;
                }
            }

            drawn.AddRange(refill);
            grid = next;
        }
    }
}
