using Games.Keno;

namespace Platform.GameHost.Games.Keno;

/// <summary>Keno's side gates as the virtual table draws them.</summary>
internal enum KenoGateFamily
{
    /// <summary>Tài, Xỉu, Chẵn, Lẻ (1:1.95): the table's bulk. On every one, every round.</summary>
    Side,

    /// <summary>Rồng, Hổ, Trên, Dưới, Giữa, Mộc, Thủy, Hỏa and the four pairs (1:2.1 to 1:4.9). On every one, every round.</summary>
    Middle,

    /// <summary>Điểm 205, Hòa, Kim, Thổ (1:9.4 to 1:78). On a few each round.</summary>
    LongShot,
}

/// <summary>
/// The shape Keno's virtual table is drawn to (<see cref="KenoVirtualPlan"/>; docs/THIET-KE-KENO.md §4.14). 🔴 No live Keno table was ever
/// measured: this is the agent's proposal, approved to be watched and tuned by the owner ("duyệt theo đề xuất", 2026-11-05), as Roulette's. Each
/// family takes the live Sicbo table's numbers of what bets like it — the side gates its Tài and Xỉu, the middle gates its totals, the long shots
/// its triples — and the money is the design's: ~55 M a round at the evening's peak, 37 M on the four side gates, 15 M on the twelve middle ones,
/// 3 M on a few long shots; and the crowd's tickets of 6 and 8 numbers for the "soi số" boxes (40 and 25 a round at the peak). Per cent figures
/// are weights.
/// </summary>
internal static class KenoVirtualShape
{
    /// <summary>The betting window the crowd's rates are measured over (RoundSchedule.Approved, 35 s).</summary>
    public static readonly TimeSpan Window = RoundSchedule.Approved.Betting;

    /// <summary>The count the table shows at its peak: BotAudience's for Keno, 1,000 as Sicbo's and Roulette's. The table is as full as the audience is of this.</summary>
    public const int PeakAudience = 1_000;

    /// <summary>The median of one gate's crowd money at the lock at the peak: 37 M over the four side gates, 15 M over the twelve middle ones.</summary>
    public const long SideMedian = 9_200_000;

    public const long MiddleMedian = 1_250_000;

    /// <summary>The median of the crowd's money at the lock at the peak over the long shots it plays.</summary>
    public const long LongShotsMedian = 3_000_000;

    /// <summary>How many of the four long shots the crowd is on in a round: 2 to 4 at the peak, fewer in a thinner room.</summary>
    public const int FewestLongShots = 2;

    public const int MostLongShots = 4;

    /// <summary>The crowd's tickets of six and of eight numbers a round at the peak: what the "soi số" boxes count (<c>hn</c>).</summary>
    public const int SixTicketsMedian = 40;

    public const int EightTicketsMedian = 25;

    /// <summary>The spread (σ of the logarithm) of the crowd's tickets between rounds.</summary>
    public const double TicketsSpread = 0.35;

    /// <summary>How often a number of a crowd ticket is one of the table's hot balls (per cent): people play the hot ones.</summary>
    public const int HotChance = 40;

    /// <summary>What a crowd ticket costs, whole coins, by weight: mostly the smallest steps.</summary>
    public static readonly IReadOnlyList<(long Amount, int Weight)> TicketAmounts =
        [(10_000, 50), (20_000, 20), (50_000, 18), (100_000, 8), (200_000, 3), (500_000, 1)];

    /// <summary>The money ramp: Sicbo's live ramp, 10 % of the time 8 % of the money, 50 % 40 %, 80 % 71 %, 90 % 83 %, straight between the points.</summary>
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

    /// <summary>A seat's new gate by family (per cent), <see cref="KenoGateFamily"/>'s order: the side gates most, the long shots now and then.</summary>
    public static readonly IReadOnlyList<int> SeatFamilyShares = [60, 34, 6];

    /// <summary>What a seat means to put on a gate of the family in an entry.</summary>
    public static long SeatMedian(KenoGateFamily family) => family switch
    {
        KenoGateFamily.Side => 100_000,
        KenoGateFamily.Middle => 50_000,
        KenoGateFamily.LongShot => 20_000,
        _ => throw new ArgumentOutOfRangeException(nameof(family), family, "Not a family."),
    };

    /// <summary>The spread (σ of the logarithm) of what a seat means to bet: Sicbo's 1.8, wider than the amounts shown because one chip falls to the chip below what it meant.</summary>
    public const double SeatAmountSpread = 1.8;

    /// <summary>The most a seat puts on a gate in one entry: 30 M, as Sicbo's live seats.</summary>
    public const long SeatAmountMost = 30_000_000;

    /// <summary>Chips the client draws for a seat's amount: one 75 %, two 19 %, three 5 %, four 1 % — Sicbo's live seats'.</summary>
    public static readonly IReadOnlyList<int> SeatChips = [75, 19, 5, 1];

    /// <summary>A seat's amounts whose thousands are not 0 (a 1K or 5K chip in it): 1 %, as Sicbo's.</summary>
    public const int SeatSmallChipShare = 1;

    /// <summary>The family of a side gate.</summary>
    public static KenoGateFamily FamilyOf(int gateId) => Gates.Of(gateId) switch
    {
        GateKind.Tai or GateKind.Xiu or GateKind.Even or GateKind.Odd => KenoGateFamily.Side,
        GateKind.Exact205 or GateKind.DragonTigerTie or GateKind.Metal or GateKind.Earth => KenoGateFamily.LongShot,
        _ => KenoGateFamily.Middle,
    };

    /// <summary>The other side of a pair a person backs one side of (Tài/Xỉu, Chẵn/Lẻ, Rồng/Hổ, Trên/Dưới); 0 for any other gate.</summary>
    public static int OtherSide(int gateId) => gateId switch
    {
        1 => 2,
        2 => 1,
        10 => 11,
        11 => 10,
        4 => 5,
        5 => 4,
        7 => 8,
        8 => 7,
        _ => 0,
    };

    /// <summary>The spread (σ of the logarithm) of a gate's total between rounds: Sicbo's Tài/Xỉu 0.23, its totals 0.35, wider where the crowd is on few gates.</summary>
    public static double TotalSpread(KenoGateFamily family) => family switch
    {
        KenoGateFamily.Side => 0.23,
        KenoGateFamily.Middle => 0.35,
        KenoGateFamily.LongShot => 0.5,
        _ => throw new ArgumentOutOfRangeException(nameof(family), family, "Not a family."),
    };

    /// <summary>Chips the client draws for one crowd flight of the family: 1, 2, 3, 4, 5, 6 or more (per cent) — Sicbo's live Tài/Xỉu, totals and triples.</summary>
    public static IReadOnlyList<int> Chips(KenoGateFamily family) => family switch
    {
        KenoGateFamily.Side => [3, 6, 10, 13, 13, 54],
        KenoGateFamily.Middle => [30, 26, 19, 13, 7, 6],
        KenoGateFamily.LongShot => [47, 28, 14, 7, 3, 1],
        _ => throw new ArgumentOutOfRangeException(nameof(family), family, "Not a family."),
    };

    /// <summary>The family's crowd flights whose thousands are not 0 — a 1K or 5K chip in them (per cent): Sicbo's 69, 71 and 78.</summary>
    public static int SmallChipShare(KenoGateFamily family) => family switch
    {
        KenoGateFamily.Side => 69,
        KenoGateFamily.Middle => 71,
        KenoGateFamily.LongShot => 78,
        _ => throw new ArgumentOutOfRangeException(nameof(family), family, "Not a family."),
    };

    /// <summary>The crowd's flights a gate of the family gets a second at the peak: Sicbo's live Tài or Xỉu 2.28; a middle gate 0.6; a long shot a few a round.</summary>
    public static double EntriesASecond(KenoGateFamily family) => family switch
    {
        KenoGateFamily.Side => 2.28,
        KenoGateFamily.Middle => 0.6,
        KenoGateFamily.LongShot => 0.12,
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
