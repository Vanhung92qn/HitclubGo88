using static Games.Slots.AnKheTraVang.AnKheTraVangSymbols;

namespace Games.Slots.AnKheTraVang;

/// <summary>
/// What Ăn Khế Trả Vàng's reels hold and how often (docs/cong/go88/THIET-KE-SLOT-AN-KHE-TRA-VANG.md §4). The client holds no reel
/// strip of its own — SlotTablePaylineInfo9998b.js only draws what the server sends — so these are the server's to choose, and they
/// are chosen for a return of 95 % with the jackpots (<c>AnKheTraVangRtpTests</c>). What a reel MAY hold is the client's, not
/// ours: Config9998b.js:21-74 gives reel 1 the ten paying names only, reels 2, 3 and 4 those with the wild, the Scatter and the
/// Bonus, and reel 5 those with the wild.
/// </summary>
public static class AnKheTraVangReels
{
    /// <summary>
    /// The paying symbols' weights, the same on every reel: the lowest is drawn about once in 3.5 paying cells, the top one about
    /// once in 64.
    /// </summary>
    public static readonly WeightedSymbols Paying = new(
        (Farmer, 10),
        (Lady, 15),
        (Trader, 20),
        (Maiden, 25),
        (Starfruit, 35),
        (Pouch, 50),
        (Garden, 70),
        (Hut, 95),
        (Well, 135),
        (Bamboo, 185));

    /// <summary>What the wild is worth against <see cref="Paying"/> on a paid spin: one cell in twenty-one of reels 2 to 5.</summary>
    public const int PhoenixWeight = 32;

    /// <summary>What the wild is worth on a free spin: rarer, because one cell of it then counts for the whole multiplier.</summary>
    public const int FreePhoenixWeight = 15;

    /// <summary>A cell of reels 2 to 5 of a paid spin: a paying symbol or the wild.</summary>
    public static readonly WeightedSymbols PaidCells = With(PhoenixWeight);

    /// <summary>A cell of reels 2 to 5 of a free spin.</summary>
    public static readonly WeightedSymbols FreeCells = With(FreePhoenixWeight);

    /// <summary>The chances of a reel's one special are counted in thousandths.</summary>
    public const int SpecialIn = 1_000;

    /// <summary>
    /// A Scatter lands on each of reels 2, 3 and 4 of a paid spin 185 times in 1,000: all three, and the free game opens — once in
    /// 158 paid spins.
    /// </summary>
    public const int ScatterOf = 185;

    /// <summary>
    /// The Bonus lands on each of those reels 48 times in 1,000: all three, and the mini game opens — once in 9,042 paid spins. A
    /// reel holds at most one special, so a spin never opens both.
    /// </summary>
    public const int BonusOf = 48;

    /// <summary>A Scatter lands on each of reels 2, 3 and 4 of a free spin 50 times in 1,000; each one gives one more free spin.</summary>
    public const int FreeScatterOf = 50;

    /// <summary>The reels a special may land on: 2, 3 and 4, counted from zero.</summary>
    public static readonly IReadOnlyList<int> SpecialReels = [1, 2, 3];

    private static WeightedSymbols With(int phoenix) =>
        new([.. Paying.Weights, (Phoenix, phoenix)]);

    /// <summary>
    /// The cells of a paid spin, by reel, row 0 at the top. Reel 1 is three paying symbols — it holds no wild, so no run is ever
    /// carried by wilds alone; reels 2, 3 and 4 draw their one special first, if any, and fill the rest; reel 5 is three cells that
    /// may hold the wild.
    /// </summary>
    /// <param name="scatters">Whether reels 2, 3 and 4 each take a Scatter, whatever the draw says: the free game opens.</param>
    /// <param name="bonuses">Whether they each take a Bonus instead: the mini game opens.</param>
    public static short[] DrawPaid(IRandomSource random, bool scatters = false, bool bonuses = false)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (scatters && bonuses)
        {
            throw new ArgumentException("A reel holds one special: a spin opens the free game or the mini game, never both.", nameof(scatters));
        }

        return Draw(random, PaidCells, ScatterOf, BonusOf, scatters, bonuses);
    }

    /// <summary>
    /// The cells of a free spin, by reel: as a paid spin's, with the rarer wild and a Scatter that only retriggers — the Bonus
    /// never lands, because the mini game does not open out of the free game (TutorialData9998b.json, where no free spin of the
    /// recorded session shows one).
    /// </summary>
    public static short[] DrawFree(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return Draw(random, FreeCells, FreeScatterOf, bonusOf: 0, scatters: false, bonuses: false);
    }

    private static short[] Draw(IRandomSource random, WeightedSymbols cells, int scatterOf, int bonusOf, bool scatters, bool bonuses)
    {
        var grid = new short[Cells];
        for (var row = 0; row < Rows; row++)
        {
            grid[row] = Paying.Draw(random);
        }

        foreach (var reel in SpecialReels)
        {
            var draw = random.NextBelow(SpecialIn);
            var special = scatters ? Scatter
                : bonuses ? Bonus
                : draw < scatterOf ? Scatter
                : draw < scatterOf + bonusOf ? Bonus
                : (short)0;
            var at = special == 0 ? -1 : random.NextBelow(Rows);
            for (var row = 0; row < Rows; row++)
            {
                grid[(reel * Rows) + row] = row == at ? special : cells.Draw(random);
            }
        }

        for (var row = 0; row < Rows; row++)
        {
            grid[(4 * Rows) + row] = cells.Draw(random);
        }

        return grid;
    }
}
