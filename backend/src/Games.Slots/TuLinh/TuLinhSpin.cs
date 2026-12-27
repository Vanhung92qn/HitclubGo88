using Games.Slots.Cc30;
using static Games.Slots.TuLinh.TuLinhSymbols;

namespace Games.Slots.TuLinh;

/// <summary>A cell of the grid that carries a value in coins: a Scatter of a paid spin, or a gem of a TOP UP board.</summary>
/// <param name="Cell">Where it sits, by reel: <c>reel · 3 + row</c>, row 0 at the top. The client's own index.</param>
/// <param name="Value">Its value in coins of the pay table.</param>
public sealed record TuLinhCell(int Cell, int Value);

/// <summary>
/// One spin of Kho Báu Tứ Linh, paid or free (Sprites/page_0.png … page_6.png of bundle ktek_slot_9991). Both read the same way —
/// 243 ways from reel 1, one wild standing for every paying symbol — and differ in what the reels hold and in what the gem does: on
/// a paid board the blue Scatter pays no line and only carries a value; on a FREE GAME board the green gem is the wild AND pays the
/// round's whole Scatter credit for each one of it.
/// </summary>
/// <param name="Free">Whether this is a FREE GAME spin.</param>
/// <param name="Matrix">The fifteen cells by reel, row 0 at the top.</param>
/// <param name="Wins">The ways won, in the pay table's order, as the client's <c>payLines</c>.</param>
/// <param name="Scatters">The blue Scatters with their values, ascending by cell; empty on a free spin.</param>
public sealed record TuLinhSpin(bool Free, IReadOnlyList<short> Matrix, IReadOnlyList<WayWin> Wins, IReadOnlyList<TuLinhCell> Scatters)
{
    /// <summary>What the ways pay, in coins of the pay table.</summary>
    public long LineCoins => Wins.Sum(win => checked((long)win.Ways * win.Pay));

    /// <summary>The Scatters' values added up, as the client's <c>winScatterCredit</c>: the free game's gem is worth this much.</summary>
    public int ScatterCredits => Scatters.Sum(scatter => scatter.Value);

    /// <summary>How many green gems a FREE GAME board shows; zero on a paid board, which holds none.</summary>
    public int Gems => Count(Matrix, Gem);

    /// <summary>Whether the paid board shows a wild, which is the only thing that may open the golden bowl.</summary>
    public bool HasWild => Count(Matrix, Wild) > 0;

    /// <summary>Six Scatters anywhere open the choice of free games.</summary>
    public bool OpensFreeGame => Scatters.Count >= ScattersForFreeGame;

    /// <summary>Whether three or more gems retrigger the FREE GAME.</summary>
    public bool Retriggers => Free && Gems >= TuLinhReels.FreeRetriggerGems;

    /// <summary>What a FREE GAME spin pays in coins: its ways, plus the round's Scatter credit once for every gem.</summary>
    public long FreeCoins(int scatterCredits) => checked(LineCoins + ((long)Gems * scatterCredits));

    /// <summary>
    /// Pays nothing and opens nothing: what an auto-lose draws until. No ways, no wild (so the golden bowl cannot open) and
    /// fewer than six Scatters (so neither free game can).
    /// </summary>
    public bool IsBlank => Wins.Count == 0 && !HasWild && !OpensFreeGame;

    /// <summary>What these cells do, with these Scatter values. Pure: the same cells always read the same.</summary>
    public static TuLinhSpin Read(bool free, IReadOnlyList<short> matrix, IReadOnlyList<TuLinhCell> scatters)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(scatters);
        if (matrix.Count != Cells)
        {
            throw new ArgumentException("Five reels of three.", nameof(matrix));
        }

        if (scatters.Any(scatter => scatter.Cell < 0 || scatter.Cell >= Cells || matrix[scatter.Cell] != Scatter || scatter.Value < 1))
        {
            throw new ArgumentException("Each Scatter sits on a Scatter cell of the grid and carries a value above zero.", nameof(scatters));
        }

        if (scatters.Count != Count(matrix, Scatter))
        {
            throw new ArgumentException("Every Scatter of the grid carries a value.", nameof(scatters));
        }

        // The wild of the read: the orb of fire on a paid board, the green gem on a FREE GAME board (page_4.png).
        var wins = Table.Read([.. matrix], Rows, free ? Gem : Wild);
        return new TuLinhSpin(free, [.. matrix], wins, [.. scatters.OrderBy(scatter => scatter.Cell)]);
    }

    /// <summary>Where an ordered free game lays its six Scatters: one on the top row of each reel, and a sixth under the first.</summary>
    private static readonly int[] ForcedScatters = [0, 1, Rows, 2 * Rows, 3 * Rows, 4 * Rows];

    /// <summary>The plain draw of a paid spin at this extra level.</summary>
    public static TuLinhSpin DrawPaid(IRandomSource random, int extraLevel)
    {
        ArgumentNullException.ThrowIfNull(random);
        return Valued(random, extraLevel, DrawCells(random, extraLevel, blank: false));
    }

    /// <summary>
    /// A paid spin an operator ordered the free game of: six Scatters, one on each reel and the sixth beside the first, which is
    /// a board the plain draw also reaches. The rest of the cells are drawn as usual.
    /// </summary>
    public static TuLinhSpin DrawFreeGame(IRandomSource random, int extraLevel)
    {
        ArgumentNullException.ThrowIfNull(random);
        var cells = DrawCells(random, extraLevel, blank: false);
        foreach (var cell in ForcedScatters)
        {
            cells[cell] = Scatter;
        }

        return Valued(random, extraLevel, cells);
    }

    /// <summary>A paid spin that pays nothing and opens nothing (<see cref="IsBlank"/>).</summary>
    public static TuLinhSpin DrawBlank(IRandomSource random, int extraLevel)
    {
        ArgumentNullException.ThrowIfNull(random);
        for (var attempt = 0; attempt < SpinChooser.LosingDraws; attempt++)
        {
            var spin = Valued(random, extraLevel, DrawCells(random, extraLevel, blank: true));
            if (spin.IsBlank)
            {
                return spin;
            }
        }

        throw new InvalidOperationException($"No spin of Kho Báu Tứ Linh that pays nothing in {SpinChooser.LosingDraws} draws.");
    }

    /// <summary>The plain draw of a FREE GAME spin at this extra level: the five beasts and the gem, no Scatter of its own.</summary>
    public static TuLinhSpin DrawFree(IRandomSource random, int extraLevel)
    {
        ArgumentNullException.ThrowIfNull(random);
        var reel = TuLinhReels.FreeCells(extraLevel);
        var cells = new short[Cells];
        for (var cell = 0; cell < Cells; cell++)
        {
            cells[cell] = reel.Draw(random);
        }

        return Read(true, cells, []);
    }

    /// <summary>A board whose Scatters carry the values of this extra level, each value equally likely.</summary>
    private static TuLinhSpin Valued(IRandomSource random, int extraLevel, short[] cells)
    {
        var values = TuLinhReels.ScatterValues(extraLevel);
        var scatters = new List<TuLinhCell>();
        for (var cell = 0; cell < Cells; cell++)
        {
            if (cells[cell] == Scatter)
            {
                scatters.Add(new TuLinhCell(cell, values[random.NextBelow(values.Count)]));
            }
        }

        return Read(false, cells, scatters);
    }

    /// <summary>
    /// The cells of a paid board. A blank draw leaves the wild and the Scatter off the reels outright, so the board can open
    /// nothing however the beasts fall, and only the ways have to be drawn again.
    /// </summary>
    private static short[] DrawCells(IRandomSource random, int extraLevel, bool blank)
    {
        var cells = new short[Cells];
        for (var reel = 0; reel < Reels; reel++)
        {
            var weights = TuLinhReels.PaidCells(extraLevel, reel);
            for (var row = 0; row < Rows; row++)
            {
                short cell;
                do
                {
                    cell = weights.Draw(random);
                }
                while (blank && cell is Wild or Scatter);

                cells[(reel * Rows) + row] = cell;
            }
        }

        return cells;
    }
}
