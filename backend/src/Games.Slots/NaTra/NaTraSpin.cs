using Games.Slots.Cc30;
using static Games.Slots.NaTra.NaTraSymbols;

namespace Games.Slots.NaTra;

/// <summary>
/// A paid spin of Na Tra and what it does (docs/HOP-DONG-SLOT-CC30.md §5; docs/THIET-KE-SLOT-CC30.md §3).
/// </summary>
/// <param name="Matrix">The fifteen cells by reel, row 0 at the top, as <c>mx</c>.</param>
/// <param name="Wins">The ways won (<c>pl</c>), in the pay table's order.</param>
/// <param name="Scatters">Each Scatter with its coins (<c>s0</c>), ascending by cell.</param>
/// <param name="Pick">The jackpot pick the spin opens (Thiên Kiếp, <c>bg</c>), drawn with it; null when it opens none.</param>
public sealed record NaTraSpin(IReadOnlyList<short> Matrix, IReadOnlyList<WayWin> Wins, IReadOnlyList<CellValue> Scatters, PickBoard? Pick)
{
    /// <summary>Scatters that open the free option (IMG 6).</summary>
    public const int ScattersForOption = 6;

    /// <summary>What the ways pay, in coins (<c>wa</c> ÷ coin). The Scatters' coins are only shown (<c>wsc</c>).</summary>
    public long WonCoins => Wins.Sum(win => win.Coins);

    /// <summary>The Scatters' coins (<c>wsc</c>; the free option's <c>ssi</c>).</summary>
    public long ScatterCoins => Scatters.Sum(scatter => scatter.Value);

    /// <summary>How many Wilds the grid shows: each one is a chance at the jackpot pick (IMG 5).</summary>
    public int Wilds => Count(Matrix, Wild);

    /// <summary>Six Scatters or more: the player chooses Đại Chiến or Luyện Công (<c>fso [1, 2]</c>).</summary>
    public bool OpensOption => Scatters.Count >= ScattersForOption;

    /// <summary>Fifteen Scatters pop the level's top jackpot at once (IMG 5; Q9).</summary>
    public bool PopsAtOnce => Scatters.Count == Matrix.Count;

    /// <summary>Pays nothing and opens nothing: what an auto-lose draws until (docs/TINH-NANG-CHO-PHEP.md).</summary>
    public bool IsBlank => Wins.Count == 0 && !OpensOption && Pick is null;

    /// <summary>
    /// What these cells do at this level. Pure: the same arguments always read the same. The Scatters' coins come in cell
    /// order; the pick, if any, was drawn with the spin.
    /// </summary>
    public static NaTraSpin Read(IReadOnlyList<short> matrix, IReadOnlyList<long> scatterCoins, PickBoard? pick)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(scatterCoins);
        var cells = matrix.ToArray();
        if (cells.Length != 15)
        {
            throw new ArgumentException("Five reels of three.", nameof(matrix));
        }

        var scatters = new List<CellValue>();
        for (var at = 0; at < cells.Length; at++)
        {
            if (cells[at] == Scatter)
            {
                if (scatters.Count == scatterCoins.Count)
                {
                    throw new ArgumentException("A Scatter without its coins.", nameof(scatterCoins));
                }

                scatters.Add(new CellValue(at, scatterCoins[scatters.Count]));
            }
        }

        if (scatters.Count != scatterCoins.Count)
        {
            throw new ArgumentException("Coins without a Scatter.", nameof(scatterCoins));
        }

        if (pick is not null && (scatters.Count >= ScattersForOption || Count(cells, Wild) == 0))
        {
            // Q8: the pick only comes with a Wild, and only on a spin that does not open the free option.
            throw new ArgumentException("A jackpot pick comes with a Wild, on a spin without the free option.", nameof(pick));
        }

        return new NaTraSpin(cells, Pays.Read(cells, 3, Wild), scatters, pick);
    }

    /// <summary>
    /// A plain spin: each cell from its reel's table (reels 1 and 5 without the Wild), each Scatter's coins in cell order, then,
    /// on a spin without the free option, the jackpot pick's chance for its Wilds and, if it opens, its board.
    /// </summary>
    public static NaTraSpin Draw(NaTraLevel level, IRandomSource random)
    {
        var (matrix, coins) = DrawCells(level, random);
        PickBoard? pick = null;
        var wilds = Count(matrix, Wild);
        if (wilds > 0 && coins.Count < ScattersForOption && random.NextBelow(1_000_000) < Math.Min(1_000_000, wilds * level.PickPerWildPpm))
        {
            pick = JackpotPick.Draw(level, random);
        }

        return Read(matrix, coins, pick);
    }

    /// <summary>Draws a plain spin until it pays nothing and opens nothing: an auto-lose's spin.</summary>
    public static NaTraSpin DrawBlank(NaTraLevel level, IRandomSource random) =>
        DrawUntil(level, random, spin => spin.IsBlank, () => Draw(level, random), "pays nothing");

    /// <summary>An operator's spin that opens the jackpot pick won with <paramref name="winner"/>; null when this level keeps it locked.</summary>
    public static NaTraSpin? DrawPick(NaTraLevel level, JackpotTier winner, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(level);
        if (!level.Unlocks(winner))
        {
            return null;
        }

        // Cells that may carry a pick (a Wild, no free option), then the board of the ordered jackpot.
        for (var draw = 0; draw < SpinChooser.LosingDraws; draw++)
        {
            var (matrix, coins) = DrawCells(level, random);
            if (Count(matrix, Wild) > 0 && coins.Count < ScattersForOption)
            {
                return Read(matrix, coins, JackpotPick.Draw(level, winner, random));
            }
        }

        throw new InvalidOperationException($"No spin with a Wild and without the free option in {SpinChooser.LosingDraws} draws.");
    }

    /// <summary>An operator's spin that opens the free option without popping (six Scatters or more, fewer than fifteen).</summary>
    public static NaTraSpin DrawOption(NaTraLevel level, IRandomSource random) =>
        DrawUntil(level, random, spin => spin.OpensOption && !spin.PopsAtOnce, () => Draw(level, random), "opens the free option");

    /// <summary>An operator's spin of fifteen Scatters: the top jackpot pops, and the free option opens.</summary>
    public static NaTraSpin DrawFifteen(NaTraLevel level, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(random);
        var matrix = Enumerable.Repeat(Scatter, 15).ToArray();
        var coins = matrix.Select(_ => (long)level.ScatterValues.Draw(random)).ToArray();
        return Read(matrix, coins, null);
    }

    /// <summary>How many cells show the symbol.</summary>
    public static int Count(IReadOnlyList<short> cells, short symbol)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var count = 0;
        foreach (var cell in cells)
        {
            count += cell == symbol ? 1 : 0;
        }

        return count;
    }

    /// <summary>Whether every cell is one its reel can show at this level: what an operator's or a test's grid must be.</summary>
    public static bool Fits(NaTraLevel level, IReadOnlyList<short> matrix)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(matrix);
        return matrix.Count == 15 && matrix.Select((cell, at) => (at / 3 is 0 or 4 ? level.Edge : level.Middle).Holds(cell)).All(holds => holds);
    }

    private static (short[] Matrix, List<long> Coins) DrawCells(NaTraLevel level, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(random);
        var matrix = new short[15];
        for (var at = 0; at < matrix.Length; at++)
        {
            matrix[at] = (at / 3 is 0 or 4 ? level.Edge : level.Middle).Draw(random);
        }

        var coins = new List<long>();
        foreach (var cell in matrix)
        {
            if (cell == Scatter)
            {
                coins.Add(level.ScatterValues.Draw(random));
            }
        }

        return (matrix, coins);
    }

    private static NaTraSpin DrawUntil(NaTraLevel level, IRandomSource random, Func<NaTraSpin, bool> wanted, Func<NaTraSpin> draw, string what)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(random);
        for (var attempt = 0; attempt < SpinChooser.LosingDraws; attempt++)
        {
            var spin = draw();
            if (wanted(spin))
            {
                return spin;
            }
        }

        throw new InvalidOperationException($"No spin of extra level {level.Extra} that {what} in {SpinChooser.LosingDraws} draws.");
    }
}
