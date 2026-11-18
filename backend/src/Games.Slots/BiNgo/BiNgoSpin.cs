using Games.Slots.Cc30;

namespace Games.Slots.BiNgo;

/// <summary>Wilds a Wild turned (<c>sRw</c>: "&lt;the Wild&gt;:&lt;cell&gt;,&lt;cell&gt;"; DataStore9801.ts:86-97).</summary>
/// <param name="Source">The Wild beside them before the turn: of two, the lower cell.</param>
/// <param name="Cells">The high symbols it turned, ascending.</param>
public sealed record BiNgoSpread(int Source, IReadOnlyList<int> Cells);

/// <summary>What a line pays (<c>pl</c>: "&lt;line&gt;;&lt;count&gt;;&lt;amount&gt;;&lt;symbol&gt;;&lt;multiplier&gt;").</summary>
/// <param name="Multiplier">The sum of the multipliers of the Wilds the combination takes, 1 when none has one (BNT v 8 line 3: K-2 and K-3 ⇒ 5).</param>
/// <param name="Coins">What it pays in line bets: the table's times the multiplier.</param>
public sealed record BiNgoLine(int Line, int Count, BiNgoSymbol Symbol, int Multiplier, long Coins);

/// <summary>
/// One grid of Bí Ngô as a step shows it (docs/HOP-DONG-SLOT-CC30-RESPIN.md §2.5, §2.7): the cells before the Wilds turned their
/// neighbours (<c>mx0</c>) and after (<c>mx</c>), the turns, the lines, the Wilds new to the grid and the moon's pushes.
/// </summary>
/// <param name="Matrix">The grid as it stops, the turns made (<c>mx</c>).</param>
/// <param name="Before">The grid before the turns (<c>mx0</c>); null when no Wild turned anything.</param>
/// <param name="NewWilds">The Wilds the grid did not hold before this draw: the ones dropped and the ones turned.</param>
/// <param name="Pushes">The Scatters that push the moon ("A-1").</param>
public sealed record BiNgoSpin(
    IReadOnlyList<BiNgoCell> Matrix, IReadOnlyList<BiNgoCell>? Before, IReadOnlyList<BiNgoSpread> Spreads, IReadOnlyList<BiNgoLine> Lines, int NewWilds, int Pushes)
{
    /// <summary>What the lines pay, in line bets.</summary>
    public long WonCoins => Lines.Sum(line => line.Coins);

    /// <summary>The Wilds on the grid.</summary>
    public int Wilds => Matrix.Count(cell => cell.IsWild);

    /// <summary>Every cell a Wild: the free game's jackpot (BNIMG 4).</summary>
    public bool IsFull => Wilds == BiNgoSymbols.Cells;

    /// <summary>
    /// The reading of a grid (pure: the recorded sessions are read with it): the cells as drawn, Wilds held and dropped
    /// (<paramref name="before"/>), and as they stop (<paramref name="after"/>), every change a high symbol turned by a Wild beside it.
    /// </summary>
    /// <param name="held">How many Wilds the grid held from the step before it, kept where they were.</param>
    /// <param name="lines">Whether the grid's lines pay: not on the free game's full grid, which pays its jackpot alone (BNT v 14).</param>
    public static BiNgoSpin Read(IReadOnlyList<BiNgoCell> before, IReadOnlyList<BiNgoCell> after, int held, bool lines = true)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        if (before.Count != BiNgoSymbols.Cells || after.Count != BiNgoSymbols.Cells)
        {
            throw new ArgumentException("A grid of Bí Ngô is fifteen cells.");
        }

        var turned = new SortedDictionary<int, List<int>>();
        for (var cell = 0; cell < BiNgoSymbols.Cells; cell++)
        {
            if (before[cell] == after[cell])
            {
                continue;
            }

            var source = BiNgoSymbols.Beside(cell).Where(beside => before[beside].IsWild).DefaultIfEmpty(-1).Min();
            if (!before[cell].IsHigh || !after[cell].IsWild || source < 0)
            {
                throw new ArgumentException($"Cell {cell} changed from {before[cell]} to {after[cell]}: only a high symbol beside a Wild turns.");
            }

            if (!turned.TryGetValue(source, out var cells))
            {
                turned[source] = cells = [];
            }

            cells.Add(cell);
        }

        var spreads = turned.Select(entry => new BiNgoSpread(entry.Key, entry.Value)).ToArray();
        var newWilds = after.Count(cell => cell.IsWild) - held;
        if (newWilds < 0)
        {
            throw new ArgumentException("A grid holds every Wild of the step before it.");
        }

        return new BiNgoSpin(
            [.. after],
            spreads.Length > 0 ? [.. before] : null,
            spreads,
            lines ? LinesOf(after) : [],
            newWilds,
            after.Count(cell => cell.PushesMoon));
    }

    /// <summary>
    /// What a grid's lines pay (BNIMG 7): each line its best combination from reel 1, a Wild standing in for every symbol but the
    /// Scatter; a combination's Wilds add their multipliers, 1 when none has one.
    /// </summary>
    public static IReadOnlyList<BiNgoLine> LinesOf(IReadOnlyList<BiNgoCell> grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        var cells = grid.Select(cell => new LineCell(cell.Symbol == BiNgoSymbol.Scatter ? LineCell.Breaks : (int)cell.Symbol, cell.IsWild)).ToArray();
        return
        [
            .. BiNgoSymbols.Lines
                .Read(cells, (int)BiNgoSymbol.Wild, BiNgoSymbols.LeastCount, (symbol, count, taken) => BiNgoSymbols.Pays((BiNgoSymbol)symbol, count) * MultiplierOf(grid, taken))
                .Select(pay => new BiNgoLine(pay.Line, pay.Count, (BiNgoSymbol)pay.Symbol, MultiplierOf(grid, pay.Cells), pay.Value)),
        ];
    }

    private static int MultiplierOf(IReadOnlyList<BiNgoCell> grid, IReadOnlyList<int> cells) => Math.Max(1, cells.Sum(cell => grid[cell].Multiplier));
}

/// <summary>What an order lays on a paid spin's grid before the rest is drawn (docs/THIET-KE-SLOT-CC30-RESPIN.md §3.2 BN7).</summary>
/// <param name="Cells">The cells laid, by index.</param>
/// <param name="Blank">The grid pays nothing: no line, no Wild, no Scatter that pushes the moon (an order of nothing, the auto-lose).</param>
/// <param name="NoWilds">The grid drops no Wild, so no respin follows it: an order of a free game that waits for the next spin pushes the
/// moon by its two Scatters and no more, and opens no free game of its own (the lane's review, 2026-11-19).</param>
public sealed record BiNgoLaid(IReadOnlyDictionary<int, BiNgoCell> Cells, bool Blank, bool NoWilds = false)
{
    public static BiNgoLaid None { get; } = new(new Dictionary<int, BiNgoCell>(), false);
}

/// <summary>The draws of Bí Ngô's grids, by its odds.</summary>
public static class BiNgoDraw
{
    /// <summary>
    /// A grid: the Wilds of <paramref name="held"/> where they were, the rest drawn from the mode's reel — at most one Wild dropped
    /// a reel, a reel that holds Wilds included (BNIMG 1), and in the paid game at most two Scatters, one a reel (BNIMG 2) — then
    /// the Wilds turn the high symbols beside them, once (the turned ones turn nothing: BNT v 4, 13).
    /// </summary>
    /// <param name="held">The grid of the step before, whose Wilds stay; null for a grid that holds none.</param>
    public static BiNgoSpin Grid(IReadOnlyList<BiNgoCell>? held, bool free, BiNgoOdds odds, IRandomSource random, BiNgoLaid? laid = null)
    {
        ArgumentNullException.ThrowIfNull(odds);
        ArgumentNullException.ThrowIfNull(random);
        laid ??= BiNgoLaid.None;
        var cells = new BiNgoCell?[BiNgoSymbols.Cells];
        var kept = 0;
        if (held is not null)
        {
            for (var cell = 0; cell < BiNgoSymbols.Cells; cell++)
            {
                if (held[cell].IsWild)
                {
                    cells[cell] = held[cell];
                    kept++;
                }
            }
        }

        var dropped = new bool[BiNgoSymbols.Columns];
        var scatterIn = new bool[BiNgoSymbols.Columns];
        var scatters = 0;
        foreach (var (cell, laidCell) in laid.Cells)
        {
            cells[cell] = laidCell;
            var reel = BiNgoSymbols.At(cell).Reel;
            dropped[reel] |= laidCell.IsWild;
            if (laidCell.Symbol == BiNgoSymbol.Scatter)
            {
                scatterIn[reel] = true;
                scatters++;
            }
        }

        var reelOf = free ? odds.FreeReel : odds.NormalReel;
        for (var cell = 0; cell < BiNgoSymbols.Cells; cell++)
        {
            if (cells[cell] is not null)
            {
                continue;
            }

            var reel = BiNgoSymbols.At(cell).Reel;
            BiNgoSymbol symbol;
            do
            {
                symbol = (BiNgoSymbol)reelOf.Draw(random);
            }
            while ((symbol == BiNgoSymbol.Wild && (dropped[reel] || laid.Blank || laid.NoWilds))
                || (symbol == BiNgoSymbol.Scatter && (free || scatterIn[reel] || scatters >= 2)));

            var mark = 0;
            if (symbol == BiNgoSymbol.Wild)
            {
                dropped[reel] = true;
            }
            else if (symbol == BiNgoSymbol.Scatter)
            {
                scatterIn[reel] = true;
                scatters++;
                mark = !laid.Blank && random.NextBelow(PayRates.Scale) < odds.PushBp ? 1 : 0;
            }

            cells[cell] = new BiNgoCell(symbol, mark);
        }

        BiNgoCell[] before = [.. cells.Select(cell => cell!.Value)];
        return BiNgoSpin.Read(before, Turn(before, free, odds, random, laid.Blank), kept);
    }

    /// <summary>
    /// The grid of the free spin that pops the jackpot (an order's, BN7): a Wild dropped on every reel whose middle holds none, every
    /// other cell a high symbol, and the Wilds turn them all. Nothing a free spin could not draw.
    /// </summary>
    public static BiNgoSpin Full(IReadOnlyList<BiNgoCell> held, BiNgoOdds odds, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(odds);
        ArgumentNullException.ThrowIfNull(random);
        var before = new BiNgoCell[BiNgoSymbols.Cells];
        var kept = held.Count(cell => cell.IsWild);
        for (var reel = 0; reel < BiNgoSymbols.Columns; reel++)
        {
            var middle = (reel * BiNgoSymbols.Rows) + 1;
            for (var cell = reel * BiNgoSymbols.Rows; cell < (reel + 1) * BiNgoSymbols.Rows; cell++)
            {
                before[cell] = held[cell].IsWild
                    ? held[cell]
                    : cell == middle
                        ? new BiNgoCell(BiNgoSymbol.Wild)
                        : new BiNgoCell((BiNgoSymbol)((int)BiNgoSymbol.Spider + random.NextBelow(5)));
            }
        }

        return BiNgoSpin.Read(before, Turn(before, free: true, odds, random, blank: false), kept, lines: false);
    }

    // The Wilds of the grid as drawn turn the high symbols beside them, each once: always in the free game (BNT, 6 spins of 6),
    // by the odds in the paid game ("có khả năng", BNIMG 1); a turned Wild may carry a multiplier, a dropped one never (BNT, 3 of 9).
    private static BiNgoCell[] Turn(BiNgoCell[] before, bool free, BiNgoOdds odds, IRandomSource random, bool blank)
    {
        var after = (BiNgoCell[])before.Clone();
        if (blank)
        {
            return after;
        }

        for (var cell = 0; cell < BiNgoSymbols.Cells; cell++)
        {
            if (!before[cell].IsHigh || !BiNgoSymbols.Beside(cell).Any(beside => before[beside].IsWild))
            {
                continue;
            }

            if (free || random.NextBelow(PayRates.Scale) < odds.SpreadBp)
            {
                var draw = random.NextBelow(PayRates.Scale);
                after[cell] = new BiNgoCell(BiNgoSymbol.Wild, draw < odds.TimesThreeBp ? 3 : draw < odds.TimesThreeBp + odds.TimesTwoBp ? 2 : 0);
            }
        }

        return after;
    }
}
