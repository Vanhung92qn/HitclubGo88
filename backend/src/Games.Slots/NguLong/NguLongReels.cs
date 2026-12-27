using static Games.Slots.NguLong.NguLongSymbols;

namespace Games.Slots.NguLong;

/// <summary>
/// What Ngũ Long's reels hold and how often (docs/cong/go88/THIET-KE-SLOT-NGU-LONG.md): the weights of the paying symbols, the
/// same on every reel, the chances of the Scatter and of the wild, and how often a reel carries the jackpot symbol. The rule
/// images give the pay table and the multipliers but say nothing of the odds, and the client holds no reel strip of its own
/// (SlotTablePaylineInfo9987.js renders only what the server sends), so these are the server's to choose; they are chosen for an
/// RTP of 95 % with the jackpot at every bet level (<c>NguLongRtpTests</c>).
/// </summary>
public static class NguLongReels
{
    /// <summary>
    /// The paying symbols' weights, the same on every reel: the top symbol is drawn about once in 24 cells, the lowest about once
    /// in six. Each step down the table is about 15 % likelier than the one above it.
    /// </summary>
    public static readonly WeightedSymbols Paying = new(
        (Phoenix, 100),
        (Kylin, 115),
        (Fish, 132),
        (Turtle, 152),
        (Envelope, 175),
        (CardA, 201),
        (CardK, 231),
        (CardQ, 266),
        (CardJ, 306),
        (Card10, 352),
        (Card9, 405));

    /// <summary>The chances below are in hundredths: a reel takes its Scatter or its wild so many times in a hundred.</summary>
    public const int PerHundred = 100;

    /// <summary>A Scatter lands on each reel of a paid spin 18 times in 100: three from reel 1 once in 171 spins, and the free game opens.</summary>
    public const int ScatterOf = 18;

    /// <summary>The wild lands on each of reels 2, 3 and 4 of a paid spin 11 times in 100 (Info_page3.png: those three reels only).</summary>
    public const int WildOf = 11;

    /// <summary>A Scatter lands on each reel of a free spin 12 times in 100: a free spin retriggers about once in 579.</summary>
    public const int FreeScatterOf = 12;

    /// <summary>The wild lands on each of reels 2, 3 and 4 of a free spin 10 times in 100.</summary>
    public const int FreeWildOf = 10;

    /// <summary>The jackpot symbol's chance below is in parts of ten thousand.</summary>
    public const int JackpotIn = 10_000;

    /// <summary>
    /// How often a reel carries the jackpot symbol, by bet level, in parts of ten thousand: the dearer the coin the likelier it is,
    /// which is what Info_page6.png promises ("tăng Giá Xu sẽ tăng tỉ lệ xuất hiện biểu tượng Jackpot"). The fifth power of it rises
    /// with the coin, so the Grand costs the house the same share of every level's stake.
    /// </summary>
    public static readonly IReadOnlyList<int> JackpotOf = [402, 637, 840, 1_160, 1_600];

    /// <summary>
    /// The multipliers a paid spin's wild may carry, with their weights in parts of ten thousand (Info_page3.png names the nine:
    /// x1, x2, x3, x5, x8, x10, x15, x30, x40). A spin draws one whatever its reels hold; it shows on the ways a wild took part
    /// in, and on no others, which is what the recorded paylines tag "K" and "NK". Mean: 2.535.
    /// </summary>
    public static readonly IReadOnlyList<(int Multiplier, int Weight)> Multipliers =
        [(1, 4_870), (2, 2_480), (3, 1_290), (5, 670), (8, 350), (10, 170), (15, 100), (30, 50), (40, 20)];

    /// <summary>The multiplier a paid spin's wild carries.</summary>
    public static int DrawMultiplier(IRandomSource random) => NguLongDragons.Pick(Multipliers, random);

    /// <summary>
    /// The cells of a paid spin: five reels of three, row 0 at the top. Each reel takes at most one Scatter and — on reels 2, 3 and
    /// 4 — at most one wild, on rows of their own; the rest of the reel is drawn from <see cref="Paying"/>.
    /// </summary>
    /// <param name="scatters">How many reels from reel 1 must each take a Scatter, whatever the draw says; 0 to leave it to the draw.</param>
    /// <param name="blank">Whether the reels must take no Scatter at all: a spin that is to open nothing.</param>
    public static short[] DrawPaid(IRandomSource random, int scatters = 0, bool blank = false)
    {
        ArgumentNullException.ThrowIfNull(random);
        return Draw(random, new short[Cells], Rows, [Rows, Rows, Rows, Rows, Rows], ScatterOf, WildOf, scatters, blank);
    }

    /// <summary>
    /// The cells of a free spin: the three middle reels show four rows, reels 1 and 5 three (<see cref="FreeReelRows"/>). The grid
    /// is kept as a rectangle of <see cref="FreeRows"/> rows, so the last cell of reel 1 and of reel 5 is left empty — the family's
    /// <c>Cc30SlotGrid.NoCell</c>, which no reading of the ways nor of the Scatter ever counts.
    /// </summary>
    /// <param name="scatters">How many reels from reel 1 must each take a Scatter, whatever the draw says; 0 to leave it to the draw.</param>
    public static short[] DrawFree(IRandomSource random, int scatters = 0)
    {
        ArgumentNullException.ThrowIfNull(random);
        return Draw(random, new short[FreeCells], FreeRows, FreeReelRows, FreeScatterOf, FreeWildOf, scatters, blank: false);
    }

    private static short[] Draw(
        IRandomSource random, short[] cells, int rows, IReadOnlyList<int> reelRows, int scatterOf, int wildOf, int scatters, bool blank)
    {
        for (var reel = 0; reel < Reels; reel++)
        {
            var shows = reelRows[reel];
            var scatter = -1;
            if (reel < scatters || (!blank && scatters == 0 && random.NextBelow(PerHundred) < scatterOf))
            {
                scatter = random.NextBelow(shows);
            }

            var wild = -1;
            if (WildReels.Contains(reel) && random.NextBelow(PerHundred) < wildOf)
            {
                wild = random.NextBelow(scatter < 0 ? shows : shows - 1);
                if (scatter >= 0 && wild >= scatter)
                {
                    wild++;
                }
            }

            for (var row = 0; row < shows; row++)
            {
                cells[(reel * rows) + row] = row == scatter ? Scatter : row == wild ? Wild : Paying.Draw(random);
            }
        }

        return cells;
    }

    /// <summary>
    /// Where the jackpot symbol landed, ascending: at most one a reel, on a paying cell of it — never on the Scatter nor on the
    /// wild, as the recorded frames show it (<c>fSubSym</c> [0, 3, 7, 11, 15], every one of them a paying cell). Five of them
    /// running from reel 1 pop the Grand, four the Major (Info_page6.png).
    /// </summary>
    /// <param name="cells">The grid by reel, <paramref name="rows"/> cells a reel.</param>
    /// <param name="reelRows">How many rows each reel shows.</param>
    /// <param name="betLevel">The bet level, which sets the chance (<see cref="JackpotOf"/>).</param>
    /// <param name="run">How many reels from reel 1 must each carry one, whatever the draw says; 0 to leave it to the draw.</param>
    public static int[] DrawJackpot(
        IReadOnlyList<short> cells, int rows, IReadOnlyList<int> reelRows, int betLevel, IRandomSource random, int run = 0)
    {
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentNullException.ThrowIfNull(reelRows);
        ArgumentNullException.ThrowIfNull(random);
        var chance = JackpotOf[betLevel - 1];
        var marks = new List<int>();
        for (var reel = 0; reel < Reels; reel++)
        {
            if (reel >= run && (run > 0 || random.NextBelow(JackpotIn) >= chance))
            {
                continue;
            }

            var paying = new List<int>();
            for (var row = 0; row < reelRows[reel]; row++)
            {
                if (Pays(cells[(reel * rows) + row]))
                {
                    paying.Add((reel * rows) + row);
                }
            }

            if (paying.Count == 0)
            {
                // Three rows take at most one Scatter and one wild, so a reel always has a paying cell to carry the mark. An
                // order that cannot be filled must stop the spin, never go out as a shorter run (CLAUDE.md rule 16).
                if (reel < run)
                {
                    throw new InvalidOperationException($"Reel {reel + 1} shows no paying cell to carry the jackpot symbol.");
                }

                continue;
            }

            marks.Add(paying[random.NextBelow(paying.Count)]);
        }

        return [.. marks];
    }
}
