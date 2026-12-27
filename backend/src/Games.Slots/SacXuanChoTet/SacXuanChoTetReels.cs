using Games.Slots.Cc30;
using static Games.Slots.SacXuanChoTet.SacXuanChoTetSymbols;

namespace Games.Slots.SacXuanChoTet;

/// <summary>
/// What Sắc Xuân Chợ Tết's reels hold and how often (docs/cong/go88/THIET-KE-SLOT-SAC-XUAN-CHO-TET.md §4). The client holds
/// no reel strip of its own — SlotGameWriter9906.js draws the grid the server sends and nothing else — so every weight here
/// is the server's to choose, and they are chosen for a return of 95 % with the jackpot at every bet level
/// (<c>SacXuanChoTetRtpTests</c>).
///
/// A cell is drawn on its own, not off a strip: that is the family's way (Hắc Thoại Ngộ Không, Ngũ Long), and it is the only
/// one open here, because the recorded session is a single free game of seventeen steps and says nothing about a strip.
/// </summary>
public static class SacXuanChoTetReels
{
    /// <summary>
    /// The ten paying symbols' weights, the same on every reel. They fall in the five pairs of the pay table and in its order:
    /// the envelope and the pouch, which pay 30 coins over six reels and raise the multipliers besides, are the rarest, and the
    /// J and the Q, which pay 10, the commonest.
    ///
    /// 576 ways is what the diamond [2, 3, 4, 4, 3, 2] holds at its widest, and the game reads them from BOTH ends, so a
    /// symbol a shade too common runs the return away: the scale below is the one that settles it at 95 %
    /// (<c>SacXuanChoTetRtpTests</c>). The recorded session's 17 boards hold 306 cells, too few to census a ten-symbol table
    /// to anything — 306 cells put the standard deviation of a one-in-ten share at 0.017 — but what they do hold is flat, with
    /// no symbol above 46 and none below 11, and the scale keeps that shape.
    /// </summary>
    public static readonly WeightedSymbols Paying = new(
        (Envelope, 37),
        (Pouch, 37),
        (BanhTet, 39),
        (BanhChung, 39),
        (Tangerine, 51),
        (Chrysanthemum, 51),
        (Eight, 56),
        (Nine, 56),
        (Jack, 62),
        (Queen, 62));

    /// <summary>The whole a chance below is a part of: parts of ten thousand, as every rate of the family is told.</summary>
    public const int Whole = PayRates.Scale;

    /// <summary>
    /// A cell of reels 2 to 5 is the wild 103 times in ten thousand (Info_4.png keeps it off reels 1 and 6). The wild is what
    /// carries a run over a reel the symbol missed, and the only dial that lengthens runs without making any symbol commoner.
    /// </summary>
    public const int WildOf = 103;

    /// <summary>A reel of a paid spin takes a Scatter 731 times in ten thousand, at most one a reel: three over the six open the free game.</summary>
    public const int ScatterOf = 731;

    /// <summary>
    /// A reel of a FREE spin takes a Scatter 100 times in ten thousand: each one adds a spin (Info_2.png), so this is what makes
    /// the free game run longer than the ten it opens with.
    /// </summary>
    public const int FreeScatterOf = 100;

    /// <summary>
    /// A reel of a free spin takes a jackpot symbol 210 times in ten thousand, at most one a reel, and only in the free game
    /// (Config9906.js:70-77, where "JP" is in the free list alone): three over the six pop the GRAND.
    /// </summary>
    public const int JackpotOf = 210;

    /// <summary>
    /// The cells of a paid spin: the rectangle six by four with <see cref="Cc30SlotGrid.NoCell"/> at the foot of reels 1, 2, 5
    /// and 6, every cell a paying symbol or — on reels 2 to 5 — the wild, and at most one Scatter a reel.
    /// </summary>
    /// <param name="scatters">How many reels from reel 1 must each take a Scatter, whatever the draw says; 0 to leave it to the draw.</param>
    /// <param name="blank">Whether the reels must take no Scatter at all: a spin that is to open nothing.</param>
    public static short[] DrawPaid(IRandomSource random, int scatters = 0, bool blank = false)
    {
        ArgumentNullException.ThrowIfNull(random);
        return Draw(random, scatters, 0, blank ? 0 : ScatterOf, 0);
    }

    /// <summary>
    /// The cells of a free spin: as a paid spin's, but the Scatter comes at the free game's own rate and the jackpot symbol
    /// may come too.
    /// </summary>
    /// <param name="jackpots">How many reels from reel 1 must each take a jackpot symbol, whatever the draw says; 0 to leave it to the draw.</param>
    /// <param name="scatters">How many reels from reel 1 must each take a Scatter, whatever the draw says; 0 to leave it to the draw.</param>
    public static short[] DrawFree(IRandomSource random, int jackpots = 0, int scatters = 0)
    {
        ArgumentNullException.ThrowIfNull(random);
        return Draw(random, scatters, jackpots, FreeScatterOf, JackpotOf);
    }

    /// <summary>
    /// The cells that fall into a grid where a win took these ones away: what stood above a cell that went drops into it, and
    /// new symbols fall in at the top of the reel.
    ///
    /// 🔴 Nothing new that falls is a Scatter or a jackpot symbol. The recording says nothing either way — not one of its six
    /// respins drew either — and the choice is the careful one: a cascade cannot open a second free game inside the one it is
    /// running in, and it cannot pop the jackpot on a board the player never spun for
    /// (docs/cong/go88/THIET-KE-SLOT-SAC-XUAN-CHO-TET.md §5).
    /// </summary>
    /// <param name="cells">The rectangle as it stands; it is not changed.</param>
    /// <param name="destroyed">The cells that go, each a cell the grid really has.</param>
    public static short[] Cascade(IReadOnlyList<short> cells, IReadOnlyCollection<int> destroyed, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentNullException.ThrowIfNull(destroyed);
        ArgumentNullException.ThrowIfNull(random);
        if (cells.Count != SacXuanChoTetSymbols.Cells)
        {
            throw new ArgumentException("Six reels of four.", nameof(cells));
        }

        var gone = new HashSet<int>(destroyed);
        var fallen = new short[SacXuanChoTetSymbols.Cells];
        for (var reel = 0; reel < Reels; reel++)
        {
            var row = Heights[reel] - 1;
            for (var from = Heights[reel] - 1; from >= 0; from--)
            {
                var at = (reel * Rows) + from;
                if (!gone.Contains(at))
                {
                    fallen[(reel * Rows) + row] = cells[at];
                    row--;
                }
            }

            while (row >= 0)
            {
                fallen[(reel * Rows) + row] = Cell(random, reel);
                row--;
            }
        }

        return fallen;
    }

    // Every reel filled with paying symbols and the wild, then at most one special a reel laid over a cell of it.
    private static short[] Draw(IRandomSource random, int scatters, int jackpots, int scatterOf, int jackpotOf)
    {
        var cells = new short[SacXuanChoTetSymbols.Cells];
        for (var reel = 0; reel < Reels; reel++)
        {
            for (var row = 0; row < Heights[reel]; row++)
            {
                cells[(reel * Rows) + row] = Cell(random, reel);
            }

            short special = 0;
            if (reel < scatters)
            {
                special = Scatter;
            }
            else if (reel < jackpots)
            {
                special = Jackpot;
            }
            else if (jackpotOf > 0 && random.NextBelow(Whole) < jackpotOf)
            {
                special = Jackpot;
            }
            else if (scatterOf > 0 && random.NextBelow(Whole) < scatterOf)
            {
                special = Scatter;
            }

            if (special != 0)
            {
                cells[(reel * Rows) + random.NextBelow(Heights[reel])] = special;
            }
        }

        return cells;
    }

    private static short Cell(IRandomSource random, int reel) =>
        TakesWild(reel) && random.NextBelow(Whole) < WildOf ? Wild : Paying.Draw(random);
}
