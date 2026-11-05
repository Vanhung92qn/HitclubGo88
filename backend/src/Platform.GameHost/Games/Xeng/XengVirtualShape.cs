using Games.Xeng;

namespace Platform.GameHost.Games.Xeng;

/// <summary>Xèng's gates as the virtual table draws them.</summary>
internal enum XengGateFamily
{
    /// <summary>Tài and Xỉu, a stake back doubled: the table's bulk, as Sicbo's Tài and Xỉu. On both, every round.</summary>
    Side,

    /// <summary>The fruit, the bell and the star (×5 to ×30). On every one, every round, lightly.</summary>
    Fruit,

    /// <summary>BAR and 777 (×100, ×40): long shots. On both, every round, a little.</summary>
    LongShot,
}

/// <summary>
/// The shape Xèng Tài Xỉu's virtual table is drawn to (<see cref="XengVirtualPlan"/>; docs/THIET-KE-XENG.md §4.12). 🔴 No live Xèng table was ever measured: these are the
/// agent's numbers, approved to be watched and tuned by the owner (Q7, 2026-11-05). Tài and Xỉu take the live Sicbo table's Tài and Xỉu (SicboLiveShape: ~51 and ~58 million
/// at the lock at the peak, 2.28 flights a second each); the pictures, paying 5 to 40 times, take less than Sicbo's doubles and faces; BAR and 777 less again. About 107 million a
/// round at the evening's peak. Per cent figures are weights.
/// </summary>
internal static class XengVirtualShape
{
    /// <summary>The betting window the crowd's rates are measured over (RoundSchedule.Approved, 25 s).</summary>
    public static readonly TimeSpan Window = RoundSchedule.Approved.Betting;

    /// <summary>The count the table shows at its peak: BotAudience's, 1,000 as Sicbo's. The table is as full as the audience is of this.</summary>
    public const int PeakAudience = 1_000;

    /// <summary>The median of one gate's crowd money at the lock at the peak, by family: 50 M on Tài and on Xỉu, 1 M on each picture, 300K on BAR and on 777.</summary>
    public static long Median(XengGateFamily family) => family switch
    {
        XengGateFamily.Side => 50_000_000,
        XengGateFamily.Fruit => 1_000_000,
        XengGateFamily.LongShot => 300_000,
        _ => throw new ArgumentOutOfRangeException(nameof(family), family, "Not a family."),
    };

    /// <summary>The money ramp: Sicbo's live ramp, 10 % of the time 8 % of the money, 50 % 40 %, 80 % 71 %, 90 % 83 %, straight between the points.</summary>
    private static readonly (double Time, double Money)[] RampPoints = [(0, 0), (0.1, 0.08), (0.5, 0.40), (0.8, 0.71), (0.9, 0.83), (1, 1)];

    // A seat that bets: its entries a round (the betting window is 25 s, Roulette's 35).
    public const int SeatEntriesMedian = 3;
    public const int SeatEntriesMost = 10;

    /// <summary>The spread (σ of the logarithm) of a seat's entries a round: Sicbo's live seats' (p75 twice the median).</summary>
    public static readonly double SeatEntriesSpread = Math.Log(2) / 0.6745;

    /// <summary>The seats that bet in a round: most of them (§4.12: ~90 %), as Sicbo's live seats (per cent).</summary>
    public const int SeatBetChance = 90;

    /// <summary>Gates in a seat's entry: one 80 %, two 15 %, three 5 % (§4.12: 1–3 gates).</summary>
    public static readonly IReadOnlyList<int> SeatGatesAnEntry = [80, 15, 5];

    /// <summary>How often a seat's gate is one it already holds, added to (per cent).</summary>
    public const int SeatAddsToHeld = 45;

    /// <summary>A seat's new gate by family (per cent), <see cref="XengGateFamily"/>'s order: Tài or Xỉu 50, a picture 40, BAR or 777 10.</summary>
    public static readonly IReadOnlyList<int> SeatFamilyShares = [50, 40, 10];

    /// <summary>What a seat means to put on a gate of the family in an entry.</summary>
    public static long SeatMedian(XengGateFamily family) => family switch
    {
        XengGateFamily.Side => 100_000,
        XengGateFamily.Fruit => 20_000,
        XengGateFamily.LongShot => 10_000,
        _ => throw new ArgumentOutOfRangeException(nameof(family), family, "Not a family."),
    };

    /// <summary>The spread (σ of the logarithm) of what a seat means to bet: Sicbo's 1.8, wider than the amounts shown because one chip falls to the chip below what it meant.</summary>
    public const double SeatAmountSpread = 1.8;

    /// <summary>The most a seat puts on a gate in one entry: 30 M, as Sicbo's live seats.</summary>
    public const long SeatAmountMost = 30_000_000;

    /// <summary>Chips the client draws for a seat's amount: one 80 %, two 16 %, three 4 %.</summary>
    public static readonly IReadOnlyList<int> SeatChips = [80, 16, 4];

    /// <summary>A seat's amounts whose thousands are not 0 (a 1K or 5K chip in it): 1 %, as Sicbo's.</summary>
    public const int SeatSmallChipShare = 1;

    /// <summary>The family of a gate.</summary>
    public static XengGateFamily FamilyOf(int gateId) => (Gate)gateId switch
    {
        Gate.Big or Gate.Small => XengGateFamily.Side,
        Gate.Bar or Gate.TripleSeven => XengGateFamily.LongShot,
        Gate.Mango or Gate.Watermelon or Gate.Apple or Gate.Orange or Gate.Bell or Gate.Star => XengGateFamily.Fruit,
        _ => throw new ArgumentOutOfRangeException(nameof(gateId), gateId, "Not a gate of Xèng."),
    };

    /// <summary>The spread (σ of the logarithm) of a gate's total between rounds: Sicbo's Tài/Xỉu 0.23, its doubles 0.35, wider on the long shots.</summary>
    public static double TotalSpread(XengGateFamily family) => family switch
    {
        XengGateFamily.Side => 0.23,
        XengGateFamily.Fruit => 0.35,
        XengGateFamily.LongShot => 0.5,
        _ => throw new ArgumentOutOfRangeException(nameof(family), family, "Not a family."),
    };

    /// <summary>Chips the client draws for one crowd flight of the family: 1, 2, 3 or more (per cent).</summary>
    public static IReadOnlyList<int> Chips(XengGateFamily family) => family switch
    {
        XengGateFamily.Side => [3, 16, 81],
        XengGateFamily.Fruit => [50, 30, 20],
        XengGateFamily.LongShot => [67, 25, 8],
        _ => throw new ArgumentOutOfRangeException(nameof(family), family, "Not a family."),
    };

    /// <summary>The family's crowd flights whose thousands are not 0 — a 1K or 5K chip in them (per cent): Sicbo's 69 and 73.</summary>
    public static int SmallChipShare(XengGateFamily family) => family == XengGateFamily.Side ? 69 : 73;

    /// <summary>The crowd's flights a gate of the family gets a second at the peak: Sicbo's live Tài or Xỉu 2.28, fewer on the pictures, fewer again on the long shots.</summary>
    public static double EntriesASecond(XengGateFamily family) => family switch
    {
        XengGateFamily.Side => 2.28,
        XengGateFamily.Fruit => 0.6,
        XengGateFamily.LongShot => 0.25,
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
}
