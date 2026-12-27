using static Games.Slots.Cleopatra.CleopatraSymbols;

namespace Games.Slots.Cleopatra;

/// <summary>
/// What Bí Mật Cleopatra's reels hold and how often (docs/cong/go88/THIET-KE-SLOT-BI-MAT-CLEOPATRA.md): the weights of the ten
/// paying symbols, the same on every reel, and the chances of the three that are not drawn from them — the Scatter, the scarab
/// and the free game's wild. The client holds no reel strip of its own (T511/Config9988.js:60-73 lists only which symbols a
/// reel may show, for the sprites it preloads), so these are the server's to choose; they are chosen for an RTP of 95 % with the
/// jackpot (<c>CleopatraRtpTests</c>).
/// </summary>
public static class CleopatraReels
{
    /// <summary>
    /// The paying symbols' weights, the same on every reel: the lowest symbol is drawn about once in 3.7 cells, the top one
    /// about once in 78.
    /// </summary>
    public static readonly WeightedSymbols Paying = new(
        (Pharaoh, 4),
        (Horus, 6),
        (Anubis, 9),
        (Pyramid, 12),
        (Ankh, 16),
        (AceCard, 22),
        (KingCard, 30),
        (QueenCard, 40),
        (JackCard, 54),
        (TenCard, 84));

    /// <summary>
    /// A Scatter lands on a paid spin's reel 2, 3 or 4 — never on reel 1 or 5 (T511/Config9988.js:61-65, where only the middle
    /// three lists hold "A") — 17 times in 100, at most one a reel. All three, and the free game opens: once in about 203 spins.
    /// </summary>
    public const int ScatterOf = 17;

    public const int ScatterIn = 100;

    /// <summary>The reels a Scatter may land on, 0-based.</summary>
    public const int FirstScatterReel = 1;

    public const int LastScatterReel = 3;

    /// <summary>
    /// A scarab lands on a cell of a paid spin 6 times in 100, on any of the five reels (T511/Config9988.js:61-65, where every
    /// list holds "R"), never where the Scatter is. Five of them anywhere, and the bonus game opens.
    /// </summary>
    public const int ScarabOf = 81;

    public const int ScarabIn = 1_000;

    /// <summary>
    /// The wild lands on a cell of a free spin 75 times in 1,000, on any reel. On all five reels of one free spin the jackpot
    /// pops: about once in 2,500 free spins, so about once in 62,000 paid spins at the rate the free game opens.
    /// </summary>
    public const int WildOf = 75;

    public const int WildIn = 1_000;

    /// <summary>
    /// What one scarab is worth, in coins (T513/CustomType9988.ts:3 BONUS_VALUES), with the weight of each: a mean of 51.3 coins.
    /// The recorded bonus drew 8, 18, 38, 68 and 88 and nothing else.
    /// </summary>
    public static readonly WeightedScarabValues ScarabValues = new((8, 8), (18, 18), (38, 25), (68, 26), (88, 23));

    /// <summary>
    /// A cell of the bonus board that is empty takes a symbol on a respin 76 times in 1,000. Where no cell takes one, the
    /// board's respins run down; where any does, they go back to three (<see cref="CleopatraBonus.Respins"/>).
    /// </summary>
    public const int LandOf = 76;

    public const int LandIn = 1_000;

    /// <summary>
    /// Of the symbols that land on the bonus board, 9 in 100 are Ra rather than a scarab — and Ra lands only where there is a
    /// scarab for it to collect, so it is never a dead cell.
    /// </summary>
    public const int RaOf = 12;

    public const int RaIn = 100;

    /// <summary>
    /// The cells of a paid spin, by reel, row 0 at the top. Reels 2, 3 and 4 draw their Scatter's row first, if any; every
    /// other cell is a scarab or a paying symbol.
    /// </summary>
    /// <param name="scatters">Whether reels 2, 3 and 4 each take a Scatter, whatever the draw says: an operator's free game.</param>
    /// <param name="bonus">Whether the grid takes the five scarabs the bonus game needs, whatever the draw says: an operator's bonus.</param>
    public static short[] DrawPaid(IRandomSource random, bool scatters = false, bool bonus = false)
    {
        ArgumentNullException.ThrowIfNull(random);
        var cells = new short[Cells];
        for (var reel = 0; reel < Reels; reel++)
        {
            var scatter = reel >= FirstScatterReel && reel <= LastScatterReel
                && (scatters || random.NextBelow(ScatterIn) < ScatterOf)
                    ? random.NextBelow(Rows)
                    : -1;
            for (var row = 0; row < Rows; row++)
            {
                cells[(reel * Rows) + row] = row == scatter ? Scatter
                    : random.NextBelow(ScarabIn) < ScarabOf ? Scarab
                    : Paying.Draw(random);
            }
        }

        if (bonus)
        {
            LayScarabs(cells, random);
        }

        return cells;
    }

    /// <summary>
    /// The cells of a free spin, by reel: the wild on any of them, and no Scatter and no scarab at all — the free game opens no
    /// other (T511/SlotGameWriter9988.js:519-615, whose free game reads neither) and its wild does not stand for the scarab
    /// (_frompack/infoPage2Right.csv).
    /// </summary>
    /// <param name="jackpot">Whether every reel takes a wild, whatever the draw says: an operator's jackpot.</param>
    public static short[] DrawFree(IRandomSource random, bool jackpot = false)
    {
        ArgumentNullException.ThrowIfNull(random);
        var cells = new short[Cells];
        for (var reel = 0; reel < Reels; reel++)
        {
            var wild = jackpot ? random.NextBelow(Rows) : -1;
            for (var row = 0; row < Rows; row++)
            {
                cells[(reel * Rows) + row] = row == wild || random.NextBelow(WildIn) < WildOf ? Wild : Paying.Draw(random);
            }
        }

        return cells;
    }

    // Lays scarabs on cells that are not the Scatter until the grid holds the five the bonus game needs.
    private static void LayScarabs(short[] cells, IRandomSource random)
    {
        var free = new List<int>();
        for (var cell = 0; cell < Cells; cell++)
        {
            if (cells[cell] != Scatter && cells[cell] != Scarab)
            {
                free.Add(cell);
            }
        }

        for (var laid = Count(cells, Scarab); laid < CleopatraBonus.ScarabsForBonus; laid++)
        {
            if (free.Count == 0)
            {
                throw new InvalidOperationException("No cell left for the scarabs the bonus game needs.");
            }

            var at = random.NextBelow(free.Count);
            cells[free[at]] = Scarab;
            free.RemoveAt(at);
        }
    }
}

/// <summary>What a scarab may be worth, in coins, each with its whole weight. Drawn the way a reel draws a symbol.</summary>
public sealed class WeightedScarabValues
{
    private readonly int[] _bag;

    /// <param name="values">Each value with its whole weight; none below 1.</param>
    public WeightedScarabValues(params (int Value, int Weight)[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Length == 0 || values.Any(entry => entry.Weight < 1 || entry.Value < 1))
        {
            throw new ArgumentException("At least one value, each above zero and of weight 1 or more.", nameof(values));
        }

        Values = values;
        _bag = [.. values.SelectMany(entry => Enumerable.Repeat(entry.Value, entry.Weight))];
    }

    public IReadOnlyList<(int Value, int Weight)> Values { get; }

    public int Draw(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return _bag[random.NextBelow(_bag.Length)];
    }
}
