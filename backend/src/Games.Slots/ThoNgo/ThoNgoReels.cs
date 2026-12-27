using static Games.Slots.ThoNgo.ThoNgoSymbols;

namespace Games.Slots.ThoNgo;

/// <summary>
/// What Thỏ Ngố's reels hold and how often (docs/cong/go88/THIET-KE-SLOT-THO-NGO.md): the weights of the eight paying symbols,
/// the chance of a Scatter on each reel of a paid spin, how many mooncakes the rabbit throws and which, and how often a gift
/// box appears under a reel of the paid game. The client holds no reel strip of its own — it draws whatever grid the server
/// sends — so these are the server's to choose; they are chosen for a return of 94.5–95.5 % with the jackpot
/// (<c>ThoNgoRtpTests</c>).
/// </summary>
public static class ThoNgoReels
{
    /// <summary>
    /// The paying symbols' weights, the same on every reel and on every cell: the cheapest is drawn about once in four cells,
    /// the lion dance head about once in 29.
    /// </summary>
    public static readonly WeightedSymbols Paying = new(
        (Lion, 5),
        (Lantern, 7),
        (Drum, 10),
        (Teapot, 14),
        (Ace, 19),
        (King, 24),
        (Queen, 30),
        (Jack, 36));

    /// <summary>
    /// Which mooncake the rabbit throws, out of four hundred: the plain Bánh Tuyết 45.75 % of the time, Khoai Môn 22 %, Thập
    /// Cẩm 18 % and Matcha 14.25 %. Of the three that do something, Khoai Môn (which buys the box an extra spin on the grid,
    /// and the WILD column an extra spin standing) is the cheapest to give away, and Matcha the dearest: it is ×2 on every
    /// line it touches and +1 on the multiplier of every WILD column it helps fill, so the whole return turns on it: ONE
    /// point of Matcha is 1.6 points of return, measured on one and the same draw (13 % → 93.6 %, 14 % → 95.2 % over a
    /// million spins). It is the only knob the 95 % was tuned on; 59 in 400 measures 95.09 % over ten million spins.
    /// </summary>
    public static readonly WeightedSymbols CakeKinds = new(
        (Mixed, 72),
        (Taro, 88),
        (Matcha, 59),
        (Snow, 181));

    /// <summary>The Scatter lands on each of the five reels of a paid spin once in sixteen; three of them open the free game.</summary>
    public const int ScatterOf = 1;

    public const int ScatterIn = 16;

    /// <summary>
    /// How many mooncakes a PAID spin throws, by weight over <see cref="ThrowIn"/>: nought to six, as Info_1.png allows
    /// ("tối đa 6 Bánh Trung Thu"). About one spin in two throws nothing, and the mean is a touch over half a cake.
    /// </summary>
    public static readonly IReadOnlyList<int> ThrowPaid = [620, 270, 80, 20, 7, 2, 1];

    /// <summary>
    /// How many a FREE spin throws: the same nought to six, weighted higher all the way up, so the rabbit both throws more
    /// often and throws more of them at once (Info_3.png, "cơ hội ném Bánh Trung Thu cao hơn và có thể ném nhiều hơn").
    /// </summary>
    public static readonly IReadOnlyList<int> ThrowFree = [480, 340, 120, 40, 13, 5, 2];

    /// <summary>What the weights of <see cref="ThrowPaid"/> and <see cref="ThrowFree"/> are out of.</summary>
    public const int ThrowIn = 1_000;

    /// <summary>A gift box appears under a reel of a paid spin that has none, and no WILD column, once in four (Info_2.png).</summary>
    public const int BoxOf = 1;

    public const int BoxIn = 4;

    /// <summary>Every cell a paying symbol: what a spin starts from, before the Scatters, the columns and the mooncakes.</summary>
    public static short[] DrawPaying(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var cells = new short[Cells];
        for (var at = 0; at < Cells; at++)
        {
            cells[at] = Paying.Draw(random);
        }

        return cells;
    }

    /// <summary>
    /// Where the Scatters of a paid spin land, ascending: one reel may hold one, on a row of its own, and a reel a WILD column
    /// covers holds none. The free game never draws any (Info_3.png, "SCATTER không xuất hiện lại trong Free Game").
    /// </summary>
    /// <param name="covered">Whether a reel is covered by a WILD column.</param>
    /// <param name="all">Whether every reel that can take one must: an operator's order for the free game.</param>
    /// <param name="none">Whether none may land at all: an auto-lose, and an operator's order for a spin that does nothing.</param>
    public static int[] DrawScatters(IRandomSource random, Func<int, bool> covered, bool all = false, bool none = false)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(covered);
        if (all && none)
        {
            throw new ArgumentException("A spin draws every Scatter it can, or none; not both.", nameof(all));
        }

        var cells = new List<int>();
        for (var reel = 0; reel < Reels; reel++)
        {
            if (covered(reel) || none || !(all || random.NextBelow(ScatterIn) < ScatterOf))
            {
                continue;
            }

            cells.Add(CellAt(reel, random.NextBelow(Rows)));
        }

        return [.. cells];
    }

    /// <summary>How many mooncakes this spin throws.</summary>
    public static int DrawThrow(IRandomSource random, bool free)
    {
        ArgumentNullException.ThrowIfNull(random);
        var weights = free ? ThrowFree : ThrowPaid;
        var drawn = random.NextBelow(ThrowIn);
        for (var count = 0; count < weights.Count; count++)
        {
            if (drawn < weights[count])
            {
                return count;
            }

            drawn -= weights[count];
        }

        throw new InvalidOperationException($"The weights of how many mooncakes a spin throws must add up to {ThrowIn}.");
    }

    /// <summary>
    /// Where the rabbit's mooncakes land and which they are, cell ascending: <paramref name="count"/> cells drawn without
    /// replacement from the ones free to take one — not a Scatter, not a cell a Khoai Môn of the spin before holds, and no cell
    /// of a reel a WILD column covers. Fewer than asked when the grid has fewer cells to spare.
    /// </summary>
    /// <param name="taken">The cells nothing may be thrown on.</param>
    /// <param name="covered">Whether a reel is covered by a WILD column.</param>
    /// <param name="onlyReel">The one reel the mooncakes must land on; −1 for the whole grid. An operator's jackpot order fills the Lucky Box this way.</param>
    public static ThoNgoCake[] DrawCakes(IRandomSource random, int count, Func<int, bool> taken, Func<int, bool> covered, int onlyReel = -1)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(taken);
        ArgumentNullException.ThrowIfNull(covered);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        var free = new List<int>();
        for (var cell = 0; cell < Cells; cell++)
        {
            if (!taken(cell) && !covered(ReelOf(cell)) && (onlyReel < 0 || ReelOf(cell) == onlyReel))
            {
                free.Add(cell);
            }
        }

        var cells = new List<int>();
        for (var thrown = 0; thrown < count && free.Count > 0; thrown++)
        {
            var pick = random.NextBelow(free.Count);
            cells.Add(free[pick]);
            free.RemoveAt(pick);
        }

        cells.Sort();
        return [.. cells.Select(cell => new ThoNgoCake(cell, CakeKinds.Draw(random), Carried: false))];
    }

    /// <summary>
    /// The reels a new, empty gift box appears under on a paid spin, ascending: one in four of the reels that have neither a
    /// box nor a WILD column. A free round never draws any — it always has all five (Info_3.png).
    /// </summary>
    public static int[] DrawBoxes(IRandomSource random, Func<int, bool> has, Func<int, bool> covered)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(has);
        ArgumentNullException.ThrowIfNull(covered);
        var reels = new List<int>();
        for (var reel = 0; reel < Reels; reel++)
        {
            if (!has(reel) && !covered(reel) && random.NextBelow(BoxIn) < BoxOf)
            {
                reels.Add(reel);
            }
        }

        return [.. reels];
    }
}
