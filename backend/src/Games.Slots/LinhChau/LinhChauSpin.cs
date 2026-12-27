using Games.Slots.Cc30;
using static Games.Slots.LinhChau.LinhChauSymbols;

namespace Games.Slots.LinhChau;

/// <summary>
/// The Linh Châu pearl: the lantern above the reels that gives a spin its multipliers and lights the free round
/// (9848_Info_1.png, 9848_Info_2.png, 9848_Info_3.png). It is not a symbol — nothing of it is on the grid — so every draw here
/// is the pearl's own, and only the free round's rate depends on anything the player has done.
/// </summary>
public static class LinhChauPearl
{
    /// <summary>
    /// How high the pearl climbs. Three: its spine has <c>Lv1_Idle</c>, <c>Lv2_Idle</c>, <c>Lv3_Idle</c> and the moves between
    /// them, and no fourth (Spines/9848_UI_Multiply/9848_UI_Multiply.json, played by T572/TriggerFreeGameLevel9848.js).
    /// </summary>
    public const int Levels = 3;

    /// <summary>The level a player who has not played this bet level starts from.</summary>
    public const int FirstLevel = 1;

    /// <summary>How many free spins the pearl gives when it lights (9848_Info_2.png "8 lượt quay miễn phí"); it gives no more inside the round.</summary>
    public const int FreeSpins = 8;

    /// <summary>
    /// The chance a paid spin lights the free round, in parts of ten thousand, by the pearl's level at the start of that spin:
    /// 0.24 %, 0.60 %, 1.49 %. 9848_Info_1.png says only that the Wilds "tăng tỉ lệ kích hoạt" — by how much is the server's to
    /// choose, and these three are chosen so that the whole game returns 95 % (docs/cong/go88/THIET-KE-SLOT-LINH-CHAU.md §6).
    /// A player sits at level 3 for about 88 % of their paid spins, so the round comes about once in 74 of them.
    /// </summary>
    public static readonly IReadOnlyList<int> TriggerBp = [24, 60, 149];

    /// <summary>
    /// The chance a PAID spin gets a multiplier at all, in parts of ten thousand: 45 %. The rule page says only that the pearl
    /// "có thể" give one (9848_Info_1.png); the rate is the server's, chosen with the rest for 95 %.
    /// </summary>
    public const int MultiplierBp = 4_500;

    /// <summary>
    /// The chance a FREE spin gets three multipliers rather than two, in parts of ten thousand: 55 %. 9848_Info_2.png says
    /// "2 hoặc 3" and no more; the split is read off the recorded round, where three of its seven unexpanded free spins had two
    /// (_frompack/TutorialDataVND_9848.json).
    /// </summary>
    public const int ThreeInFreeBp = 5_500;

    /// <summary>How many multipliers an upgraded free spin gets (9848_Info_3.png "lên đến 4").</summary>
    public const int ExpandedCount = 4;

    /// <summary>
    /// The chance a free spin plays the pearl's teaser, in parts of ten thousand: 25 %, chosen to match the recorded round,
    /// which teased on two of its eight free spins. It is scenery — the pearl spins past a big multiplier before it settles —
    /// and pays nothing; <see cref="LinhChauTease"/> says which of the two the client plays.
    /// </summary>
    public const int TeaseBp = 2_500;

    /// <summary>
    /// The chance a paid spin that does NOT light the round still plays the near-miss, in parts of ten thousand: 5 %. The client
    /// builds up to the pearl on <c>missTriggerFreeGame</c> and then lets it go (T565/NormalGameWriter9848.js
    /// <c>addScriptNearWinTriggerFG</c>). Scenery, and the server's to choose.
    /// </summary>
    public const int MissTriggerBp = 500;

    /// <summary>What a spin with no multiplier carries: the client reads a list of one 1 as "no multiplier" (<c>hasMultiplier = mul.length > 0 && mul[0] > 1</c>, T565/SlotGameWriter9848.js), and the recorded paid spin carried exactly that.</summary>
    public static readonly IReadOnlyList<int> NoMultiplier = [1];

    /// <summary>
    /// The multipliers the pearl gives and how often: ×2, ×5, ×10 (T565/Config9848.js:110 SYMBOL_NAME_LIST_MUL), weighted
    /// 40 : 45 : 15 — the share of each among the twenty-two the recorded round gave (nine ×2, ten ×5, three ×10).
    /// </summary>
    public static readonly IReadOnlyList<(int Value, int Weight)> MultiplierWeights = [(2, 40), (5, 45), (10, 15)];

    /// <summary>One multiplier of the pearl.</summary>
    public static int DrawMultiplier(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var at = random.NextBelow(MultiplierWeights.Sum(entry => entry.Weight));
        foreach (var (value, weight) in MultiplierWeights)
        {
            if (at < weight)
            {
                return value;
            }

            at -= weight;
        }

        throw new InvalidOperationException("A multiplier outside the pearl's own weights.");
    }

    /// <summary>What a paid spin's pearl gives: one multiplier, or <see cref="NoMultiplier"/>.</summary>
    public static IReadOnlyList<int> DrawBase(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return random.NextBelow(PayRates.Scale) < MultiplierBp ? [DrawMultiplier(random)] : NoMultiplier;
    }

    /// <summary>
    /// What a free spin's pearl gives: four multipliers on an upgraded scroll, otherwise two or three. They are summed, not
    /// multiplied (9848_Info_2.png shows x5 + x10 + x2 = x17, and the recorded frames' fifth <c>pl</c> field is the sum).
    /// </summary>
    public static IReadOnlyList<int> DrawFree(IRandomSource random, bool expanded)
    {
        ArgumentNullException.ThrowIfNull(random);
        var count = expanded ? ExpandedCount : random.NextBelow(PayRates.Scale) < ThreeInFreeBp ? 3 : 2;
        var drawn = new int[count];
        for (var at = 0; at < count; at++)
        {
            drawn[at] = DrawMultiplier(random);
        }

        return drawn;
    }

    /// <summary>How many multipliers a free spin may carry: two or three, or four on an upgraded scroll.</summary>
    public static bool IsFreeCount(int count, bool expanded) => expanded ? count == ExpandedCount : count is 2 or 3;

    /// <summary>The pearl's teaser of a free spin, drawn with the multipliers it teases.</summary>
    public static LinhChauTease DrawTease(IRandomSource random, IReadOnlyList<int> multipliers)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(multipliers);
        if (random.NextBelow(PayRates.Scale) >= TeaseBp)
        {
            return LinhChauTease.None;
        }

        // The teaser lands where the list is worth teasing: the pearl stops on the ×10 it ran past, or just misses it.
        return multipliers.Contains(10) ? LinhChauTease.Hit : LinhChauTease.Miss;
    }
}

/// <summary>The pearl's teaser on a free spin: scenery, worth nothing (T565/DataStore9848.js maps <c>nWw</c> and <c>nWm</c>).</summary>
public enum LinhChauTease : short
{
    /// <summary>No teaser.</summary>
    None = 0,

    /// <summary>The pearl stops on the big multiplier: the client's <c>nearWinWin</c> (<c>nWw</c>).</summary>
    Hit = 1,

    /// <summary>The pearl runs past it: the client's <c>nearWinMiss</c> (<c>nWm</c>).</summary>
    Miss = 2,
}

/// <summary>
/// One spin of Linh Châu Ất Tỵ and what it does. A paid spin and a free spin read the same twenty lines; a free spin's reels 2,
/// 3 and 4 may also show the money tree, which pays no line and pops the jackpot when three of it land.
/// </summary>
/// <param name="Matrix">The fifteen cells by reel, row 0 at the top: <c>Matrix[(reel * Rows) + row]</c>.</param>
/// <param name="Wins">What the twenty lines won in coins BEFORE the pearl's multiplier, by line number ascending.</param>
/// <param name="Multipliers">What the pearl gave this spin, in the order it gave them; <see cref="LinhChauPearl.NoMultiplier"/> for a paid spin that got none.</param>
/// <param name="Free">Whether this is a free spin rather than the paid one.</param>
public sealed record LinhChauSpin(IReadOnlyList<short> Matrix, IReadOnlyList<PayLineWin> Wins, IReadOnlyList<int> Multipliers, bool Free)
{
    /// <summary>How many money trees pop the jackpot (9848_Info_4.png).</summary>
    public const int TreesForJackpot = 3;

    /// <summary>What the lines are multiplied by: the pearl's multipliers SUMMED, 1 where it gave none.</summary>
    public int MultiplierSum => Multipliers.Sum();

    /// <summary>What the twenty lines pay before the multiplier, in coins.</summary>
    public long LineCoins => Wins.Sum(win => win.Coins);

    /// <summary>What the spin pays, in coins, the pool of a pop NOT counted: the lines times the summed multiplier.</summary>
    public long WonCoins => checked(LineCoins * MultiplierSum);

    /// <summary>How many money trees the grid shows; never above zero outside a free spin.</summary>
    public int Trees => Count(Matrix, LinhChauSymbols.Jackpot);

    /// <summary>Whether the grid shows a Wild at all: what upgrades the scroll in a free spin, and climbs the pearl outside one.</summary>
    public bool HasWild => Count(Matrix, Wild) > 0;

    /// <summary>Three money trees in a free spin: the jackpot pops.</summary>
    public bool PopsJackpot => Free && Trees >= TreesForJackpot;

    /// <summary>
    /// Pays nothing, pops nothing, and moves nothing: no line won, no tree, and no Wild, so the pearl does not climb either.
    /// What an auto-lose and an operator's "nothing" draw until (docs/TINH-NANG-CHO-PHEP.md).
    /// </summary>
    public bool IsBlank => WonCoins == 0 && !PopsJackpot && !HasWild;

    /// <summary>What these cells and these multipliers do. Pure: the same spin always reads the same.</summary>
    public static LinhChauSpin Read(IReadOnlyList<short> matrix, IReadOnlyList<int> multipliers, bool free)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(multipliers);
        if (matrix.Count != Cells)
        {
            throw new ArgumentException("Five reels of three.", nameof(matrix));
        }

        if (multipliers.Count == 0 || multipliers.Any(multiplier => multiplier < 1))
        {
            throw new ArgumentException("A spin carries at least one multiplier, each of 1 or more.", nameof(multipliers));
        }

        if (!free && matrix.Contains(LinhChauSymbols.Jackpot))
        {
            throw new ArgumentException("The money tree falls in a free spin alone.", nameof(matrix));
        }

        var cells = matrix.ToArray();
        return new LinhChauSpin(cells, Table.Read(cells), [.. multipliers], free);
    }

    /// <summary>The plain draw of a paid spin or of a free spin, the pearl's multipliers drawn with it.</summary>
    public static LinhChauSpin Draw(IRandomSource random, bool free, bool expanded = false)
    {
        ArgumentNullException.ThrowIfNull(random);
        var multipliers = free ? LinhChauPearl.DrawFree(random, expanded) : LinhChauPearl.DrawBase(random);
        return Read(LinhChauReels.Draw(random, free), multipliers, free);
    }

    /// <summary>An operator's free spin that pops the jackpot.</summary>
    public static LinhChauSpin DrawJackpot(IRandomSource random, bool expanded = false)
    {
        ArgumentNullException.ThrowIfNull(random);
        var multipliers = LinhChauPearl.DrawFree(random, expanded);
        return Read(LinhChauReels.DrawJackpot(random), multipliers, free: true);
    }

    /// <summary>An operator's paid spin, and an auto-lose's, that pays nothing and moves nothing (<see cref="IsBlank"/>). It carries no multiplier either.</summary>
    public static LinhChauSpin DrawBlank(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        for (var attempt = 0; attempt < SpinChooser.LosingDraws; attempt++)
        {
            var spin = Read(LinhChauReels.Draw(random, free: false), LinhChauPearl.NoMultiplier, free: false);
            if (spin.IsBlank)
            {
                return spin;
            }
        }

        throw new InvalidOperationException($"No spin of Linh Châu Ất Tỵ that pays nothing in {SpinChooser.LosingDraws} draws.");
    }

    /// <summary>The cells the spin lights up, ascending, each once: the lines it won, and the money trees of a pop.</summary>
    public IReadOnlyList<int> Lit()
    {
        var lit = new SortedSet<int>(Table.Lit(Wins));
        if (PopsJackpot)
        {
            for (var cell = 0; cell < Matrix.Count; cell++)
            {
                if (Matrix[cell] == LinhChauSymbols.Jackpot)
                {
                    lit.Add(cell);
                }
            }
        }

        return [.. lit];
    }
}
