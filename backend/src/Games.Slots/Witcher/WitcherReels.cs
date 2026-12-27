using static Games.Slots.Witcher.WitcherSymbols;

namespace Games.Slots.Witcher;

/// <summary>
/// What the Witcher's reels hold and how often (docs/cong/go88/THIET-KE-SLOT-WITCHER.md): the weights of the paying symbols,
/// the same on every reel, and the chances of the three symbols that are not drawn from them — Geralt's wild, the Scatter and
/// the twin swords. The client holds no reel strip of its own (SlotTablePaylineInfo9985.js:9-28 only renders what the server
/// sends), so these are the server's to choose; they are chosen for an RTP of 94–96 % with the jackpot
/// (<c>WitcherRtpTests</c>).
/// </summary>
public static class WitcherReels
{
    /// <summary>
    /// The paying symbols' weights, the same on every reel: the lowest symbol is drawn about once in 3.6 cells, the top one
    /// about once in 118.
    /// </summary>
    public static readonly WeightedSymbols Paying = new(
        (Ciri, 3),
        (Renfri, 4),
        (Sabrina, 6),
        (Jaskier, 8),
        (Gem, 14),
        (Pouch, 20),
        (Scroll, 28),
        (Book, 40),
        (Wolf, 56),
        (Claw, 76),
        (Caltrop, 100));

    /// <summary>Geralt fills reel 1 of a paid spin once in eight spins.</summary>
    public const int GeraltIn = 8;

    /// <summary>A Scatter lands on each of reels 2, 3 and 4 of a paid spin 7 times in 50: all three, and the free game opens.</summary>
    public const int ScatterOf = 7;

    public const int ScatterIn = 50;

    /// <summary>
    /// The twin swords land on a reel of a paid spin once in twelve, on one of its paying cells — never on the Scatter nor on
    /// Geralt (Info_4.png: "xuất hiện cùng lúc với các biểu tượng thường"). On all five reels, the jackpot pops.
    /// </summary>
    public const int SwordsIn = 12;

    /// <summary>The wild of Triss and Yennefer lands on a cell of reels 1 and 5 of a free spin 7 times in 50.</summary>
    public const int MagicOf = 7;

    public const int MagicIn = 50;

    /// <summary>
    /// The cells of a paid spin, by reel, row 0 at the top. Drawn reel by reel: reel 1 is Geralt's whole when it falls his way,
    /// else three of the paying symbols; reels 2, 3 and 4 draw their Scatter's row first, if any; reel 5 is three paying symbols.
    /// </summary>
    /// <param name="geralt">Whether Geralt may fill reel 1: false for a draw that must leave the reel paying symbols.</param>
    /// <param name="scatters">Whether reels 2, 3 and 4 each take a Scatter, whatever the draw says.</param>
    public static short[] DrawPaid(IRandomSource random, bool geralt = true, bool scatters = false)
    {
        ArgumentNullException.ThrowIfNull(random);
        var cells = new short[Cells];
        var fills = geralt && random.NextBelow(GeraltIn) == 0;
        for (var row = 0; row < Rows; row++)
        {
            cells[row] = fills ? Geralt : Paying.Draw(random);
        }

        for (var reel = 1; reel <= 3; reel++)
        {
            var scatter = scatters || random.NextBelow(ScatterIn) < ScatterOf ? random.NextBelow(Rows) : -1;
            for (var row = 0; row < Rows; row++)
            {
                cells[(reel * Rows) + row] = row == scatter ? Scatter : Paying.Draw(random);
            }
        }

        for (var row = 0; row < Rows; row++)
        {
            cells[(4 * Rows) + row] = Paying.Draw(random);
        }

        return cells;
    }

    /// <summary>
    /// The cells of a free spin, by reel: reels 1 and 5 draw the wild of Triss and Yennefer cell by cell, reel 3 is Geralt's
    /// whole, reels 2 and 4 are paying symbols. No Scatter: the free game does not open another (TDATA, where no free spin of
    /// the recorded round shows one).
    /// </summary>
    public static short[] DrawFree(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var cells = new short[Cells];
        for (var reel = 0; reel < Reels; reel++)
        {
            for (var row = 0; row < Rows; row++)
            {
                cells[(reel * Rows) + row] = reel switch
                {
                    0 or 4 => random.NextBelow(MagicIn) < MagicOf ? Magic : Paying.Draw(random),
                    2 => Geralt,
                    _ => Paying.Draw(random),
                };
            }
        }

        return cells;
    }

    /// <summary>
    /// Where the twin swords land on a paid spin's cells, ascending: at most one a reel, on a paying cell of it. A reel Geralt
    /// fills takes none, so a spin he fills never pops the jackpot.
    /// </summary>
    /// <param name="all">Whether every reel that can take one does, whatever the draw says: an operator's jackpot.</param>
    public static int[] DrawSwords(IReadOnlyList<short> cells, IRandomSource random, bool all = false)
    {
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentNullException.ThrowIfNull(random);
        var swords = new List<int>();
        for (var reel = 0; reel < Reels; reel++)
        {
            if (!all && random.NextBelow(SwordsIn) != 0)
            {
                continue;
            }

            var paying = new List<int>();
            for (var row = 0; row < Rows; row++)
            {
                if (Pays(cells[(reel * Rows) + row]))
                {
                    paying.Add((reel * Rows) + row);
                }
            }

            if (paying.Count > 0)
            {
                swords.Add(paying[random.NextBelow(paying.Count)]);
            }
        }

        return [.. swords];
    }
}
