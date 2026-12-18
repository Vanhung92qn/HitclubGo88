using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Protocol.XocDia.SevenGates;

namespace Platform.GameHost.Games.XocDia.SevenGates;

/// <summary>
/// A version's virtual table at its ten rooms (docs/cong/go88/HOP-DONG-XOC-DIA.md §4.2; the owner's ticket of 2026-12-18, step D): the
/// family's (<see cref="XocDiaVirtualTable"/>) in the four house rooms — Long, Hổ, Sư, Phụng —, none at the six players' tables
/// (<see cref="XocDiaSevenGatesVirtualShape"/>: their shares are 0). Its guests are the crowd's names the version's gid holds — its row of
/// the bot settings (V802): one name in one place at a time, eight regulars a house room among them —, the room's numbers
/// (<see cref="XocDiaSevenGatesVirtualShape"/>), its chips, the version's gates and the rooms' own salts. No bet, no row, no
/// ledger entry, no money: what its guests and its crowd bet is told, never written. A guest comes with money drawn from its id and
/// the room (<see cref="GuestMoney"/>), a regular and a standing guest alike. The narrator's loop is its one caller.
/// </summary>
internal sealed class XocDiaSevenGatesVirtualTable : XocDiaVirtualTable
{
    // The rooms' salts.
    private const ulong SeatSalt = 0x5D5D_C1A5_0000_0002UL;
    private const ulong CrowdSalt = 0x5D5D_C1A5_0000_0003UL;
    private const ulong MoneySalt = 0x5D5D_C1A5_0000_0004UL;
    private const ulong MoneyAngleSalt = 0x5D5D_C1A5_0000_0005UL;
    private const ulong RoomSalt = 0x5D5D_C1A5_0000_0006UL;
    private const ulong SeatRoomSalt = 0x5D5D_C1A5_0000_0009UL;

    private readonly XocDiaSevenGatesOptions _options;

    /// <param name="enabled">
    /// The version's master switch (<see cref="XocDiaSevenGatesVersion.BotsEnabledKey"/>): off — or no crowd name set aside for the
    /// version's gid in the bot settings (<see cref="CrowdUses"/>) — every room is only its players.
    /// </param>
    /// <param name="uses">What each game takes of the crowd's names (<see cref="CrowdNames"/>): the version's gid's are its guests.</param>
    /// <param name="calendar">The business calendar: the audience's day, and the names' business day.</param>
    /// <param name="knobs">The game's bot settings in force: where they say nothing, the code's (<see cref="XocDiaVirtualTable"/>).</param>
    public XocDiaSevenGatesVirtualTable(XocDiaSevenGatesOptions options, bool enabled, CrowdTimeline uses, BusinessCalendar calendar, IBotKnobs? knobs = null)
        : base((options ?? throw new ArgumentNullException(nameof(options))).GameId, options.Tables.Count, XocDiaSevenGatesWire.SeatsShown, enabled, uses, calendar, knobs)
    {
        if (options.Tables.Count != XocDiaSevenGatesWire.Rooms)
        {
            throw new ArgumentException($"A version has {XocDiaSevenGatesWire.Rooms} rooms; got {options.Tables.Count}.", nameof(options));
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
        return Drawn(nameId, MoneySalt, MoneyAngleSalt, shape.MoneyMedian, shape.MoneySpread, shape.LeastMoney, shape.MostMoney, XocDiaSevenGatesVirtualShape.StakeOf(table) / 10);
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
            table => XocDiaSevenGatesVirtualShape.RegularsOf(table),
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
