using Games.Sicbo;

namespace Platform.GameHost.Games.Sicbo;

/// <summary>The families the live table was measured by: Tài and Xỉu as one, Chẵn and Lẻ as one, each other kind of gate alone.</summary>
internal enum GateFamily
{
    TaiXiu,
    EvenOdd,
    SingleFace,
    Total,
    SpecificDouble,
    TwoDiceCombination,
    AnyTriple,
    SpecificTriple,
}

/// <summary>
/// The live table as it was measured — 18 whole rounds, 22:20–22:38 Vietnam time on 2026-10-11, its evening peak; aggregate
/// numbers only (docs/lich-su/THIET-KE-SICBO-DAM-DONG.md §1.2 and Appendix A, the superseded crowd design, kept for these numbers) —
/// which Sicbo's virtual table (<see cref="SicboVirtualPlan"/>) is drawn to. Per cent figures are written as measured, whole
/// numbers; they are weights, so a row that sums to 99 or 101 by rounding is fine.
/// </summary>
internal static class SicboLiveShape
{
    /// <summary>The betting window the rounds were measured over: their 78 <c>tbr</c> of 400 ms (docs/HOP-DONG-SICBO.md §7).</summary>
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(32);

    /// <summary>The crowd's entries of a round — one gate of an <c>lbd</c> "a", one flight of chips: 32,886 over the 18 rounds.</summary>
    public const double EntriesARound = 32_886 / 18.0;

    /// <summary>
    /// The count the table shows at its peak (live <c>cp</c> 1,063–1,182 at ~22h): BotAudience's 1,000 for Sicbo. The table
    /// is as full as the audience is of this.
    /// </summary>
    public const int PeakAudience = 1_000;

    /// <summary>The median total of each gate at the lock, gate 1 first, whole coins (Appendix A; Σ 166.7 million).</summary>
    public static readonly IReadOnlyList<long> GateMedians =
    [
        2_300_000, 1_570_000, 50_810_000, 57_750_000,
        283_000, 310_000, 265_000, 432_000, 529_000, 348_000,
        3_780_000,
        836_000, 962_000, 855_000, 995_000, 963_000, 962_000,
        358_000, 351_000, 149_000, 80_000, 55_000, 162_000, 158_000, 51_000, 51_000, 146_000, 196_000, 279_000, 358_000, 384_000, 297_000,
        80_000, 100_000, 264_000, 300_000, 164_000, 207_000,
        1_660_000, 2_180_000, 3_860_000, 3_790_000, 3_630_000, 2_900_000, 1_550_000, 1_080_000, 3_440_000, 3_220_000, 3_570_000, 3_640_000, 2_130_000, 1_940_000,
    ];

    /// <summary>
    /// The money ramp: the share of a round's crowd money in by a share of its betting time — 10 % of the time 8 % of the
    /// money, 50 % 40 %, 80 % 71 %, 90 % 83 % — straight between the measured points.
    /// </summary>
    private static readonly (double Time, double Money)[] RampPoints = [(0, 0), (0.1, 0.08), (0.5, 0.40), (0.8, 0.71), (0.9, 0.83), (1, 1)];

    // A seat that bet: its entries (lbd items under its id) a round — median 5, p25 3, p75 10, max 26.
    public const int SeatEntriesMedian = 5;
    public const int SeatEntriesMost = 26;

    /// <summary>The spread (σ of the logarithm) of a seat's entries a round: p75 / median = 10 / 5.</summary>
    public static readonly double SeatEntriesSpread = Math.Log(10.0 / 5) / 0.6745;

    /// <summary>The seats that bet in a round: 4 to 7 of 7, median 7 — so each sits betting most rounds (per cent).</summary>
    public const int SeatBetChance = 92;

    /// <summary>Gates in a seat's entry: one 76 %, two 15 %, three 5 %, four 4 %.</summary>
    public static readonly IReadOnlyList<int> SeatGatesAnEntry = [76, 15, 5, 4];

    /// <summary>How often a seat's gate is one it already holds, added to (per cent).</summary>
    public const int SeatAddsToHeld = 48;

    /// <summary>A seat's money on a gate of an entry: median 50K, p90 300K, p99 3M, max 30M.</summary>
    public const long SeatAmountMedian = 50_000;

    /// <summary>
    /// The spread (σ of the logarithm) of what a seat means to bet around <see cref="SeatAmountMedian"/>: wider than the live
    /// amounts' own (p90 / median = 6 gives 1.4), because a seat's one chip falls to the chip below what it meant — 300K shows
    /// 100K. At 1.8 the amounts shown come out near the live p90 and p99 (SicboVirtualPlanTests).
    /// </summary>
    public const double SeatAmountSpread = 1.8;

    /// <summary>The most a live seat put on a gate in one entry: 30M.</summary>
    public const long SeatAmountMost = 30_000_000;

    /// <summary>Chips the client draws for a seat's amount: one 75 %, two 19 %, three 5 %, four 1 %.</summary>
    public static readonly IReadOnlyList<int> SeatChips = [75, 19, 5, 1];

    /// <summary>A seat's amounts whose thousands are not 0 (a 1K or 5K chip in it): 1 % — its odd totals come from adding up.</summary>
    public const int SeatSmallChipShare = 1;

    /// <summary>The family of every kind of gate.</summary>
    public static GateFamily FamilyOf(GateKind kind) => kind switch
    {
        GateKind.Tai or GateKind.Xiu => GateFamily.TaiXiu,
        GateKind.Even or GateKind.Odd => GateFamily.EvenOdd,
        GateKind.SingleFace => GateFamily.SingleFace,
        GateKind.Total => GateFamily.Total,
        GateKind.SpecificDouble => GateFamily.SpecificDouble,
        GateKind.TwoDiceCombination => GateFamily.TwoDiceCombination,
        GateKind.AnyTriple => GateFamily.AnyTriple,
        GateKind.SpecificTriple => GateFamily.SpecificTriple,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a gate kind."),
    };

    /// <summary>How many gates a family has: 2, 2, 6, 14, 6, 15, 1, 6.</summary>
    public static int GatesOf(GateFamily family) => Gates.All.Count(gate => FamilyOf(gate.Kind) == family);

    /// <summary>The spread (σ of the logarithm) of a gate's total between rounds, by its family.</summary>
    public static double TotalSpread(GateFamily family) => family switch
    {
        GateFamily.AnyTriple => 0.11,
        GateFamily.SpecificTriple => 0.17,
        GateFamily.TaiXiu => 0.23,
        GateFamily.Total => 0.33,
        GateFamily.SpecificDouble => 0.35,
        GateFamily.TwoDiceCombination => 0.51,
        GateFamily.SingleFace => 0.75,
        GateFamily.EvenOdd => 0.82,
        _ => throw new ArgumentOutOfRangeException(nameof(family), family, "Not a family."),
    };

    /// <summary>The family's share of the crowd's entries (per cent): how often its gates get a flight.</summary>
    public static int EntryShare(GateFamily family) => family switch
    {
        GateFamily.TaiXiu => 8,
        GateFamily.EvenOdd => 3,
        GateFamily.SingleFace => 3,
        GateFamily.Total => 47,
        GateFamily.SpecificDouble => 9,
        GateFamily.TwoDiceCombination => 9,
        GateFamily.AnyTriple => 4,
        GateFamily.SpecificTriple => 17,
        _ => throw new ArgumentOutOfRangeException(nameof(family), family, "Not a family."),
    };

    /// <summary>Chips the client drew for one of the family's crowd entries: 1, 2, 3, 4, 5, 6 or more (per cent).</summary>
    public static IReadOnlyList<int> Chips(GateFamily family) => family switch
    {
        GateFamily.TaiXiu => [3, 6, 10, 13, 13, 54],
        GateFamily.EvenOdd => [59, 21, 12, 7, 1, 0],
        GateFamily.SingleFace => [75, 15, 7, 2, 0, 0],
        GateFamily.Total => [30, 26, 19, 13, 7, 6],
        GateFamily.SpecificDouble => [67, 22, 8, 2, 0, 0],
        GateFamily.TwoDiceCombination => [76, 15, 6, 2, 0, 0],
        GateFamily.AnyTriple => [17, 18, 21, 17, 13, 14],
        GateFamily.SpecificTriple => [47, 28, 14, 7, 3, 1],
        _ => throw new ArgumentOutOfRangeException(nameof(family), family, "Not a family."),
    };

    /// <summary>The family's crowd entries whose thousands are not 0 — a 1K or 5K chip in them (per cent).</summary>
    public static int SmallChipShare(GateFamily family) => family switch
    {
        GateFamily.TaiXiu => 69,
        GateFamily.EvenOdd => 26,
        GateFamily.SingleFace => 53,
        GateFamily.Total => 71,
        GateFamily.SpecificDouble => 73,
        GateFamily.TwoDiceCombination => 60,
        GateFamily.AnyTriple => 82,
        GateFamily.SpecificTriple => 78,
        _ => throw new ArgumentOutOfRangeException(nameof(family), family, "Not a family."),
    };

    /// <summary>The family of a seat's new gate (per cent): Tổng 36, Bộ ba 25, Tài/Xỉu 18, Cặp 9, Bão 6, Đôi 5, 1 mặt 1, Chẵn/Lẻ 0.</summary>
    public static int SeatShare(GateFamily family) => family switch
    {
        GateFamily.Total => 36,
        GateFamily.SpecificTriple => 25,
        GateFamily.TaiXiu => 18,
        GateFamily.TwoDiceCombination => 9,
        GateFamily.AnyTriple => 6,
        GateFamily.SpecificDouble => 5,
        GateFamily.SingleFace => 1,
        GateFamily.EvenOdd => 0,
        _ => throw new ArgumentOutOfRangeException(nameof(family), family, "Not a family."),
    };

    /// <summary>The share of a round's crowd money in by <paramref name="time"/>, a share of its betting time (0 to 1).</summary>
    public static double Ramp(double time)
    {
        var at = Math.Clamp(time, 0, 1);
        for (var i = 1; i < RampPoints.Length; i++)
        {
            var (toTime, toMoney) = RampPoints[i];
            if (at <= toTime)
            {
                var (fromTime, fromMoney) = RampPoints[i - 1];
                return fromMoney + ((toMoney - fromMoney) * (at - fromTime) / (toTime - fromTime));
            }
        }

        return 1;
    }

    /// <summary>The crowd's flights a gate of <paramref name="family"/> gets a second at the peak.</summary>
    public static double EntriesASecond(GateFamily family) =>
        EntriesARound * EntryShare(family) / 100 / GatesOf(family) / Window.TotalSeconds;
}
