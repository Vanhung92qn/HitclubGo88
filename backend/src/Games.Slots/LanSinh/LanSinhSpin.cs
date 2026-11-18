using Games.Slots.Cc30;
using static Games.Slots.LanSinh.LanSinhSymbols;

namespace Games.Slots.LanSinh;

/// <summary>
/// A golden stack ("Dải Vàng", <c>gsi</c>, docs/HOP-DONG-SLOT-CC30-WAYS.md §2.6): reels side by side, each covered whole by one symbol —
/// in a free spin reels 2 to 4 by the gold Wild instead (LSIMG 3).
/// </summary>
/// <param name="Symbol">The symbol the stack shows.</param>
/// <param name="Reels">The reels it covers, 0 to 4, ascending.</param>
public sealed record GoldenStrip(short Symbol, IReadOnlyList<int> Reels);

/// <summary>A Wild of the stopped reels and whether it turned (<c>tfw</c>, §2.5).</summary>
/// <param name="Cell">Its cell in the grid, by reel: reel ⌊cell / 4⌋, row cell mod 4.</param>
public readonly record struct WildTurn(int Cell, bool Turned);

/// <summary>
/// One spin of Lân Sinh Phú Quý, paid or free (docs/HOP-DONG-SLOT-CC30-WAYS.md §2.3-§2.9): the reels stop with any golden stack on
/// them (<c>mx0</c>'s first grid), a Wild may turn and fill its reel with gold (<c>mx</c>), then the 1024 ways read and the Wilds give
/// their chance of Lì Xì Phát Lộc.
/// </summary>
/// <param name="Stopped">The twenty cells the reels stop on, by reel, row 0 at the top: <c>mx0</c>'s first grid.</param>
/// <param name="Matrix">The grid after the turned Wilds filled their reels: <c>mx</c>, what the ways read.</param>
/// <param name="Stack">The golden stack; null for none.</param>
/// <param name="Turns">Every red Wild of <paramref name="Stopped"/>, by cell, and whether it turned.</param>
/// <param name="Free">A free spin.</param>
/// <param name="Wins">The ways won (<c>pl</c>), in the pay table's order.</param>
/// <param name="Envelopes">The spin opens Lì Xì Phát Lộc (<c>bg</c>).</param>
public sealed record LanSinhSpin(
    IReadOnlyList<short> Stopped, IReadOnlyList<short> Matrix, GoldenStrip? Stack, IReadOnlyList<WildTurn> Turns, bool Free,
    IReadOnlyList<WayWin> Wins, bool Envelopes)
{
    public const int Reels = 5;

    public const int Rows = 4;

    public const int CellCount = Reels * Rows;

    /// <summary>The free spins a paid spin opens for a Scatter run of 3, 4 or 5 reels (LSIMG 3).</summary>
    public static int FreeSpinsFor(int scatterReels) => scatterReels switch
    {
        3 => 8,
        4 => 12,
        5 => 20,
        _ => 0,
    };

    /// <summary>The free spins a free spin adds for a Scatter run of three reels or more (LSIMG 3: "+5").</summary>
    public const int MoreFreeSpins = 5;

    /// <summary>How many reels the Scatter's run covers, with the red and the purple Wild standing for it (LS1); 0 for a run that pays nothing.</summary>
    public int ScatterReels
    {
        get
        {
            foreach (var win in Wins)
            {
                if (win.Symbol == Scatter)
                {
                    return win.Reels;
                }
            }

            return 0;
        }
    }

    /// <summary>What the ways pay, in coins.</summary>
    public long WonCoins => Wins.Sum(win => win.Coins);

    /// <summary>The Wild cells of the grid: each shoots a coin into the Lân (§2.7).</summary>
    public int Wilds => Matrix.Count(IsWild);

    /// <summary>A paid spin's free spins (8, 12, 20), or the free spins a free spin adds (5); 0 for none.</summary>
    public int FreeSpinsWon => Free ? (ScatterReels >= 3 ? MoreFreeSpins : 0) : FreeSpinsFor(ScatterReels);

    /// <summary>Pays nothing and opens nothing: what an auto-lose or an operator's "nothing" draws until.</summary>
    public bool IsBlank => Wins.Count == 0 && !Envelopes;

    /// <summary>Whether a Wild turned.</summary>
    public bool Turned => Turns.Any(turn => turn.Turned);

    /// <summary>
    /// What these stopped cells come to. Pure: the same arguments always read the same. A turned Wild becomes purple and the rest of its
    /// reel gold; then the ways read the grid that leaves.
    /// </summary>
    /// <param name="envelopes">Whether the spin's draw opened Lì Xì Phát Lộc: a chance, never read from the cells.</param>
    public static LanSinhSpin Read(IReadOnlyList<short> stopped, GoldenStrip? stack, IReadOnlyList<WildTurn> turns, bool free, bool envelopes)
    {
        ArgumentNullException.ThrowIfNull(stopped);
        ArgumentNullException.ThrowIfNull(turns);
        if (stopped.Count != CellCount)
        {
            throw new ArgumentException("Five reels of four.", nameof(stopped));
        }

        var matrix = stopped.ToArray();
        foreach (var turn in turns)
        {
            if (turn.Cell < 0 || turn.Cell >= CellCount || stopped[turn.Cell] != Wild)
            {
                throw new ArgumentException($"Cell {turn.Cell} shows no red Wild to turn.", nameof(turns));
            }

            if (turn.Turned)
            {
                var reel = turn.Cell / Rows;
                for (var row = 0; row < Rows; row++)
                {
                    matrix[(reel * Rows) + row] = GoldWild;
                }
            }
        }

        foreach (var turn in turns)
        {
            if (turn.Turned)
            {
                matrix[turn.Cell] = PurpleWild;
            }
        }

        return new LanSinhSpin([.. stopped], matrix, stack, [.. turns], free, Pays.Read(matrix, Rows), envelopes);
    }

    /// <summary>A spin as drawn: the cells, a golden stack, the Wilds that turn, then the chance of Lì Xì Phát Lộc.</summary>
    public static LanSinhSpin Draw(bool free, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var cells = DrawCells(random);
        var stack = DrawStack(free, random);
        Cover(cells, stack, free);
        return Stop(cells, stack, free, random, drawEnvelopes: true);
    }

    /// <summary>
    /// A spin whose Scatter runs exactly <paramref name="reels"/> reels (an operator's free spins, LS8): a Scatter on each of the first
    /// reels, none — and no Wild — on the one after. No golden stack, and never Lì Xì Phát Lộc.
    /// </summary>
    public static LanSinhSpin DrawScatterRun(int reels, bool free, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (reels is < 3 or > Reels)
        {
            throw new ArgumentOutOfRangeException(nameof(reels), reels, "A run that opens free spins covers three reels or more.");
        }

        var cells = DrawCells(random);
        for (var reel = 0; reel < reels; reel++)
        {
            if (!Shows(cells, reel, Scatter))
            {
                cells[(reel * Rows) + random.NextBelow(Rows)] = Scatter;
            }
        }

        if (reels < Reels)
        {
            for (var draw = 0; Shows(cells, reels, Scatter) || Shows(cells, reels, Wild); draw++)
            {
                if (draw == SpinChooser.LosingDraws)
                {
                    throw new InvalidOperationException($"No reel without a Scatter in {SpinChooser.LosingDraws} draws.");
                }

                for (var row = 0; row < Rows; row++)
                {
                    cells[(reels * Rows) + row] = LanSinhOdds.CellsOf(reels).Draw(random);
                }
            }
        }

        var spin = Stop(cells, null, free, random, drawEnvelopes: false);
        return spin.ScatterReels == reels ? spin : throw new InvalidOperationException("A drawn run that is not the run asked for.");
    }

    /// <summary>A spin as drawn but showing a Wild, and opening Lì Xì Phát Lộc for sure (an operator's Lì Xì, LS8).</summary>
    public static LanSinhSpin DrawEnvelopes(bool free, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        for (var draw = 0; draw < SpinChooser.LosingDraws; draw++)
        {
            var cells = DrawCells(random);
            var stack = DrawStack(free, random);
            Cover(cells, stack, free);
            var spin = Stop(cells, stack, free, random, drawEnvelopes: false);
            if (spin.Wilds > 0)
            {
                return spin with { Envelopes = true };
            }
        }

        throw new InvalidOperationException($"No spin with a Wild in {SpinChooser.LosingDraws} draws.");
    }

    /// <summary>Draws until the spin pays nothing and opens nothing: an auto-lose's spin, or an operator's "nothing".</summary>
    public static LanSinhSpin DrawBlank(bool free, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        for (var draw = 0; draw < SpinChooser.LosingDraws; draw++)
        {
            var cells = DrawCells(random);
            var stack = DrawStack(free, random);
            Cover(cells, stack, free);
            var spin = Stop(cells, stack, free, random, drawEnvelopes: false);
            if (spin.IsBlank)
            {
                return spin;
            }
        }

        throw new InvalidOperationException($"No spin that pays nothing in {SpinChooser.LosingDraws} draws.");
    }

    /// <summary>The twenty cells, each from its reel's table.</summary>
    public static short[] DrawCells(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var cells = new short[CellCount];
        for (var reel = 0; reel < Reels; reel++)
        {
            var table = LanSinhOdds.CellsOf(reel);
            for (var row = 0; row < Rows; row++)
            {
                cells[(reel * Rows) + row] = table.Draw(random);
            }
        }

        return cells;
    }

    /// <summary>A golden stack, or none: its chance, its reels side by side anywhere they fit, its symbol (LS2).</summary>
    public static GoldenStrip? DrawStack(bool free, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (random.NextBelow(LanSinhOdds.ChanceScale) >= (free ? LanSinhOdds.FreeStackPpm : LanSinhOdds.NormalStackPpm))
        {
            return null;
        }

        int length = (free ? LanSinhOdds.FreeStackReels : LanSinhOdds.NormalStackReels).Draw(random);
        var first = random.NextBelow(Reels - length + 1);
        return new GoldenStrip(LanSinhOdds.StackSymbols.Draw(random), [.. Enumerable.Range(first, length)]);
    }

    /// <summary>Covers a stack's reels whole: with its symbol, or in a free spin with the gold Wild on reels 2 to 4 (LSIMG 3).</summary>
    public static void Cover(short[] cells, GoldenStrip? stack, bool free)
    {
        ArgumentNullException.ThrowIfNull(cells);
        if (stack is null)
        {
            return;
        }

        foreach (var reel in stack.Reels)
        {
            var shown = free && reel is >= 1 and <= 3 ? GoldWild : stack.Symbol;
            for (var row = 0; row < Rows; row++)
            {
                cells[(reel * Rows) + row] = shown;
            }
        }
    }

    // The Wilds of the stopped cells turn — one a reel, by chance (LS3) — and the spin reads; the chance of Lì Xì when asked.
    private static LanSinhSpin Stop(short[] cells, GoldenStrip? stack, bool free, IRandomSource random, bool drawEnvelopes)
    {
        var turns = new List<WildTurn>();
        for (var reel = 1; reel <= 3; reel++)
        {
            var wilds = new List<int>();
            for (var row = 0; row < Rows; row++)
            {
                if (cells[(reel * Rows) + row] == Wild)
                {
                    wilds.Add((reel * Rows) + row);
                }
            }

            if (wilds.Count == 0)
            {
                continue;
            }

            var turned = random.NextBelow(LanSinhOdds.ChanceScale) < LanSinhOdds.TurnPpm ? wilds[random.NextBelow(wilds.Count)] : -1;
            turns.AddRange(wilds.Select(cell => new WildTurn(cell, cell == turned)));
        }

        var spin = Read(cells, stack, turns, free, envelopes: false);
        if (drawEnvelopes && spin.Wilds > 0 && random.NextBelow(LanSinhOdds.ChanceScale) < LanSinhOdds.EnvelopesPpm(spin.Wilds, free))
        {
            spin = spin with { Envelopes = true };
        }

        return spin;
    }

    /// <summary>Whether a reel, 0 to 4, shows the symbol.</summary>
    public static bool Shows(IReadOnlyList<short> cells, int reel, short symbol)
    {
        ArgumentNullException.ThrowIfNull(cells);
        for (var row = 0; row < Rows; row++)
        {
            if (cells[(reel * Rows) + row] == symbol)
            {
                return true;
            }
        }

        return false;
    }
}
