using Games.XocDia;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Sicbo;

namespace Platform.GameHost.Games.XocDia;

/// <summary>
/// The two kinds of gate a virtual table's crowd bets, each shaped as the Sicbo live table's nearest family was measured
/// (<see cref="SicboLiveShape"/>, owner 2026-10-15: "dùng số của anh + nhịp Sicbo"): Chẵn and Lẻ, even money, as Sicbo's
/// Tài and Xỉu; the long-odds gates — 4 Đỏ, 3 Đỏ, 3 Trắng, 4 Trắng, Sấp Đôi — as its single faces.
/// </summary>
internal enum XocDiaGateFamily
{
    EvenOdd,
    Side,
}

/// <summary>
/// What a room's — or a table's — virtual table shows at the evening peak: each version's numbers (Tứ Linh's, owner 2026-10-15,
/// docs/THIET-KE-XOC-DIA.md §4.12–§4.13). A table less full (the audience's day: <see cref="BotAudience"/>) shows its guests, its
/// crowd's money and its flights in proportion.
/// </summary>
/// <param name="GuestsAtPeak">
/// The guests in the room at the peak, seated or standing — its <paramref name="SeatNames"/> among them: the room's share of the
/// game's guests.
/// </param>
/// <param name="SeatNames">
/// The guests the room holds as many of at any hour, whatever its audience — the crowd's seat names its game holds
/// (<c>Crowd:Uses:{gid}:Seats</c>), the room's share of them — so that the eight seats are full at the quietest hour too (owner,
/// 2026-10-16: "ghế không được trống"). Tứ Linh's: Hoàng Kim Long's seat candidates, of 100–200 million; a small room's regulars.
/// </param>
/// <param name="AudienceShare">The room's share of the game's audience, a count only.</param>
/// <param name="FlightScale">The room's crowd flights a second against Sicbo's live table's, at the same fullness.</param>
/// <param name="EvenOddMedian">A Chẵn or Lẻ gate's crowd money at the lock, its median between rounds.</param>
/// <param name="EvenOddSpread">The spread (σ of the logarithm) of it between rounds.</param>
/// <param name="SideMedian">Each long-odds gate's crowd money at the lock, its median.</param>
/// <param name="SideSpread">The spread of it.</param>
/// <param name="MoneyMedian">What a guest comes to the room with, its median over the guests.</param>
/// <param name="MoneySpread">The spread of it: the richest few of the room are the seated "đại gia".</param>
/// <param name="LeastMoney">The least a guest holds: its first draw is never lower, nor do its bets take it lower.</param>
/// <param name="MostMoney">The most a guest holds: its first draw is never higher, nor do its wins take it higher.</param>
/// <param name="SeatAmountMedian">What a seated guest means to click on a gate, its median: its chip is the largest not above it.</param>
/// <param name="SeatAmountSpread">The spread of it.</param>
/// <param name="SeatAmountMost">The most a seated guest means to click at once.</param>
/// <param name="SeatLeastMoney">
/// The least a seated guest holds: its bets never take it lower. Hoàng Kim Long's seats are 100–200 million (owner, 2026-10-15);
/// a small room's, its guests' band.
/// </param>
internal sealed record XocDiaRoomShape(
    int GuestsAtPeak,
    int SeatNames,
    double AudienceShare,
    double FlightScale,
    long EvenOddMedian,
    double EvenOddSpread,
    long SideMedian,
    double SideSpread,
    long MoneyMedian,
    double MoneySpread,
    long LeastMoney,
    long MostMoney,
    long SeatAmountMedian,
    double SeatAmountSpread,
    long SeatAmountMost,
    long SeatLeastMoney)
{
    /// <summary>A gate's crowd money at the lock, its median and spread, by its family.</summary>
    public (long Median, double Spread) CrowdOf(XocDiaGateFamily family) =>
        family == XocDiaGateFamily.EvenOdd ? (EvenOddMedian, EvenOddSpread) : (SideMedian, SideSpread);
}

/// <summary>
/// The rhythm every version's virtual crowd bets in: the Sicbo live table's (<see cref="SicboLiveShape"/>: 18 rounds measured at
/// its evening peak), whatever the version's numbers (<see cref="XocDiaRoomShape"/>).
/// </summary>
internal static class XocDiaVirtualRhythm
{
    /// <summary>The family of gate <paramref name="eid"/>.</summary>
    public static XocDiaGateFamily FamilyOf(int eid) => Gates.Of(eid) is Gate.Even or Gate.Odd ? XocDiaGateFamily.EvenOdd : XocDiaGateFamily.Side;

    /// <summary>The Sicbo family whose live numbers a family of the family is drawn with.</summary>
    public static GateFamily LiveFamilyOf(XocDiaGateFamily family) =>
        family == XocDiaGateFamily.EvenOdd ? GateFamily.TaiXiu : GateFamily.SingleFace;

    /// <summary>The share of a round's crowd money in by <paramref name="time"/>, a share of its betting time: the live ramp.</summary>
    public static double Ramp(double time) => SicboLiveShape.Ramp(time);

    /// <summary>
    /// The crowd's flights a gate of <paramref name="family"/> gets a second at the peak, in a room as busy as the live table:
    /// two thirds of the live rate, as Sicbo's virtual table flies (<see cref="SicboVirtualPlan.FlightShare"/>).
    /// </summary>
    public static double FlightsASecond(XocDiaGateFamily family) => SicboVirtualPlan.FlightShare * SicboLiveShape.EntriesASecond(LiveFamilyOf(family));

    /// <summary>A seated guest bets in this many rounds of a hundred: the live seats'.</summary>
    public static int SeatBetChance => SicboLiveShape.SeatBetChance;

    /// <summary>A seated guest's clicks a round, their median: the live seats' entries.</summary>
    public static int SeatEntriesMedian => SicboLiveShape.SeatEntriesMedian;

    /// <summary>The most clicks a seated guest makes a round.</summary>
    public static int SeatEntriesMost => SicboLiveShape.SeatEntriesMost;

    /// <summary>The spread of a seated guest's clicks a round.</summary>
    public static double SeatEntriesSpread => SicboLiveShape.SeatEntriesSpread;

    /// <summary>How often a seated guest clicks a gate it already holds (per cent): the live seats'.</summary>
    public static int SeatAddsToHeld => SicboLiveShape.SeatAddsToHeld;

    /// <summary>
    /// How often a seated guest's new gate is Chẵn or Lẻ (per cent). Not measured: Xóc Đĩa is played on Chẵn and Lẻ above all,
    /// the long odds now and then.
    /// </summary>
    public const int SeatEvenOddShare = 75;
}

/// <summary>
/// A version's chips as its virtual table clicks them: <see cref="Click"/> the largest chip not above what is meant (the smallest
/// below it), <see cref="Unit"/> what its sums are whole multiples of.
/// </summary>
internal sealed record XocDiaVirtualChips(IReadOnlyList<long> Chips, long Unit)
{
    /// <summary>The chip a click of <paramref name="wanted"/> is: the largest not above it, the smallest below them all.</summary>
    public long Click(long wanted)
    {
        for (var i = Chips.Count - 1; i >= 0; i--)
        {
            if (wanted >= Chips[i])
            {
                return Chips[i];
            }
        }

        return Chips[0];
    }
}
