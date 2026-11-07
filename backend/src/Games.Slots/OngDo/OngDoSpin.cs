using Games.Slots.Cc30;
using static Games.Slots.OngDo.OngDoSymbols;

namespace Games.Slots.OngDo;

/// <summary>A cell of the ribbon a Scatter took (docs/HOP-DONG-SLOT-CC30.md §18.4): the reel it lay over, and what it was.</summary>
public readonly record struct TakenCell(int Reel, BonusCell Cell);

/// <summary>
/// One spin of Ông Đồ, paid or free, and what it does (§18.2–§18.6; docs/THIET-KE-SLOT-CC30.md §16). The ribbon slides one cell, the
/// reels stop, the ways pay, and each Scatter on an open reel takes the ribbon's cell over that reel: a word pays its coins, a gold
/// opens free spins. The words taken in this one spin, and only those, gather a jackpot.
/// </summary>
/// <param name="Matrix">The fifteen cells by reel, row 0 at the top, as <c>mx</c>.</param>
/// <param name="Roll">The ribbon over the reels during this spin: the one before it, slid one cell (<c>bro</c>).</param>
/// <param name="Free">A free spin, every reel open; a paid spin opens reels 1, 3 and 5 only (IMG 2, "Khoá" over 2 and 4).</param>
/// <param name="Wins">The ways won (<c>pl</c>), in the pay table's order.</param>
/// <param name="Taken">The ribbon's cells the Scatters took, by reel: one at the most a reel, however many Scatters it shows.</param>
/// <param name="Jackpot">The jackpot the words taken gather; null for none.</param>
public sealed record OngDoSpin(IReadOnlyList<short> Matrix, BonusRoll Roll, bool Free, IReadOnlyList<WayWin> Wins, IReadOnlyList<TakenCell> Taken, JackpotTier? Jackpot)
{
    /// <summary>The free spins a gold opens on a paid spin (IMG 2; TutorialData9932.json session 2: one gold, <c>fg</c> 10).</summary>
    public const int FreeSpinsPerGold = 10;

    /// <summary>The free spins a gold adds in the free game (IMG 2: "+2").</summary>
    public const int MoreSpinsPerGold = 2;

    /// <summary>What the ways pay, in coins.</summary>
    public long WayCoins => Wins.Sum(win => win.Coins);

    /// <summary>What the words taken pay, in coins (<c>ma</c> summed, ÷ coin).</summary>
    public long CellCoins => Taken.Sum(taken => (long)taken.Cell.Credit);

    /// <summary>What the spin pays, in coins, without a jackpot (<c>wa</c> ÷ coin).</summary>
    public long WonCoins => WayCoins + CellCoins;

    /// <summary>The golds taken.</summary>
    public int Golds => Taken.Count(taken => taken.Cell.IsGold);

    /// <summary>The free spins the golds open (paid: 10 each, <c>fg</c>) or add (free: 2 each) — each gold for itself (OD4).</summary>
    public int FreeSpinsWon => Golds * (Free ? MoreSpinsPerGold : FreeSpinsPerGold);

    /// <summary>Pays nothing and takes nothing: what an auto-lose or an operator's "nothing" draws until.</summary>
    public bool IsBlank => Wins.Count == 0 && Taken.Count == 0;

    /// <summary>What the cell taken over a reel pays, in coins (<c>ma</c> ÷ coin, reel by reel): 0 for none taken, or a gold.</summary>
    public long CoinsOver(int reel) => Taken.Where(taken => taken.Reel == reel).Sum(taken => (long)taken.Cell.Credit);

    /// <summary>Whether a Scatter on this reel takes the cell over it: on a paid spin the cells over reels 2 and 4 are locked.</summary>
    public static bool IsOpen(int reel, bool free) => free || reel is 1 or 3 or 5;

    /// <summary>
    /// What these cells do under this ribbon. Pure: the same arguments always read the same. A reel takes its cell once, however many
    /// Scatters it shows; a locked reel takes nothing, whatever it shows.
    /// </summary>
    public static OngDoSpin Read(IReadOnlyList<short> matrix, BonusRoll roll, bool free)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(roll);
        var cells = matrix.ToArray();
        if (cells.Length != 15)
        {
            throw new ArgumentException("Five reels of three.", nameof(matrix));
        }

        var taken = new List<TakenCell>();
        for (var reel = 1; reel <= 5; reel++)
        {
            if (IsOpen(reel, free) && Shows(cells, reel, Scatter))
            {
                taken.Add(new TakenCell(reel, roll.Over(reel)));
            }
        }

        var jackpot = Glyphs.JackpotOf(taken.Where(cell => !cell.Cell.IsGold).Select(cell => cell.Cell.Glyph));
        return new OngDoSpin(cells, roll, free, Pays.Read(cells, 3, Wild), taken, jackpot);
    }

    /// <summary>A spin as drawn: the cell entering the ribbon (<see cref="DrawEntering"/>), then the cells (<see cref="DrawCells"/>).</summary>
    public static OngDoSpin Draw(BonusRoll before, bool free, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(before);
        var roll = before.Slide(DrawEntering(free, random));
        return Read(DrawCells(free, null, random), roll, free);
    }

    /// <summary>Draws the cells until the spin pays nothing and takes nothing, under the ribbon already slid: an auto-lose's spin.</summary>
    public static OngDoSpin DrawBlank(BonusRoll roll, bool free, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(roll);
        for (var draw = 0; draw < SpinChooser.LosingDraws; draw++)
        {
            var spin = Read(DrawCells(free, null, random), roll, free);
            if (spin.IsBlank)
            {
                return spin;
            }
        }

        throw new InvalidOperationException($"No spin that pays nothing in {SpinChooser.LosingDraws} draws.");
    }

    /// <summary>A cell entering a ribbon: its glyph, then a word's coins from the paid or the free table (OD2).</summary>
    public static BonusCell DrawEntering(bool free, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var glyph = (Glyph)OngDoOdds.EnteringGlyphs.Draw(random);
        return Glyphs.IsGold(glyph)
            ? BonusCell.Gold(glyph)
            : BonusCell.Word(glyph, (free ? OngDoOdds.FreeCredits : OngDoOdds.NormalCredits).Draw(random));
    }

    /// <summary>A fresh ribbon: seven cells entering one after another, from the paid or the free tables (OD5; the free game's, §18.5).</summary>
    public static BonusRoll DrawRoll(bool free, IRandomSource random)
    {
        var cells = new BonusCell[BonusRoll.Length];
        for (var at = 0; at < cells.Length; at++)
        {
            cells[at] = DrawEntering(free, random);
        }

        return new BonusRoll(cells);
    }

    /// <summary>
    /// The fifteen cells of a spin, reel by reel (OD3): the reel's three cells from its table, then, on a reel a Scatter may land on,
    /// its chance and, if it lands, its row — one Scatter at the most a reel. A reel of <paramref name="forced"/> takes a Scatter for
    /// sure (an operator's): its row is drawn, never its chance.
    /// </summary>
    public static short[] DrawCells(bool free, IReadOnlyCollection<int>? forced, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var cells = new short[15];
        for (var reel = 1; reel <= 5; reel++)
        {
            var table = OngDoOdds.CellsOf(reel);
            for (var row = 0; row < 3; row++)
            {
                cells[((reel - 1) * 3) + row] = table.Draw(random);
            }

            bool lands;
            if (forced is not null && forced.Contains(reel))
            {
                lands = IsOpen(reel, free) ? true : throw new ArgumentException($"Reel {reel} is locked on a paid spin.", nameof(forced));
            }
            else
            {
                var chance = OngDoOdds.ScatterPpm(reel, free);
                lands = chance > 0 && random.NextBelow(OngDoOdds.ChanceScale) < chance;
            }

            if (lands)
            {
                cells[((reel - 1) * 3) + random.NextBelow(3)] = Scatter;
            }
        }

        return cells;
    }

    /// <summary>Whether a reel, 1 to 5, shows the symbol.</summary>
    public static bool Shows(IReadOnlyList<short> cells, int reel, short symbol)
    {
        ArgumentNullException.ThrowIfNull(cells);
        for (var row = 0; row < 3; row++)
        {
            if (cells[((reel - 1) * 3) + row] == symbol)
            {
                return true;
            }
        }

        return false;
    }
}
