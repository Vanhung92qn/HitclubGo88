using Games.Roulette;

namespace Platform.GameHost.Games.Roulette;

/// <summary>Roulette's gates as the virtual table draws them.</summary>
internal enum RouletteGateFamily
{
    /// <summary>Red, black, odd, even, low, high: the table's bulk. On every one, every round.</summary>
    EvenMoney,

    /// <summary>The columns and the dozens. On every one, every round.</summary>
    TwoToOne,

    /// <summary>A single number. On a few each round, leaning to the hot ones.</summary>
    Straight,

    /// <summary>Splits, streets, corners, lines. On a few each round, at random.</summary>
    Inside,
}

/// <summary>
/// The shape Roulette 3D's virtual table is drawn to (<see cref="RouletteVirtualPlan"/>; docs/THIET-KE-ROULETTE.md §4.14). 🔴 No live Roulette table was ever measured: this is the agent's proposal,
/// approved to be watched and tuned by the owner (Q6, 2026-11-01). Each family takes the live Sicbo table's numbers of what bets like it — even money its Tài and Xỉu, the 2:1 bets and the numbers
/// its doubles — and the money is the design's: ~100 M a round at the evening's peak, 55 M on the even-money gates, 15 M on the columns and dozens, 15 M on a few numbers, 15 M on a few inside bets.
/// Per cent figures are weights.
/// </summary>
internal static class RouletteVirtualShape
{
    /// <summary>The betting window the crowd's rates are measured over (RoundSchedule.Approved, 35 s).</summary>
    public static readonly TimeSpan Window = RoundSchedule.Approved.Betting;

    /// <summary>The count the table shows at its peak: BotAudience's for Roulette 3D, 1,000 as Sicbo's. The table is as full as the audience is of this.</summary>
    public const int PeakAudience = 1_000;

    /// <summary>The median of one gate's crowd money at the lock at the peak: 55 M over six even-money gates, 15 M over six 2:1 gates.</summary>
    public const long EvenMoneyMedian = 9_200_000;

    public const long TwoToOneMedian = 2_500_000;

    /// <summary>The median of the crowd's money at the lock at the peak over the numbers it plays, and over the inside bets it plays.</summary>
    public const long StraightsMedian = 15_000_000;

    public const long InsideMedian = 15_000_000;

    /// <summary>How many numbers the crowd is on in a round: 8 to 15 at the peak, fewer in a thinner room.</summary>
    public const int FewestStraights = 8;

    public const int MostStraights = 15;

    /// <summary>How many inside bets the crowd is on in a round, of the 108: 12 to 25 at the peak.</summary>
    public const int FewestInside = 12;

    public const int MostInside = 25;

    /// <summary>How often a number the crowd takes is one of the table's hot ones (per cent).</summary>
    public const int HotChance = 40;

    /// <summary>The money ramp: Sicbo's live ramp, 10 % of the time 8 % of the money, 50 % 40 %, 80 % 71 %, 90 % 83 %, straight between the points. Bets end 5 s before the close on the client.</summary>
    private static readonly (double Time, double Money)[] RampPoints = [(0, 0), (0.1, 0.08), (0.5, 0.40), (0.8, 0.71), (0.9, 0.83), (1, 1)];

    // A seat that bets: its entries a round.
    public const int SeatEntriesMedian = 3;
    public const int SeatEntriesMost = 12;

    /// <summary>The spread (σ of the logarithm) of a seat's entries a round: Sicbo's live seats' (p75 twice the median).</summary>
    public static readonly double SeatEntriesSpread = Math.Log(2) / 0.6745;

    /// <summary>The seats that bet in a round: most of them, as Sicbo's live seats (per cent).</summary>
    public const int SeatBetChance = 92;

    /// <summary>Gates in a seat's entry: one 80 %, two 15 %, three 5 %.</summary>
    public static readonly IReadOnlyList<int> SeatGatesAnEntry = [80, 15, 5];

    /// <summary>How often a seat's gate is one it already holds, added to (per cent).</summary>
    public const int SeatAddsToHeld = 45;

    /// <summary>A seat's new gate by family (per cent), <see cref="RouletteGateFamily"/>'s order: outside 60 (even money 42, 2:1 18), inside 40 (a number most, 28; the others 12).</summary>
    public static readonly IReadOnlyList<int> SeatFamilyShares = [42, 18, 28, 12];

    /// <summary>What a seat means to put on a gate of the family in an entry.</summary>
    public static long SeatMedian(RouletteGateFamily family) => family switch
    {
        RouletteGateFamily.EvenMoney => 100_000,
        RouletteGateFamily.TwoToOne => 50_000,
        RouletteGateFamily.Straight => 10_000,
        RouletteGateFamily.Inside => 20_000,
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
    public static RouletteGateFamily FamilyOf(int gateId) => Gates.Of(gateId).Group switch
    {
        GateGroup.RedBlack or GateGroup.OddEven or GateGroup.LowHigh => RouletteGateFamily.EvenMoney,
        GateGroup.Column or GateGroup.Dozen => RouletteGateFamily.TwoToOne,
        GateGroup.Straight => RouletteGateFamily.Straight,
        _ => RouletteGateFamily.Inside,
    };

    /// <summary>The spread (σ of the logarithm) of a gate's total between rounds: Sicbo's Tài/Xỉu 0.23, its doubles 0.35, wider where the crowd is on few gates.</summary>
    public static double TotalSpread(RouletteGateFamily family) => family switch
    {
        RouletteGateFamily.EvenMoney => 0.23,
        RouletteGateFamily.TwoToOne => 0.35,
        RouletteGateFamily.Straight or RouletteGateFamily.Inside => 0.5,
        _ => throw new ArgumentOutOfRangeException(nameof(family), family, "Not a family."),
    };

    /// <summary>Chips the client draws for one crowd flight of the family: 1, 2, 3 or more (per cent), <c>maxChipsOnColumn</c> being 3 here.</summary>
    public static IReadOnlyList<int> Chips(RouletteGateFamily family) => family switch
    {
        RouletteGateFamily.EvenMoney => [3, 16, 81],
        RouletteGateFamily.TwoToOne => [50, 30, 20],
        RouletteGateFamily.Straight or RouletteGateFamily.Inside => [67, 25, 8],
        _ => throw new ArgumentOutOfRangeException(nameof(family), family, "Not a family."),
    };

    /// <summary>The family's crowd flights whose thousands are not 0 — a 1K or 5K chip in them (per cent): Sicbo's 69 and 73.</summary>
    public static int SmallChipShare(RouletteGateFamily family) => family == RouletteGateFamily.EvenMoney ? 69 : 73;

    /// <summary>The crowd's flights a gate of the family gets a second at the peak: Sicbo's live Tài or Xỉu 2.28, one of its doubles 0.86, a number or an inside bet here about two a round.</summary>
    public static double EntriesASecond(RouletteGateFamily family) => family switch
    {
        RouletteGateFamily.EvenMoney => 2.28,
        RouletteGateFamily.TwoToOne => 0.86,
        RouletteGateFamily.Straight or RouletteGateFamily.Inside => 0.09,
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
