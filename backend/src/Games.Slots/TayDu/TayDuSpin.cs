using Games.Slots.Cc30;
using static Games.Slots.TayDu.TayDuSymbols;

namespace Games.Slots.TayDu;

/// <summary>
/// A paid spin of Tây Du (docs/HOP-DONG-SLOT-CC30-WAYS.md §3.4-§3.5): thirty cells stop, five reels of six (<c>mx0</c>, by reel, row 0 at
/// the top), of which the bottom three show; from reel 2, each Kim Đan the shown rows hold opens one row more, from the next reel on, and
/// the first reel without one stops it (TDIMG 4; the client's sticky wilds, SlotTable9947.ts:154-188, count the same Kim Đan, first in its
/// scan). The ways read the bottom <see cref="Rows"/> rows of every reel (<c>mx</c>); six rows — a Kim Đan on each of reels 2, 3 and 4 —
/// open the free game; a Bonus Hồ Lô shown on each of reels 1, 3 and 5 opens Tiệc Bàn Đào.
/// </summary>
/// <param name="Stopped">The thirty cells, by reel.</param>
/// <param name="Wins">What the shown grid wins, symbol by symbol (<c>pl</c>).</param>
public sealed record TayDuSpin(IReadOnlyList<short> Stopped, IReadOnlyList<WayWin> Wins)
{
    public const int Reels = 5;

    /// <summary>The rows every reel stops on (NORMAL_TABLE_FORMAT [6,6,6,6,6], Config9947.ts:133).</summary>
    public const int AllRows = 6;

    /// <summary>The rows a spin shows before any opens.</summary>
    public const int LeastRows = 3;

    /// <summary>The reels a Kim Đan stops on, from 0: 2, 3 and 4 (TDIMG 3).</summary>
    public static IReadOnlyList<int> KimDanReels { get; } = [1, 2, 3];

    /// <summary>The reels a Bonus Hồ Lô stops on, from 0: 1, 3 and 5 (TDIMG 3).</summary>
    public static IReadOnlyList<int> BonusReels { get; } = [0, 2, 4];

    /// <summary>The rows shown: three, and one for each Kim Đan of the run from reel 2.</summary>
    public int Rows => RowsOf(Stopped);

    /// <summary>The shown grid, by reel: the bottom <see cref="Rows"/> cells of each reel (<c>mx</c>).</summary>
    public IReadOnlyList<short> Matrix => Shown(Stopped, Rows);

    public long WonCoins => Wins.Sum(win => win.Coins);

    /// <summary>Six rows: Đại Náo Thiên Cung, 8 free spins (TDIMG 5).</summary>
    public bool OpensFreeGame => Rows == AllRows;

    /// <summary>A Bonus Hồ Lô shown on each of reels 1, 3 and 5: Tiệc Bàn Đào (TDIMG 6).</summary>
    public bool OpensPeaches
    {
        get
        {
            var rows = Rows;
            return BonusReels.All(reel => Enumerable.Range(AllRows - rows, rows).Any(row => Stopped[(reel * AllRows) + row] == Bonus));
        }
    }

    /// <summary>A spin that pays nothing and opens nothing: what an auto-lose and the order of nothing give.</summary>
    public bool IsBlank => Wins.Count == 0 && !OpensFreeGame && !OpensPeaches;

    /// <summary>
    /// The rows thirty stopped cells show: from reel 2, a Kim Đan in the rows shown so far opens one more from the next reel on; the first
    /// reel with none stops the run (TutorialData9947.json session 2: Kim Đan at 10, 14 and 19 ⇒ six).
    /// </summary>
    public static int RowsOf(IReadOnlyList<short> stopped)
    {
        ArgumentNullException.ThrowIfNull(stopped);
        if (stopped.Count != Reels * AllRows)
        {
            throw new ArgumentException("Five reels of six.", nameof(stopped));
        }

        var rows = LeastRows;
        foreach (var reel in KimDanReels)
        {
            var top = AllRows - rows;
            if (!Enumerable.Range(top, rows).Any(row => stopped[(reel * AllRows) + row] == Wild))
            {
                break;
            }

            rows++;
        }

        return rows;
    }

    /// <summary>A spin of these stopped cells, read: its rows, its grid, its ways.</summary>
    public static TayDuSpin Read(IReadOnlyList<short> stopped)
    {
        var rows = RowsOf(stopped);
        return new TayDuSpin([.. stopped], Pays.Read([.. Shown(stopped, rows)], rows, Wild));
    }

    /// <summary>A paid spin as the reels draw it.</summary>
    public static TayDuSpin Draw(IRandomSource random) => Read(Cells(random, kimDan: null, bonus: null));

    /// <summary>The order of the free game: a Kim Đan shown on each of reels 2, 3 and 4 — at a row the run shows when it comes to that reel.</summary>
    public static TayDuSpin DrawFreeGame(IRandomSource random) =>
        Read(Cells(random, kimDan: reel => LeastRows - reel + 1 + random.NextBelow(AllRows - (LeastRows - reel + 1)), bonus: null));

    /// <summary>The order of Tiệc Bàn Đào: a Bonus Hồ Lô on each of reels 1, 3 and 5, in the three rows every spin shows.</summary>
    public static TayDuSpin DrawPeaches(IRandomSource random) =>
        Read(Cells(random, kimDan: null, bonus: () => LeastRows + random.NextBelow(AllRows - LeastRows)));

    /// <summary>A spin that pays nothing and opens nothing: the reels drawn again until they stop so.</summary>
    public static TayDuSpin DrawBlank(IRandomSource random)
    {
        for (var draw = 0; draw < 10_000; draw++)
        {
            if (Draw(random) is { IsBlank: true } blank)
            {
                return blank;
            }
        }

        throw new InvalidOperationException("No blank spin of Tây Du in 10,000 draws.");
    }

    /// <summary>The bottom <paramref name="rows"/> cells of each reel of thirty.</summary>
    public static IReadOnlyList<short> Shown(IReadOnlyList<short> stopped, int rows)
    {
        ArgumentNullException.ThrowIfNull(stopped);
        return [.. Enumerable.Range(0, Reels).SelectMany(reel => stopped.Skip((reel * AllRows) + AllRows - rows).Take(rows))];
    }

    // Thirty cells: the plain draw, then a Kim Đan on reels 2-4 and a Bonus on reels 1, 3, 5, each by its chance, at most one a reel, at a
    // row drawn evenly — or at the row an order asks (kimDan by the reel's index, bonus any reel).
    private static short[] Cells(IRandomSource random, Func<int, int>? kimDan, Func<int>? bonus)
    {
        ArgumentNullException.ThrowIfNull(random);
        var cells = new short[Reels * AllRows];
        for (var at = 0; at < cells.Length; at++)
        {
            cells[at] = TayDuOdds.Cells.Draw(random);
        }

        var kimDanRows = new int[Reels];
        Array.Fill(kimDanRows, -1);
        foreach (var reel in KimDanReels)
        {
            if (kimDan is not null || random.NextBelow(TayDuOdds.ChanceScale) < TayDuOdds.KimDanPpm)
            {
                var row = kimDan?.Invoke(reel) ?? random.NextBelow(AllRows);
                kimDanRows[reel] = row;
                cells[(reel * AllRows) + row] = Wild;
            }
        }

        foreach (var reel in BonusReels)
        {
            if (bonus is not null || random.NextBelow(TayDuOdds.ChanceScale) < TayDuOdds.BonusPpm)
            {
                var row = bonus?.Invoke() ?? random.NextBelow(AllRows);
                if (row == kimDanRows[reel])
                {
                    // Reel 3 holds both: the Bonus takes another of the reel's rows, evenly — shown ones only for an order's.
                    row = bonus is null ? (row + 1 + random.NextBelow(AllRows - 1)) % AllRows : LeastRows + ((row - LeastRows + 1 + random.NextBelow(AllRows - LeastRows - 1)) % (AllRows - LeastRows));
                }

                cells[(reel * AllRows) + row] = Bonus;
            }
        }

        return cells;
    }
}

/// <summary>
/// A free spin of Đại Náo Thiên Cung (docs/HOP-DONG-SLOT-CC30-WAYS.md §3.6): five reels of three, every Wild the free game holds on its
/// cells (the middle one, cell 7, from the first spin on), one new Wild sometimes, reels drawn without Kim Đan or Bonus (TD4).
/// </summary>
/// <param name="Matrix">The fifteen cells, by reel, with every Wild held (<c>mx</c>).</param>
/// <param name="NewWild">The cell of the Wild this spin brought; null for none.</param>
/// <param name="Wins">What it wins, symbol by symbol, before the multiplier (<c>pl</c>).</param>
public sealed record TayDuFreeSpin(IReadOnlyList<short> Matrix, int? NewWild, IReadOnlyList<WayWin> Wins)
{
    public const int Rows = 3;

    /// <summary>The Wild the client sets as the free game opens, reel 3 row 2 (SlotTable9947.ts:368-371; FreeStickyWild9947.ts:79-87).</summary>
    public const int MiddleCell = 7;

    /// <summary>The most a spin raises the multiplier: the client has three skills to show it (FreeSpineController9947.ts:168-196; TD5).</summary>
    public const int MostRaise = 3;

    /// <summary>The cells a new Wild goes to: reels 2, 3 and 4.</summary>
    public static IReadOnlyList<int> WildCells { get; } = [.. Enumerable.Range(Rows, 3 * Rows)];

    public long WonCoins => Wins.Sum(win => win.Coins);

    /// <summary>What the spin adds to the multiplier: one for each weapon with a run of five reels, at most <see cref="MostRaise"/>.</summary>
    public int Raise => Math.Min(MostRaise, Wins.Count(win => win.Reels == 5 && Weapons.Contains(win.Symbol)));

    /// <summary>The cells of its Wilds, held ones and a new one.</summary>
    public IReadOnlyList<int> Wilds => [.. Enumerable.Range(0, Matrix.Count).Where(cell => Matrix[cell] == Wild)];

    /// <summary>A free spin of a game that holds these Wilds: maybe one new, then the reels, then every Wild on its cell.</summary>
    public static TayDuFreeSpin Draw(IReadOnlyList<int> held, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(random);
        int? added = null;
        if (random.NextBelow(TayDuOdds.ChanceScale) < TayDuOdds.NewWildPpm)
        {
            var open = WildCells.Where(cell => !held.Contains(cell)).ToList();
            if (open.Count > 0)
            {
                added = open[random.NextBelow(open.Count)];
            }
        }

        var cells = new short[TayDuSpin.Reels * Rows];
        for (var at = 0; at < cells.Length; at++)
        {
            cells[at] = TayDuOdds.FreeCells.Draw(random);
        }

        return Read(cells, held, added);
    }

    /// <summary>A free spin of these drawn cells, with the Wilds held and the new one laid over them, read.</summary>
    public static TayDuFreeSpin Read(IReadOnlyList<short> drawn, IReadOnlyList<int> held, int? added)
    {
        ArgumentNullException.ThrowIfNull(drawn);
        ArgumentNullException.ThrowIfNull(held);
        var cells = drawn.ToArray();
        foreach (var cell in added is { } more ? held.Append(more) : held)
        {
            cells[cell] = Wild;
        }

        return new TayDuFreeSpin(cells, added, Pays.Read(cells, Rows, Wild));
    }
}
