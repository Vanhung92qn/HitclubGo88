using Platform.Protocol.XocDia.SevenGates;

namespace Platform.GameHost.Games.XocDia.SevenGates;

/// <summary>
/// The numbers of the six tables' virtual table, by table (docs/HOP-DONG-XOC-DIA.md §11.8 item 5) — 🔴 PROPOSALS: the table
/// ships off, and the owner's numbers come before it is turned on. Guests dense at the small tables, thin at the big; each table
/// twenty regulars so that its eight seats are full at the quietest hour too (owner, 2026-10-16, of Tứ Linh: "ghế không được
/// trống"): a regular's table is drawn from its name, so a table holds about as many as its share — 20, fewer than eight in
/// ~0.01 % of the openings (Poisson(20) ≤ 7), where ten would leave its seats short in a fifth; a guest's money 50–2,000 × the
/// stake, around 200 ×; a seated guest clicking about 3 × the stake, 50 × at the most;
/// the crowd's money at the lock about 150 × the stake on Chẵn and on Lẻ, 12 × on each long-odds gate, at the peak. A click and
/// the crowd's money are whole stakes — the table's chips are 1 / 5 / 10 / 50 / 100 × it (<see cref="XocDiaSevenGatesOptions"/>) — a
/// guest's money tenths of it. The four house rooms (rooms 6 to 9) have no guest yet: their numbers come with their bots (step D of
/// the plan of 2026-12-18, the owner's peaks), which also take the guests from the six players' tables.
/// </summary>
internal static class XocDiaSevenGatesVirtualShape
{
    /// <summary>
    /// The guests of each room at the evening peak, seated or standing, regulars included: the tables of 100, 1K, 5K, 10K, 50K, 100K,
    /// then the house rooms Long, Hổ, Sư, Phụng — none yet.
    /// </summary>
    public static IReadOnlyList<int> GuestsAtPeakByTable { get; } = [40, 36, 32, 28, 25, 22, 0, 0, 0, 0];

    /// <summary>Each players' table's regulars: as many at any hour, whatever its audience.</summary>
    public const int RegularsPerTable = 20;

    /// <summary>A room's regulars: a players' table's <see cref="RegularsPerTable"/>, a house room none yet.</summary>
    public static int RegularsOf(int table) => table < XocDiaSevenGatesWire.FirstHouseRoom ? RegularsPerTable : 0;

    /// <summary>The game's guests at the peak: what <c>Crowd:Uses:&lt;gid&gt;</c>, its seats and its guests together, is sized for.</summary>
    public static int GuestsAtPeak => GuestsAtPeakByTable.Sum();

    /// <summary>The game's seat names, as many at any hour: what <c>Crowd:Uses:&lt;gid&gt;:Seats:Size</c> is set to.</summary>
    public static int SeatNames => Enumerable.Range(0, XocDiaSevenGatesWire.Rooms).Sum(RegularsOf);

    /// <summary>The game's standing guests at the peak: what <c>Crowd:Uses:&lt;gid&gt;:Guests:Size</c> is set to.</summary>
    public static int StandingAtPeak => Enumerable.Range(0, XocDiaSevenGatesWire.Rooms).Sum(StandingAtPeakOf);

    /// <summary>A room's standing guests at the peak: its guests less its regulars.</summary>
    public static int StandingAtPeakOf(int table) => Math.Max(0, GuestsAtPeakByTable[table] - RegularsOf(table));

    /// <summary>A room's stake: a table's own, a house room's <see cref="XocDiaSevenGatesWire.HouseStake"/>.</summary>
    public static long StakeOf(int table)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(table);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(table, XocDiaSevenGatesWire.Rooms);
        return table < XocDiaSevenGatesWire.FirstHouseRoom ? XocDiaSevenGatesWire.Stakes[table] : XocDiaSevenGatesWire.HouseStake;
    }

    /// <summary>The numbers of room <paramref name="table"/> (0 the 100 table … 5 the 100K table, 6 Long … 9 Phụng), from its stake.</summary>
    public static XocDiaRoomShape Of(int table)
    {
        var stake = StakeOf(table);
        var guests = GuestsAtPeakByTable[table];
        return new XocDiaRoomShape(
            GuestsAtPeak: guests,
            SeatNames: RegularsPerTable,
            AudienceShare: 0,
            FlightScale: 0.25 * guests / 35.0,
            EvenOddMedian: 150 * stake,
            EvenOddSpread: 0.5,
            SideMedian: 12 * stake,
            SideSpread: 0.6,
            MoneyMedian: 200 * stake,
            MoneySpread: 0.8,
            LeastMoney: 50 * stake,
            MostMoney: 2_000 * stake,
            SeatAmountMedian: 3 * stake,
            SeatAmountSpread: 1.0,
            SeatAmountMost: 50 * stake,
            SeatLeastMoney: 50 * stake);
    }

    /// <summary>A table's chips as its virtual table clicks them: the table's own, in whole stakes.</summary>
    public static XocDiaVirtualChips ChipsOf(XocDiaSevenGatesTableOptions table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return new XocDiaVirtualChips(table.Chips, table.Stake);
    }
}
