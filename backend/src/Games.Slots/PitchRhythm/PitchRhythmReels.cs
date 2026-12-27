using static Games.Slots.PitchRhythm.PitchRhythmSymbols;

namespace Games.Slots.PitchRhythm;

/// <summary>
/// What Nhịp Điệu Sân Cỏ's reels hold and how often (docs/cong/go88/THIET-KE-SLOT-NHIP-DIEU-SAN-CO.md): the weights of the ten
/// paying symbols, the same on every reel, and the chances of the two symbols that are not drawn from them — a Mascot Wild on
/// its own reel, and the Scatter on each of reels 2 and 4. The client holds no reel strip of its own (it draws whatever grid the
/// server sends), so these are the server's to choose; they are chosen for a return of 94–96 % with the jackpot
/// (<c>PitchRhythmRtpTests</c>).
/// </summary>
public static class PitchRhythmReels
{
    /// <summary>
    /// The paying symbols' weights, the same on every reel and on every cell: the cheapest is drawn about once in 5.4 cells, the
    /// top one about once in 41.
    /// </summary>
    public static readonly WeightedSymbols Paying = new(
        (Shirt, 5),
        (Gloves, 7),
        (Boots, 10),
        (Card, 14),
        (Bottle, 18),
        (Whistle, 23),
        (Flag, 26),
        (Nine, 31),
        (Jack, 34),
        (Queen, 38));

    /// <summary>A Mascot Wild fills its reel of a paid spin 154 times in 1,000 — the one number the whole return was tuned on.</summary>
    public const int MascotOf = 154;

    public const int MascotIn = 1_000;

    /// <summary>The Scatter lands on each of reels 2 and 4 of a paid spin once in ten; two of them open the free spins.</summary>
    public const int ScatterOf = 1;

    public const int ScatterIn = 10;

    /// <summary>A Mascot Wild fills its reel of a free spin 3 times in 10: the free round is where the Mascots climb.</summary>
    public const int MascotFreeOf = 3;

    public const int MascotFreeIn = 10;

    /// <summary>The Scatter lands on each of reels 2 and 4 of a free spin 7 times in 50; two of them add two free spins.</summary>
    public const int ScatterFreeOf = 7;

    public const int ScatterFreeIn = 50;

    /// <summary>
    /// The cells of a spin, by reel, row 0 at the top: every cell a paying symbol, then each Mascot Wild filling its own reel
    /// when its draw falls that way, then at most one Scatter on each of reels 2 and 4. A Mascot Wild's reel never takes a
    /// Scatter, and a Scatter reel never takes a Mascot Wild, so the two never meet on one reel.
    /// </summary>
    /// <param name="free">Whether this is a free spin, which draws its Mascots and Scatters at their own rates.</param>
    /// <param name="mascots">Whether every Mascot Wild lands, whatever the draw says: an operator's order.</param>
    /// <param name="scatters">Whether both Scatters land, whatever the draw says.</param>
    /// <param name="blank">Whether no Mascot Wild and no Scatter may land at all: a draw that must leave the reels paying symbols.</param>
    public static short[] Draw(IRandomSource random, bool free = false, bool mascots = false, bool scatters = false, bool blank = false)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (blank && (mascots || scatters))
        {
            throw new ArgumentException("A blank draw takes no Mascot Wild and no Scatter.", nameof(blank));
        }

        var cells = new short[Cells];
        for (var at = 0; at < Cells; at++)
        {
            cells[at] = Paying.Draw(random);
        }

        var mascotOf = free ? MascotFreeOf : MascotOf;
        var mascotIn = free ? MascotFreeIn : MascotIn;
        foreach (var (mascot, reel) in Mascots)
        {
            if (blank || !(mascots || random.NextBelow(mascotIn) < mascotOf))
            {
                continue;
            }

            for (var row = 0; row < Rows; row++)
            {
                cells[(reel * Rows) + row] = mascot;
            }
        }

        var scatterOf = free ? ScatterFreeOf : ScatterOf;
        var scatterIn = free ? ScatterFreeIn : ScatterIn;
        foreach (var reel in ScatterReels)
        {
            if (!blank && (scatters || random.NextBelow(scatterIn) < scatterOf))
            {
                cells[(reel * Rows) + random.NextBelow(Rows)] = Scatter;
            }
        }

        return cells;
    }

    /// <summary>
    /// Where Clutch's sub wilds land, ascending: <paramref name="count"/> cells of the grid drawn without replacement, never on a
    /// Mascot Wild's reel and never on a Scatter (the recorded frames place them on nothing else). Fewer than asked when the grid
    /// has fewer cells to spare.
    /// </summary>
    public static int[] DrawSubWilds(IReadOnlyList<short> cells, int count, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentNullException.ThrowIfNull(random);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        var free = new List<int>();
        for (var at = 0; at < cells.Count; at++)
        {
            if (!IsWild(cells[at]) && cells[at] != Scatter)
            {
                free.Add(at);
            }
        }

        var taken = new List<int>();
        for (var made = 0; made < count && free.Count > 0; made++)
        {
            var pick = random.NextBelow(free.Count);
            taken.Add(free[pick]);
            free.RemoveAt(pick);
        }

        taken.Sort();
        return [.. taken];
    }

    /// <summary>
    /// The Mascot Wild a full scatter bar gives (Info_3.png, "1 Mascot Wild và 1 Scatter"): one of those the spin did not draw,
    /// evenly among them, filling its reel. Null when all three are already there and the bar has nothing to add.
    /// </summary>
    public static short? DrawGift(IReadOnlyList<short> cells, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentNullException.ThrowIfNull(random);
        var absent = Mascots.Where(entry => cells[entry.Reel * Rows] != entry.Mascot).ToArray();
        return absent.Length == 0 ? null : absent[random.NextBelow(absent.Length)].Mascot;
    }

    /// <summary>The cells with a Mascot Wild filling its whole reel.</summary>
    public static short[] Fill(IReadOnlyList<short> cells, short mascot)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var reel = ReelOf(mascot);
        if (reel < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(mascot), mascot, "Not a Mascot Wild of Nhịp Điệu Sân Cỏ.");
        }

        var filled = cells.ToArray();
        for (var row = 0; row < Rows; row++)
        {
            filled[(reel * Rows) + row] = mascot;
        }

        return filled;
    }
}
