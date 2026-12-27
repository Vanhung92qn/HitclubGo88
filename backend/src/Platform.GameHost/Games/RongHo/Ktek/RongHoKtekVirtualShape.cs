using Games.RongHo.Ktek;

namespace Platform.GameHost.Games.RongHo.Ktek;

/// <summary>
/// The 3919 board's gates as the virtual table draws them, by what they pay: the two even-money sides, the tie, and the
/// three side-bet families on one card alone.
/// </summary>
internal enum RongHoKtekGateFamily
{
    /// <summary>Rồng and Hổ: 1 ăn 2, the table's bulk.</summary>
    Main,

    /// <summary>Hòa: 1 ăn 16.</summary>
    Tie,

    /// <summary>The four colour gates: 1 ăn 1.95.</summary>
    Colour,

    /// <summary>The four Tài/Xỉu gates: 1 ăn 2.1.</summary>
    HighLow,

    /// <summary>The eight suit gates: 1 ăn 3.9.</summary>
    Suit,
}

/// <summary>
/// The shape the 3919 virtual table is drawn to (<see cref="RongHoKtekVirtualPlan"/>;
/// docs/cong/go88/HOP-DONG-RONG-HO-3919.md §8). No live table of THIS bundle was measured, so the money and the counts are a
/// proposal, to be tuned once the owner has watched it. It is not invented out of nothing:
/// <list type="bullet">
/// <item>the money ramp and the entries a bettor puts down in a round are the measured Rồng Hổ table's
///   (<see cref="RongHoLiveShape"/>, 28 rounds of 2026-10-15) — the same game, the same client family;</item>
/// <item>each gate family takes the live Sicbo table's rates of the family that bets like it (SicboLiveShape, its 18 rounds
///   of 2026-10-11 at the evening peak): Rồng and Hổ those of Tài and Xỉu, the tie those of Sicbo's triple, and the side
///   gates those of its doubles.</item>
/// </list>
/// Per cent figures are weights.
/// </summary>
internal static class RongHoKtekVirtualShape
{
    /// <summary>The betting window the crowd's rates are measured over: this bundle's (17 s).</summary>
    public static readonly TimeSpan Window = RongHoKtekPhases.Schedule.Betting;

    /// <summary>
    /// The count the table shows at its peak: BotAudience's for 2507, 1,000 as Sicbo's (live <c>cp</c> 1,063–1,182 at ~22h).
    /// The table is as full as the audience is of this.
    /// </summary>
    public const int PeakAudience = 1_000;

    /// <summary>
    /// The median of each gate's crowd money at the lock at the peak, gate 1 first, whole coins: Rồng and Hổ 42 M each —
    /// Sicbo's Tài and Xỉu together were ~108 M at its peak, and this table's betting window is shorter — the tie 4 M, each
    /// colour gate 4.5 M, each Tài/Xỉu gate 3.8 M and each suit gate 1.1 M. 🔴 Rồng and Hổ carry the SAME money: unlike
    /// Baccarat's Banker the two sides of Rồng Hổ pay alike and win alike, so nothing draws the crowd to one of them.
    /// </summary>
    public static readonly IReadOnlyList<long> GateMedians =
    [
        42_000_000, 42_000_000, 4_000_000,
        4_500_000, 4_500_000, 4_500_000, 4_500_000,
        3_800_000, 3_800_000, 3_800_000, 3_800_000,
        1_100_000, 1_100_000, 1_100_000, 1_100_000, 1_100_000, 1_100_000, 1_100_000, 1_100_000,
    ];

    // A seat that bets: its entries a round (lbd items under its id). The measured Rồng Hổ table's bettors put down 2 to 6.
    public const int SeatEntriesMedian = 4;
    public const int SeatEntriesMost = 20;

    /// <summary>The spread (σ of the logarithm) of a seat's entries a round: the measured table's (p75 twice the median).</summary>
    public static readonly double SeatEntriesSpread = Math.Log(2) / 0.6745;

    /// <summary>The seats that bet in a round: most of them, as Sicbo's live seats (per cent).</summary>
    public const int SeatBetChance = 92;

    /// <summary>Gates in a seat's entry: one 78 %, two 16 %, three 6 % — a side, now and then with a side bet of its own.</summary>
    public static readonly IReadOnlyList<int> SeatGatesAnEntry = [78, 16, 6];

    /// <summary>How often a seat's gate is one it already holds, added to (per cent): a side a seat follows.</summary>
    public const int SeatAddsToHeld = 55;

    /// <summary>
    /// A seat's new gate (per cent), gate 1 first: Rồng 27, Hổ 27, Hòa 6, each colour gate 5, each Tài/Xỉu gate 4, each suit
    /// gate 1.75 — written as sevenths of a per cent so the nineteen add to 100.
    /// </summary>
    public static readonly IReadOnlyList<int> SeatGateShares =
    [
        2_700, 2_700, 600,
        500, 500, 500, 500,
        400, 400, 400, 400,
        175, 175, 175, 175, 175, 175, 175, 175,
    ];

    /// <summary>What a seat means to put on Rồng or Hổ in an entry: 100K — twice Sicbo's 50K, a side being this table's bulk.</summary>
    public const long SeatMainMedian = 100_000;

    /// <summary>What a seat means to put on a side gate or the tie in an entry: 20K.</summary>
    public const long SeatSideMedian = 20_000;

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
    public static RongHoKtekGateFamily FamilyOf(RongHoKtekGate gate) => gate switch
    {
        RongHoKtekGate.Dragon or RongHoKtekGate.Tiger => RongHoKtekGateFamily.Main,
        RongHoKtekGate.Tie => RongHoKtekGateFamily.Tie,
        RongHoKtekGate.DragonBlack or RongHoKtekGate.DragonRed or RongHoKtekGate.TigerBlack or RongHoKtekGate.TigerRed
            => RongHoKtekGateFamily.Colour,
        RongHoKtekGate.DragonHigh or RongHoKtekGate.DragonLow or RongHoKtekGate.TigerHigh or RongHoKtekGate.TigerLow
            => RongHoKtekGateFamily.HighLow,
        _ => RongHoKtekGateFamily.Suit,
    };

    /// <summary>What a seat means to put on a gate of <paramref name="family"/> in an entry.</summary>
    public static long SeatMedian(RongHoKtekGateFamily family) =>
        family == RongHoKtekGateFamily.Main ? SeatMainMedian : SeatSideMedian;

    /// <summary>The spread (σ of the logarithm) of a gate's total between rounds: Sicbo's Tài/Xỉu 0.23, its doubles 0.35.</summary>
    public static double TotalSpread(RongHoKtekGateFamily family) => family switch
    {
        RongHoKtekGateFamily.Main => 0.23,
        RongHoKtekGateFamily.Tie => 0.40,
        _ => 0.35,
    };

    /// <summary>
    /// Chips the client draws for one crowd flight of the family: 1, 2, 3 or 4 and more (per cent) — Sicbo's live Tài/Xỉu and
    /// doubles, their longer flights folded into this bundle's four (Config3919.js:32 <c>maxChip</c>).
    /// </summary>
    public static IReadOnlyList<int> Chips(RongHoKtekGateFamily family) => family switch
    {
        RongHoKtekGateFamily.Main => [3, 6, 10, 81],
        _ => [67, 22, 8, 3],
    };

    /// <summary>The family's crowd flights whose thousands are not 0 — a 1K or 5K chip in them (per cent): Sicbo's 69 and 73.</summary>
    public static int SmallChipShare(RongHoKtekGateFamily family) =>
        family == RongHoKtekGateFamily.Main ? 69 : 73;

    /// <summary>
    /// The crowd's flights a gate of <paramref name="family"/> gets a second at the peak, as the live Sicbo table flew them:
    /// its Tài or Xỉu 2.28 a second (1,827 entries a round, 8 % theirs, over two gates and 32 s), one of its doubles 0.86
    /// (9 % over six). The tie and the side gates take the doubles' rate, the suit gates half of it: they are the board's
    /// longest shots.
    /// </summary>
    public static double EntriesASecond(RongHoKtekGateFamily family) => family switch
    {
        RongHoKtekGateFamily.Main => 32_886 / 18.0 * 0.08 / 2 / 32,
        RongHoKtekGateFamily.Suit => 32_886 / 18.0 * 0.09 / 6 / 32 / 2,
        _ => 32_886 / 18.0 * 0.09 / 6 / 32,
    };

    /// <summary>The share of a round's crowd money in by <paramref name="time"/>, a share of its betting time (0 to 1): the measured table's ramp.</summary>
    public static double Ramp(double time)
    {
        var at = Math.Clamp(time, 0, 1);
        double low = 0;
        double high = 1;
        for (var step = 0; step < 40; step++)
        {
            var middle = (low + high) / 2;
            if (RongHoLiveShape.TimeOf(middle) < at)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }

        return (low + high) / 2;
    }
}
