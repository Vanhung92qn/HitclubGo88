using static Games.Slots.SonTinhThuyTinh.SonTinhThuyTinhSymbols;

namespace Games.Slots.SonTinhThuyTinh;

/// <summary>
/// What Sơn Tinh Thuỷ Tinh's reels hold and how often (docs/cong/go88/THIET-KE-SLOT-SON-TINH-THUY-TINH.md). The client holds no
/// reel strip of its own — it draws whatever grid the server sends — so these are the server's to choose; they are chosen for a
/// return of 95 % with the jackpot (<c>SonTinhThuyTinhRtpTests</c>).
/// <para>
/// Reels 1, 3 and 5 draw every cell on its own, the Wild among them. Reels 2 and 4 carry the big Wild: either the whole reel is
/// Wild, or none of it is (T312/SlotTableMergeSymbol9000.js:13-32 draws a Wild of one reel and three rows from a "K" in the top
/// row of reel 2 or reel 4, and T543/SlotReelTransformSymbol9999b.js:16-29 blanks the cells under it, so a lone "K" there would
/// draw a tall Sơn Tinh over one cell and hide nothing). Free spins draw the same reels: <c>SYMBOL_NAME_LIST_FREE</c> is
/// <c>SYMBOL_NAME_LIST</c> byte for byte (T537/Config9999b.js:70-83).
/// </para>
/// </summary>
public static class SonTinhThuyTinhReels
{
    /// <summary>Reel 2 and reel 4, by index: the two the big Wild falls on.</summary>
    public static bool IsBigWildReel(int reel) => reel is 1 or 3;

    /// <summary>One cell of reel 1, 3 or 5: the whole bag, the Wild among them.</summary>
    public static readonly WeightedSymbols Side = new(
        (King, 20),
        (Elephant, 40),
        (Horse, 40),
        (Rooster, 60),
        (Tiger, 90),
        (Bear, 120),
        (Rice, 180),
        (Chung, 260),
        (Fish, 340),
        (Crab, 340),
        (Scatter, 52),
        (Bonus, 46),
        (Wild, 134));

    /// <summary>One cell of reel 2 or reel 4 that the big Wild did not take: the same bag without the Wild, which never lands there alone.</summary>
    public static readonly WeightedSymbols Middle = new(
        (King, 20),
        (Elephant, 40),
        (Horse, 40),
        (Rooster, 60),
        (Tiger, 90),
        (Bear, 120),
        (Rice, 180),
        (Chung, 260),
        (Fish, 340),
        (Crab, 340),
        (Scatter, 52),
        (Bonus, 46));

    /// <summary>The big Wild takes the whole of reel 2, and the whole of reel 4, once in twenty each, on its own.</summary>
    public const int BigWildIn = 20;

    /// <summary>
    /// The cells of a spin, by reel, row 0 at the top: <c>cells[(reel * Rows) + row]</c>. The same draw for a paid spin and a
    /// free spin.
    /// </summary>
    public static short[] Draw(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var cells = new short[Cells];
        for (var reel = 0; reel < Reels; reel++)
        {
            if (IsBigWildReel(reel) && random.NextBelow(BigWildIn) == 0)
            {
                Fill(cells, reel, Wild);
                continue;
            }

            var bag = IsBigWildReel(reel) ? Middle : Side;
            for (var row = 0; row < Rows; row++)
            {
                cells[(reel * Rows) + row] = bag.Draw(random);
            }
        }

        return cells;
    }

    /// <summary>
    /// An operator's spin that pops the jackpot: the big Wild on reels 2 and 4, a Wild on one row of reel 1 and of reel 5 at
    /// once, and a Wild anywhere on reel 3. Every one of the twenty lines takes the same row on reel 1 as on reel 5, and the
    /// nine (that row, the row of reel 3) pairs the lines take are all nine pairs there are, so such a grid always has a line
    /// of five Wilds (<see cref="SonTinhThuyTinhSpin.JackpotLineOf"/>).
    /// </summary>
    public static short[] DrawJackpot(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var cells = Draw(random);
        Fill(cells, 1, Wild);
        Fill(cells, 3, Wild);
        var edge = random.NextBelow(Rows);
        cells[(0 * Rows) + edge] = Wild;
        cells[(4 * Rows) + edge] = Wild;
        cells[(2 * Rows) + random.NextBelow(Rows)] = Wild;
        return cells;
    }

    /// <summary>An operator's spin that opens the free game: three Scatters, each on a reel of its own.</summary>
    public static short[] DrawFreeGame(IRandomSource random) => Drawn(random, Scatter, SonTinhThuyTinhSpin.ScattersForFreeGame);

    /// <summary>An operator's spin that opens the mini game: three Bonuses, each on a reel of its own.</summary>
    public static short[] DrawMiniGame(IRandomSource random) => Drawn(random, Bonus, SonTinhThuyTinhSpin.BonusesForMiniGame);

    /// <summary>
    /// A plain draw with <paramref name="count"/> of the symbol laid on it, each on a reel of its own and never on a reel the
    /// big Wild took whole — a Scatter inside a big Wild's reel would be drawn over by the tall Wild and seen by nobody. Two
    /// reels at most are the big Wild's, so three reels are always free for it.
    /// </summary>
    private static short[] Drawn(IRandomSource random, short symbol, int count)
    {
        ArgumentNullException.ThrowIfNull(random);
        var cells = Draw(random);
        var free = new List<int>(Reels);
        for (var reel = 0; reel < Reels; reel++)
        {
            if (!IsWhole(cells, reel, Wild))
            {
                free.Add(reel);
            }
        }

        if (free.Count < count)
        {
            throw new InvalidOperationException($"A grid with fewer than {count} reels the big Wild left free.");
        }

        for (var laid = 0; laid < count; laid++)
        {
            var at = random.NextBelow(free.Count);
            cells[(free[at] * Rows) + random.NextBelow(Rows)] = symbol;
            free.RemoveAt(at);
        }

        return cells;
    }

    /// <summary>The fifteen boxes of a mini game, shuffled: what each of them is worth in coins (Config9999b.js:87-95 TREASURE_VALUE).</summary>
    public static int[] DrawBoxes(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var boxes = SonTinhThuyTinhMiniGame.Values.ToArray();
        for (var at = boxes.Length - 1; at > 0; at--)
        {
            var swap = random.NextBelow(at + 1);
            (boxes[at], boxes[swap]) = (boxes[swap], boxes[at]);
        }

        return boxes;
    }

    private static void Fill(short[] cells, int reel, short symbol)
    {
        for (var row = 0; row < Rows; row++)
        {
            cells[(reel * Rows) + row] = symbol;
        }
    }

    private static bool IsWhole(short[] cells, int reel, short symbol)
    {
        for (var row = 0; row < Rows; row++)
        {
            if (cells[(reel * Rows) + row] != symbol)
            {
                return false;
            }
        }

        return true;
    }
}
