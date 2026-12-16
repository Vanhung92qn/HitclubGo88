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
/// guest's money tenths of it. Its game's own: no
/// number here is Tứ Linh's, nor read from it.
/// </summary>
internal static class XocDiaSevenGatesVirtualShape
{
    /// <summary>The guests of each table at the evening peak, seated or standing, regulars included: 100, 1K, 5K, 10K, 50K, 100K.</summary>
    public static IReadOnlyList<int> GuestsAtPeakByTable { get; } = [40, 36, 32, 28, 25, 22];

    /// <summary>Each table's regulars: as many at any hour, whatever its audience.</summary>
    public const int RegularsPerTable = 20;

    /// <summary>The game's guests at the peak: what <c>Crowd:Uses:&lt;gid&gt;</c>, its seats and its guests together, is sized for.</summary>
    public static int GuestsAtPeak => GuestsAtPeakByTable.Sum();

    /// <summary>The game's seat names, as many at any hour: what <c>Crowd:Uses:&lt;gid&gt;:Seats:Size</c> is set to.</summary>
    public static int SeatNames => RegularsPerTable * XocDiaSevenGatesWire.Stakes.Length;

    /// <summary>The game's standing guests at the peak: what <c>Crowd:Uses:&lt;gid&gt;:Guests:Size</c> is set to.</summary>
    public static int StandingAtPeak => Enumerable.Range(0, XocDiaSevenGatesWire.Stakes.Length).Sum(StandingAtPeakOf);

    /// <summary>A table's standing guests at the peak: its guests less its regulars.</summary>
    public static int StandingAtPeakOf(int table) => Math.Max(0, GuestsAtPeakByTable[table] - RegularsPerTable);

    /// <summary>The numbers of table <paramref name="table"/> (0 the 100 table … 5 the 100K table), from its stake.</summary>
    public static XocDiaRoomShape Of(int table)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(table);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(table, XocDiaSevenGatesWire.Stakes.Length);
        var stake = XocDiaSevenGatesWire.Stakes[table];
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
