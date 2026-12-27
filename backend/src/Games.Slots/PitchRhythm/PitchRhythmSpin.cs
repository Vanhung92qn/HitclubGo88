using Games.Slots.Cc30;
using static Games.Slots.PitchRhythm.PitchRhythmSymbols;

namespace Games.Slots.PitchRhythm;

/// <summary>
/// How high each Mascot Wild stands (Info_2.png, Info_4.png): a level of 0 to 3, which is what its function is read from. In the
/// paid game a Mascot stands at the Scatter count of its own spin, so at 2 at most; inside a free round the levels add up from 0
/// as the round opens, every Mascot that lands climbing by that spin's Scatter count, and only there is 3 reached.
/// </summary>
/// <param name="Maple">Maple the deer's level: the win multiplier, ×2 ×3 ×5 ×7.</param>
/// <param name="Zayu">Zayu the jaguar's level: the hot bonus, 1 3 5 7 total bets.</param>
/// <param name="Clutch">Clutch the eagle's level: the sub wilds, 1 2 3 5.</param>
public readonly record struct MascotLevels(int Maple, int Zayu, int Clutch)
{
    /// <summary>The highest a Mascot climbs; only a free round reaches it (Info_4.png).</summary>
    public const int Max = 3;

    /// <summary>Every Mascot at 0: where the paid game stands, and where a free round opens.</summary>
    public static MascotLevels Start => default;

    /// <summary>All three at <see cref="Max"/>: the three together then pop the jackpot (Info_5.png).</summary>
    public bool AllMax => Maple == Max && Zayu == Max && Clutch == Max;

    /// <summary>The level of one Mascot Wild.</summary>
    public int Of(short mascot) => mascot switch
    {
        PitchRhythmSymbols.Maple => Maple,
        PitchRhythmSymbols.Zayu => Zayu,
        PitchRhythmSymbols.Clutch => Clutch,
        _ => throw new ArgumentOutOfRangeException(nameof(mascot), mascot, "Not a Mascot Wild of Nhịp Điệu Sân Cỏ."),
    };

    /// <summary>These levels after a spin whose grid is <paramref name="expanded"/>: each Mascot that landed climbs by <paramref name="by"/>, to <see cref="Max"/> at most.</summary>
    public MascotLevels Raised(IReadOnlyList<short> expanded, int by)
    {
        ArgumentNullException.ThrowIfNull(expanded);
        ArgumentOutOfRangeException.ThrowIfNegative(by);
        return new(
            Climb(Maple, expanded, PitchRhythmSymbols.Maple, by),
            Climb(Zayu, expanded, PitchRhythmSymbols.Zayu, by),
            Climb(Clutch, expanded, PitchRhythmSymbols.Clutch, by));
    }

    private static int Climb(int level, IReadOnlyList<short> expanded, short mascot, int by) =>
        expanded[ReelOf(mascot) * Rows] == mascot ? Math.Min(Max, level + by) : level;
}

/// <summary>
/// One spin of Nhịp Điệu Sân Cỏ, paid or free, and everything it does (Sprites/_2/9710_Info_1.png … _Info_5.png of bundle
/// ktek_slotv3_9710). Pure: these cells with these sub wilds and these levels before always read the same.
/// </summary>
/// <param name="Expanded">The cells after the Mascot Wilds fill their reels, by reel, row 0 at the top: the client's <c>mx0</c>.</param>
/// <param name="Matrix">The same cells with Clutch's sub wilds laid on them: the client's <c>mx</c>, and what the lines are read from.</param>
/// <param name="SubWilds">Where those sub wilds landed, ascending.</param>
/// <param name="Wins">The lines that paid, in line order: the client's <c>pl</c>.</param>
/// <param name="Levels">Where the Mascots stand after this spin: the client's <c>wFi</c>.</param>
/// <param name="Scatters">How many Scatters the grid shows, 0 to 2.</param>
/// <param name="Multiplier">What the lines are multiplied by: Maple's, when Maple landed, else 1. The client's <c>mul</c>.</param>
/// <param name="CashCoins">Zayu's hot bonus in coins, when Zayu landed, else 0. The client's <c>iCa</c>.</param>
/// <param name="Free">Whether this is a free spin.</param>
/// <param name="PopsJackpot">All three Mascots landed together at <see cref="MascotLevels.Max"/>: the jackpot pops and the free round ends at once (Info_5.png).</param>
public sealed record PitchRhythmSpin(
    IReadOnlyList<short> Expanded,
    IReadOnlyList<short> Matrix,
    IReadOnlyList<int> SubWilds,
    IReadOnlyList<PayLineWin> Wins,
    MascotLevels Levels,
    int Scatters,
    int Multiplier,
    long CashCoins,
    bool Free,
    bool PopsJackpot)
{
    /// <summary>Two Scatters open the free spins in the paid game, and add more inside the free round (Info_4.png).</summary>
    public const int ScattersForFreeGame = 2;

    /// <summary>What two Scatters of a paid spin give (Info_4.png, "7 lượt quay miễn phí").</summary>
    public const int FreeSpins = 7;

    /// <summary>What two Scatters of a free spin add (Info_4.png, "+2").</summary>
    public const int Retrigger = 2;

    /// <summary>The points of the scatter bar of the paid game; the fifth fills it (Info_3.png, five balls on the bar).</summary>
    public const int BarFull = 5;

    /// <summary>Maple's win multiplier by level (Info_1.png, Info_2.png, Info_4.png).</summary>
    public static readonly IReadOnlyList<int> MapleMultipliers = [2, 3, 5, 7];

    /// <summary>Zayu's hot bonus by level, in total bets.</summary>
    public static readonly IReadOnlyList<int> ZayuTotalBets = [1, 3, 5, 7];

    /// <summary>How many sub wilds Clutch makes, by level.</summary>
    public static readonly IReadOnlyList<int> ClutchSubWilds = [1, 2, 3, 5];

    /// <summary>What the lines paid before Maple's multiplier, in coins.</summary>
    public long LineCoins => Wins.Sum(win => win.Coins);

    /// <summary>What this spin pays in coins: the lines times the multiplier, and Zayu's hot bonus. The client's <c>wa</c>.</summary>
    public long WonCoins => checked((LineCoins * Multiplier) + CashCoins);

    /// <summary>Whether a Mascot Wild filled its reel on this spin.</summary>
    public bool Landed(short mascot) => Expanded[ReelOf(mascot) * Rows] == mascot;

    /// <summary>Whether all three Mascot Wilds landed together.</summary>
    public bool AllLanded => Landed(PitchRhythmSymbols.Maple) && Landed(PitchRhythmSymbols.Zayu) && Landed(PitchRhythmSymbols.Clutch);

    /// <summary>A paid spin whose two Scatters open the free spins.</summary>
    public bool OpensFreeGame => !Free && Scatters >= ScattersForFreeGame;

    /// <summary>A free spin whose two Scatters add two more.</summary>
    public bool Retriggers => Free && Scatters >= ScattersForFreeGame;

    /// <summary>Pays nothing, feeds no bar and opens nothing: what an auto-lose draws until (docs/TINH-NANG-CHO-PHEP.md).</summary>
    public bool IsBlank => WonCoins == 0 && Scatters == 0;

    /// <summary>
    /// What these cells do. The Mascots climb first — in the paid game from <see cref="MascotLevels.Start"/>, inside a free round
    /// from <paramref name="before"/> — and every function is then read at the level the spin ends on, which is what the recorded
    /// frames show (<c>wFi</c> "K1:3:7" with <c>mul</c> 7 on the same frame).
    /// </summary>
    /// <param name="expanded">The cells after the Mascot Wilds fill their reels.</param>
    /// <param name="subWilds">Where Clutch's sub wilds land; empty when Clutch did not land.</param>
    /// <param name="before">Where the Mascots stood before this spin; read only on a free spin.</param>
    public static PitchRhythmSpin Read(IReadOnlyList<short> expanded, IReadOnlyList<int> subWilds, MascotLevels before, bool free)
    {
        ArgumentNullException.ThrowIfNull(expanded);
        ArgumentNullException.ThrowIfNull(subWilds);
        if (expanded.Count != Cells)
        {
            throw new ArgumentException("Five reels of four.", nameof(expanded));
        }

        var scatters = Count(expanded, Scatter);
        var levels = (free ? before : MascotLevels.Start).Raised(expanded, scatters);
        var matrix = expanded.ToArray();
        foreach (var at in subWilds)
        {
            if (at < 0 || at >= Cells || IsWild(expanded[at]) || expanded[at] == Scatter)
            {
                throw new ArgumentException("A sub wild lands on a paying cell of no Mascot Wild's reel.", nameof(subWilds));
            }

            matrix[at] = SubWild;
        }

        var wins = ReadLines(matrix);
        var maple = expanded[ReelOf(PitchRhythmSymbols.Maple) * Rows] == PitchRhythmSymbols.Maple;
        var zayu = expanded[ReelOf(PitchRhythmSymbols.Zayu) * Rows] == PitchRhythmSymbols.Zayu;
        var clutch = expanded[ReelOf(PitchRhythmSymbols.Clutch) * Rows] == PitchRhythmSymbols.Clutch;
        return new PitchRhythmSpin(
            [.. expanded],
            matrix,
            [.. subWilds],
            wins,
            levels,
            scatters,
            maple ? MapleMultipliers[levels.Maple] : 1,
            zayu ? (long)ZayuTotalBets[levels.Zayu] * CoinsASpin : 0,
            free,
            free && maple && zayu && clutch && levels.AllMax);
    }

    /// <summary>What a drawn grid does: Clutch's sub wilds are drawn here, because how many there are is read from the level the spin ends on.</summary>
    public static PitchRhythmSpin ReadDrawn(IReadOnlyList<short> expanded, MascotLevels before, bool free, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(expanded);
        ArgumentNullException.ThrowIfNull(random);
        var levels = (free ? before : MascotLevels.Start).Raised(expanded, Count(expanded, Scatter));
        var subWilds = expanded[ReelOf(PitchRhythmSymbols.Clutch) * Rows] == PitchRhythmSymbols.Clutch
            ? PitchRhythmReels.DrawSubWilds(expanded, ClutchSubWilds[levels.Clutch], random)
            : [];
        return Read(expanded, subWilds, before, free);
    }

    /// <summary>The plain draw of a paid spin.</summary>
    public static PitchRhythmSpin Draw(IRandomSource random) =>
        ReadDrawn(PitchRhythmReels.Draw(random), MascotLevels.Start, free: false, random);

    /// <summary>The plain draw of a free spin, from where the Mascots stand.</summary>
    public static PitchRhythmSpin DrawFree(IRandomSource random, MascotLevels before) =>
        ReadDrawn(PitchRhythmReels.Draw(random, free: true), before, free: true, random);

    /// <summary>An operator's paid spin that opens the free spins: a Scatter on each of reels 2 and 4.</summary>
    public static PitchRhythmSpin DrawFreeGame(IRandomSource random) =>
        ReadDrawn(PitchRhythmReels.Draw(random, scatters: true), MascotLevels.Start, free: false, random);

    /// <summary>A free spin of an operator's jackpot: all three Mascot Wilds and both Scatters, so the three reach the top together.</summary>
    public static PitchRhythmSpin DrawFreeClimb(IRandomSource random, MascotLevels before) =>
        ReadDrawn(PitchRhythmReels.Draw(random, free: true, mascots: true, scatters: true), before, free: true, random);

    /// <summary>An operator's spin, and an auto-lose's, that pays nothing and feeds nothing.</summary>
    public static PitchRhythmSpin DrawBlank(IRandomSource random)
    {
        for (var attempt = 0; attempt < SpinChooser.LosingDraws; attempt++)
        {
            var spin = ReadDrawn(PitchRhythmReels.Draw(random, blank: true), MascotLevels.Start, free: false, random);
            if (spin.IsBlank)
            {
                return spin;
            }
        }

        throw new InvalidOperationException($"No spin of Nhịp Điệu Sân Cỏ that pays nothing in {SpinChooser.LosingDraws} draws.");
    }
}
