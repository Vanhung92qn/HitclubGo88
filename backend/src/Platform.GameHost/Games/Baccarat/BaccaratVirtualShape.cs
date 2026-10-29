using Games.Baccarat;

namespace Platform.GameHost.Games.Baccarat;

/// <summary>Kim Tài's gates as the virtual table draws them: the two even-money sides, and the long shots (the tie, the pairs).</summary>
internal enum BaccaratGateFamily
{
    Side,
    LongShot,
}

/// <summary>
/// The shape Kim Tài's virtual table is drawn to (<see cref="BaccaratVirtualPlan"/>; docs/THIET-KE-BACCARAT.md §4.12). No live
/// Kim Tài table was measured (Q6: "giữ đề xuất"), so this is the agent's proposal, to be tuned once the owner has watched it:
/// each gate takes the live Sicbo table's numbers of the family that bets like it — the same cc30 client and operator, its 18
/// rounds of 2026-10-11 at the evening peak (SicboLiveShape) — Player and Banker those of Tài and Xỉu (even money, the
/// table's bulk), the tie and the pairs those of Sicbo's doubles ("1 ăn 11", the nearest return to the tie's 9 and the
/// pairs' 12); the money of each gate is the proposal's own (<see cref="GateMedians"/>). Per cent figures are weights.
/// </summary>
internal static class BaccaratVirtualShape
{
    /// <summary>The betting window the crowd's rates are measured over: Kim Tài's (RoundSchedule.Approved, 25 s).</summary>
    public static readonly TimeSpan Window = RoundSchedule.Approved.Betting;

    /// <summary>
    /// The count the table shows at its peak: BotAudience's for Kim Tài, 1,000 as Sicbo's (live <c>cp</c> 1,063–1,182 at ~22h;
    /// Kim Tài's was never measured). The table is as full as the audience is of this.
    /// </summary>
    public const int PeakAudience = 1_000;

    /// <summary>
    /// The median of each gate's crowd money at the lock at the peak, gate 1 first, whole coins: Player 52 M and Banker 58 M —
    /// Sicbo's Tài and Xỉu together were ~108 M at its peak, the Banker a little ahead as it wins more often —, the tie ~4 %
    /// of the table, each pair ~1.5 %.
    /// </summary>
    public static readonly IReadOnlyList<long> GateMedians = [52_000_000, 58_000_000, 4_500_000, 1_800_000, 1_800_000];

    /// <summary>
    /// The money ramp: the share of a round's crowd money in by a share of its betting time — Sicbo's live ramp, 10 % of the
    /// time 8 % of the money, 50 % 40 %, 80 % 71 %, 90 % 83 % — straight between the points.
    /// </summary>
    private static readonly (double Time, double Money)[] RampPoints = [(0, 0), (0.1, 0.08), (0.5, 0.40), (0.8, 0.71), (0.9, 0.83), (1, 1)];

    // A seat that bets: its entries a round (lbd items under its id) — Sicbo's seats made 5 over 52 gates, Kim Tài's have five.
    public const int SeatEntriesMedian = 3;
    public const int SeatEntriesMost = 12;

    /// <summary>The spread (σ of the logarithm) of a seat's entries a round: Sicbo's live seats' (p75 twice the median).</summary>
    public static readonly double SeatEntriesSpread = Math.Log(2) / 0.6745;

    /// <summary>The seats that bet in a round: most of them, as Sicbo's live seats (per cent).</summary>
    public const int SeatBetChance = 92;

    /// <summary>Gates in a seat's entry: one 80 %, two 15 %, three 5 % — a side, now and then with the tie or a pair.</summary>
    public static readonly IReadOnlyList<int> SeatGatesAnEntry = [80, 15, 5];

    /// <summary>How often a seat's gate is one it already holds, added to (per cent): a side a seat follows, more than Sicbo's 48 %.</summary>
    public const int SeatAddsToHeld = 55;

    /// <summary>A seat's new gate (per cent), gate 1 first: Player 40, Banker 46, Tie 8, each pair 3.</summary>
    public static readonly IReadOnlyList<int> SeatGateShares = [40, 46, 8, 3, 3];

    /// <summary>What a seat means to put on a side in an entry: 100K — twice Sicbo's 50K, a side being Kim Tài's bulk.</summary>
    public const long SeatSideMedian = 100_000;

    /// <summary>What a seat means to put on the tie or a pair in an entry: 20K.</summary>
    public const long SeatLongShotMedian = 20_000;

    /// <summary>
    /// The spread (σ of the logarithm) of what a seat means to bet: Sicbo's 1.8, wider than the amounts shown because one chip
    /// falls to the chip below what it meant.
    /// </summary>
    public const double SeatAmountSpread = 1.8;

    /// <summary>The most a seat puts on a gate in one entry: 30M, as Sicbo's live seats.</summary>
    public const long SeatAmountMost = 30_000_000;

    /// <summary>Chips the client draws for a seat's amount: one 75 %, two 19 %, three 5 %, four 1 % (Sicbo's live seats).</summary>
    public static readonly IReadOnlyList<int> SeatChips = [75, 19, 5, 1];

    /// <summary>A seat's amounts whose thousands are not 0 (a 1K or 5K chip in it): 1 %, as Sicbo's.</summary>
    public const int SeatSmallChipShare = 1;

    /// <summary>The family of a gate.</summary>
    public static BaccaratGateFamily FamilyOf(Gate gate) => gate switch
    {
        Gate.Player or Gate.Banker => BaccaratGateFamily.Side,
        Gate.Tie or Gate.PlayerPair or Gate.BankerPair => BaccaratGateFamily.LongShot,
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate."),
    };

    /// <summary>The spread (σ of the logarithm) of a gate's total between rounds: Sicbo's Tài/Xỉu 0.23, its doubles 0.35.</summary>
    public static double TotalSpread(BaccaratGateFamily family) => family switch
    {
        BaccaratGateFamily.Side => 0.23,
        BaccaratGateFamily.LongShot => 0.35,
        _ => throw new ArgumentOutOfRangeException(nameof(family), family, "Not a family."),
    };

    /// <summary>
    /// Chips the client draws for one crowd flight of the family: 1, 2, 3, 4, 5 or more (per cent) — Sicbo's live Tài/Xỉu and
    /// doubles, their "6 or more" folded into Kim Tài's five (its <c>maxChipsOnColumn</c>).
    /// </summary>
    public static IReadOnlyList<int> Chips(BaccaratGateFamily family) => family switch
    {
        BaccaratGateFamily.Side => [3, 6, 10, 13, 67],
        BaccaratGateFamily.LongShot => [67, 22, 8, 2, 1],
        _ => throw new ArgumentOutOfRangeException(nameof(family), family, "Not a family."),
    };

    /// <summary>The family's crowd flights whose thousands are not 0 — a 1K or 5K chip in them (per cent): Sicbo's 69 and 73.</summary>
    public static int SmallChipShare(BaccaratGateFamily family) => family switch
    {
        BaccaratGateFamily.Side => 69,
        BaccaratGateFamily.LongShot => 73,
        _ => throw new ArgumentOutOfRangeException(nameof(family), family, "Not a family."),
    };

    /// <summary>
    /// The crowd's flights a gate of <paramref name="family"/> gets a second at the peak, as the live table flew them: Sicbo's
    /// Tài or Xỉu 2.28 (1,827 entries a round, 8 % theirs, over two gates and 32 s), one of its doubles 0.86 (9 % over six).
    /// </summary>
    public static double EntriesASecond(BaccaratGateFamily family) => family switch
    {
        BaccaratGateFamily.Side => 32_886 / 18.0 * 0.08 / 2 / 32,
        BaccaratGateFamily.LongShot => 32_886 / 18.0 * 0.09 / 6 / 32,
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
