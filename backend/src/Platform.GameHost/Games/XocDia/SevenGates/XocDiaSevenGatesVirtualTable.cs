using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Protocol.XocDia.SevenGates;

namespace Platform.GameHost.Games.XocDia.SevenGates;

/// <summary>
/// A version's virtual table at the six tables (docs/THIET-KE-XOC-DIA.md §12; the owner, 2026-10-16: "bàn ảo như Tứ Linh"): the
/// family's (<see cref="XocDiaVirtualTable"/>) at each of the six tables — the crowd's names the version's gid holds as the table's
/// guests (<c>Crowd:Uses:&lt;gid&gt;</c>: one name in one place at a time; ten regulars a table among them), the table's numbers
/// (<see cref="XocDiaSevenGatesVirtualShape"/>), its chips, the version's gates and the six tables' own salts: nothing of it is Tứ
/// Linh's (owner, 2026-10-17: the two versions are independent). No bet, no row, no ledger entry, no money: what its guests and its crowd
/// bet is told, never written. A guest comes with money drawn from its id and the table (<see cref="GuestMoney"/>), a regular
/// and a standing guest alike. The narrator's loop is its one caller.
/// </summary>
internal sealed class XocDiaSevenGatesVirtualTable : XocDiaVirtualTable
{
    // The six tables' salts: no draw of theirs is one of Tứ Linh's.
    private const ulong SeatSalt = 0x5D5D_C1A5_0000_0002UL;
    private const ulong CrowdSalt = 0x5D5D_C1A5_0000_0003UL;
    private const ulong MoneySalt = 0x5D5D_C1A5_0000_0004UL;
    private const ulong MoneyAngleSalt = 0x5D5D_C1A5_0000_0005UL;
    private const ulong RoomSalt = 0x5D5D_C1A5_0000_0006UL;
    private const ulong SeatRoomSalt = 0x5D5D_C1A5_0000_0009UL;

    private readonly XocDiaSevenGatesOptions _options;

    /// <param name="enabled">
    /// Whether the tables have guests and a crowd: off — or no crowd name set aside for the version's gid
    /// (<c>Crowd:Uses:&lt;gid&gt;</c>, <see cref="CrowdUses"/>) — every table is only its players.
    /// </param>
    /// <param name="uses">What each game takes of the crowd's names (<see cref="CrowdNames"/>): the version's gid's are its guests.</param>
    /// <param name="calendar">The business calendar: the audience's day, and the names' business day.</param>
    /// <param name="knobs">The game's bot settings in force: where they say nothing, the code's (<see cref="XocDiaVirtualTable"/>).</param>
    public XocDiaSevenGatesVirtualTable(XocDiaSevenGatesOptions options, bool enabled, CrowdTimeline uses, BusinessCalendar calendar, IBotKnobs? knobs = null)
        : base((options ?? throw new ArgumentNullException(nameof(options))).GameId, options.Tables.Count, XocDiaSevenGatesWire.SeatsShown, enabled, uses, calendar, knobs)
    {
        if (options.Tables.Count != XocDiaSevenGatesWire.Stakes.Length)
        {
            throw new ArgumentException($"The classic game has {XocDiaSevenGatesWire.Stakes.Length} tables; got {options.Tables.Count}.", nameof(options));
        }

        _options = options;
    }

    /// <summary>
    /// The money a guest comes to <paramref name="table"/> with, drawn from its id: log-normal around the table's median, in
    /// tenths of the stake, within the table's band (<see cref="XocDiaSevenGatesVirtualShape.Of"/>) — whole stakes would heap the
    /// draws on the band's lower edge, fifty of them.
    /// </summary>
    public static long GuestMoney(int table, long nameId)
    {
        var shape = XocDiaSevenGatesVirtualShape.Of(table);
        return Drawn(nameId, MoneySalt, MoneyAngleSalt, shape.MoneyMedian, shape.MoneySpread, shape.LeastMoney, shape.MostMoney, XocDiaSevenGatesWire.Stakes[table] / 10);
    }

    protected override XocDiaRoomShape ShapeOf(int room) => XocDiaSevenGatesVirtualShape.Of(room);

    protected override long SeatNameMoneyOf(int room, long nameId) => GuestMoney(room, nameId);

    protected override long StandingMoneyOf(int room, long nameId) => GuestMoney(room, nameId);

    protected override IReadOnlyList<XocDiaRoomGuests> GuestsAt(DateTimeOffset opens, IReadOnlyList<CrowdIdentity> identities, CrowdTimeline uses, BusinessCalendar calendar) =>
        XocDiaGuests.At(
            opens,
            identities,
            uses,
            calendar,
            _options.GameId,
            _options.Tables.Count,
            _ => (long)XocDiaSevenGatesVirtualShape.RegularsPerTable,
            table => XocDiaSevenGatesVirtualShape.StandingAtPeakOf(table),
            new XocDiaGuestSalts(RoomSalt, SeatRoomSalt));

    protected override XocDiaVirtualRound Plan(
        int room, long roundId, TimeSpan window, IReadOnlyList<XocDiaGuest> guests, double fullness, int seats, long standingPlayersMoney, Func<long, long> moneyOf,
        int seatBetChance) =>
        XocDiaVirtualPlan.ForRound(
            roundId,
            XocDiaSevenGatesVirtualShape.Of(room),
            gate => _options.Takes(gate),
            XocDiaSevenGatesVirtualShape.ChipsOf(_options.Of(room)),
            new XocDiaPlanSalts(SeatSalt, CrowdSalt),
            window,
            XocDiaSevenGatesNarrator.BettingEvery,
            guests,
            fullness,
            seats,
            standingPlayersMoney,
            moneyOf,
            seatBetChance);
}
