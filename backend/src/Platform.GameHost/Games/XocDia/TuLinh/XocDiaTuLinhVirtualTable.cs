using Games.XocDia;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.XocDia;
using Platform.Protocol.XocDia.TuLinh;

namespace Platform.GameHost.Games.XocDia.TuLinh;

/// <summary>
/// Tứ Linh's virtual table (owner, 2026-10-15: "bàn ảo như Sicbo", docs/THIET-KE-XOC-DIA.md §4.12): the family's
/// (<see cref="XocDiaVirtualTable"/>) in each of the four rooms — crowd names game 14 holds as the room's guests
/// (<see cref="XocDiaTuLinhGuests"/>: a name in one place at a time; the room's seat names among them), the owner's numbers of the
/// room (<see cref="XocDiaTuLinhVirtualShape"/>), Tứ Linh's chips and salts (<see cref="XocDiaTuLinhVirtualPlan"/>). A guest
/// comes with money drawn from its id and the room (<see cref="InitialMoney"/>, <see cref="SeatNameMoney"/>): Hoàng Kim Long's
/// seat candidates of the seats' band, its standing guests below its seats.
/// The narrator's loop is its one caller.
/// </summary>
internal sealed class XocDiaTuLinhVirtualTable : XocDiaVirtualTable
{
    /// <summary>The seats a room shows beside its player's own: the client seats eight (XocDiaTuLinhGameView.ts:1729-1775).</summary>
    public const int Seats = XocDiaTuLinhSeating.Seats;

    private const ulong MoneySalt = 0x5D5D_303E_0000_0004UL;
    private const ulong MoneyAngleSalt = 0x5D5D_303E_0000_0005UL;
    private const ulong CandidateSalt = 0x5D5D_303E_0000_0007UL;
    private const ulong CandidateAngleSalt = 0x5D5D_303E_0000_0008UL;

    private readonly XocDiaTuLinhOptions _options;

    /// <param name="enabled">
    /// Whether the rooms have guests and a crowd: off — or no crowd name set aside for game 14 (<c>Crowd:Uses:14</c>,
    /// <see cref="CrowdUses"/>) — every room is only its players.
    /// </param>
    /// <param name="uses">What each game takes of the crowd's names (<see cref="CrowdNames"/>): game 14's are its guests.</param>
    /// <param name="calendar">The business calendar: the audience's day, and the names' business day.</param>
    /// <param name="knobs">The game's bot settings in force: where they say nothing, the code's (<see cref="XocDiaVirtualTable"/>).</param>
    public XocDiaTuLinhVirtualTable(XocDiaTuLinhOptions options, bool enabled, CrowdTimeline uses, BusinessCalendar calendar, IBotKnobs? knobs = null)
        : base(XocDiaTuLinhWire.GameId, XocDiaTuLinhOptions.AllRooms.Count, Seats, enabled, uses, calendar, knobs)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <summary>
    /// The money a standing guest comes to <paramref name="room"/> with, drawn from its id: log-normal around the room's median,
    /// in whole thousands, within the room's bounds — at Hoàng Kim Long below its seats (<see cref="XocDiaRoomShape.SeatLeastMoney"/>):
    /// nobody standing is richer than a seat.
    /// </summary>
    public static long InitialMoney(XocDiaTuLinhRoom room, long nameId)
    {
        var shape = XocDiaTuLinhVirtualShape.Of(room);
        var most = room == XocDiaTuLinhRoom.HoangKimLong ? shape.SeatLeastMoney - XocDiaTuLinhChips.Smallest : shape.MostMoney;
        return Drawn(nameId, MoneySalt, MoneyAngleSalt, shape.MoneyMedian, shape.MoneySpread, shape.LeastMoney, most, XocDiaTuLinhChips.Smallest);
    }

    /// <summary>
    /// The money one of Hoàng Kim Long's seat candidates comes with, drawn from its id: log-normal around
    /// <see cref="XocDiaTuLinhVirtualShape.CandidateMedian"/>, in whole thousands, within the seats' band — 100–200 million.
    /// </summary>
    public static long CandidateMoney(long nameId)
    {
        var shape = XocDiaTuLinhVirtualShape.Of(XocDiaTuLinhRoom.HoangKimLong);
        return Drawn(
            nameId,
            CandidateSalt,
            CandidateAngleSalt,
            XocDiaTuLinhVirtualShape.CandidateMedian,
            XocDiaTuLinhVirtualShape.CandidateSpread,
            shape.SeatLeastMoney,
            shape.MostMoney,
            XocDiaTuLinhChips.Smallest);
    }

    /// <summary>
    /// The money one of <paramref name="room"/>'s seat names comes with (<see cref="XocDiaRoomShape.SeatNames"/>): Hoàng Kim Long's
    /// candidates the seats' band (<see cref="CandidateMoney"/>), a small room's regulars the room's own (<see cref="InitialMoney"/>).
    /// </summary>
    public static long SeatNameMoney(XocDiaTuLinhRoom room, long nameId) =>
        room == XocDiaTuLinhRoom.HoangKimLong ? CandidateMoney(nameId) : InitialMoney(room, nameId);

    /// <summary>A new round of <paramref name="room"/> (<see cref="XocDiaVirtualTable.Begin"/>).</summary>
    public void Begin(XocDiaTuLinhRoom room, XocDiaRoundRecord round, DateTimeOffset now, IReadOnlyCollection<XocDiaPerson> players) =>
        Begin((int)room, round, now, players);

    /// <summary>The guests in <paramref name="room"/> now, the richest first (ties: the lower id): who sits, who stands.</summary>
    public IReadOnlyList<XocDiaGuestMoney> Guests(XocDiaTuLinhRoom room) => Guests((int)room);

    /// <summary>The frames of round <paramref name="round"/> over by <paramref name="now"/> and not told yet: told now.</summary>
    public XocDiaShownBets Take(XocDiaTuLinhRoom room, XocDiaRoundRecord round, DateTimeOffset now) => Take((int)room, round, now);

    /// <summary>Betting is over: every frame of the round counted, told or not.</summary>
    public XocDiaShownBets Close(XocDiaTuLinhRoom room, long roundId) => Close((int)room, roundId);

    /// <summary>The room's money by gate: the players' (<paramref name="players"/>, read) and what the virtual table counted.</summary>
    public IReadOnlyDictionary<int, long> Totals(XocDiaTuLinhRoom room, IReadOnlyDictionary<int, long> players) => Totals((int)room, players);

    /// <summary>The guests' clicks of round <paramref name="roundId"/> counted so far, by guest and gate.</summary>
    public IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>> Stakes(XocDiaTuLinhRoom room, long roundId) => Stakes((int)room, roundId);

    /// <summary>Round <paramref name="round"/> is paid: the guests' outcomes, once (<see cref="XocDiaVirtualTable.Paid"/>).</summary>
    public IReadOnlyList<PlayerOutcome> Paid(XocDiaTuLinhRoom room, XocDiaRoundRecord round) => Paid((int)room, round);

    /// <summary>Round <paramref name="roundId"/> was refunded: each guest gets its stakes back. Once a round.</summary>
    public void Refunded(XocDiaTuLinhRoom room, long roundId) => Refunded((int)room, roundId);

    /// <summary>A guest's money in <paramref name="room"/> now; null when it is not there.</summary>
    public long? MoneyOf(XocDiaTuLinhRoom room, long guestId) => MoneyOf((int)room, guestId);

    /// <summary>Everything round <paramref name="roundId"/>'s plan bets in <paramref name="room"/>, told or not (<see cref="XocDiaVirtualTable.Planned"/>).</summary>
    public XocDiaPlannedBets Planned(XocDiaTuLinhRoom room, long roundId) => Planned((int)room, roundId);

    protected override XocDiaRoomShape ShapeOf(int room) => XocDiaTuLinhVirtualShape.Of((XocDiaTuLinhRoom)room);

    protected override long SeatNameMoneyOf(int room, long nameId) => SeatNameMoney((XocDiaTuLinhRoom)room, nameId);

    protected override long StandingMoneyOf(int room, long nameId) => InitialMoney((XocDiaTuLinhRoom)room, nameId);

    protected override IReadOnlyList<XocDiaRoomGuests> GuestsAt(DateTimeOffset opens, IReadOnlyList<CrowdIdentity> identities, CrowdTimeline uses, BusinessCalendar calendar)
    {
        var rooms = XocDiaTuLinhGuests.At(opens, identities, uses, calendar);
        return [.. XocDiaTuLinhOptions.AllRooms.Select(room => rooms[room])];
    }

    protected override XocDiaVirtualRound Plan(
        int room, long roundId, TimeSpan window, IReadOnlyList<XocDiaGuest> guests, double fullness, int seats, long standingPlayersMoney, Func<long, long> moneyOf,
        int seatBetChance) =>
        XocDiaTuLinhVirtualPlan.ForRound(
            roundId,
            (XocDiaTuLinhRoom)room,
            _options.Of((XocDiaTuLinhRoom)room),
            window,
            XocDiaTuLinhNarrator.BettingEvery,
            guests,
            fullness,
            seats,
            standingPlayersMoney,
            moneyOf,
            seatBetChance);
}
