using Platform.GameHost.Games.Bots;
using Platform.Protocol.XocDia.SevenGates;

namespace Platform.GameHost.Games.XocDia.SevenGates;

/// <summary>
/// The numbers of 2009's virtual table, by room (docs/cong/go88/HOP-DONG-XOC-DIA.md §4.2; the owner's ticket of 2026-12-18, step D):
/// guests in the four house rooms alone — the six players' tables are their players only, as on Hitclub (0/9, 1/9). Each house room's
/// people at the evening peak are the owner's count off Hitclub's list (Q-B1: Long 18, Hổ 10, Sư 12, Phụng 567), its
/// <see cref="RegularsPerHouseRoom"/> regulars there at any hour among them: what the game's bot settings size (its row of
/// game.bot_game_settings, V802), each room a share of them. The money and the crowd's chips are 🔴 PROPOSALS, as Tứ Linh's
/// (owner, 2026-10-15) — Long, Hổ and Sư its small rooms', Phụng its Hoàng Kim Long's: the big room. A click and the crowd's money are
/// whole thousands (the house rooms' chips, <see cref="XocDiaSevenGatesWire.HouseChips"/>), a guest's money whole hundreds.
/// </summary>
internal static class XocDiaSevenGatesVirtualShape
{
    /// <summary>
    /// The people of each room at the evening peak, seated or standing, regulars included: the six players' tables none, then the house
    /// rooms Long, Hổ, Sư, Phụng — the owner's count (Q-B1, 2026-12-18).
    /// </summary>
    public static IReadOnlyList<int> GuestsAtPeakByTable { get; } = [0, 0, 0, 0, 0, 0, 18, 10, 12, 567];

    /// <summary>
    /// A house room's regulars — the game's seat names, as many at any hour —: its eight seats' worth. A name's room is drawn from its id,
    /// so a room holds about this many, give or take: at Hổ's peak (10 people) about one round in five has an empty seat, at its quietest
    /// (8 regulars and under one standing) about three in eight. More "Ghế" on the page "Bot & bàn ảo" fills them, every room alike.
    /// </summary>
    public const int RegularsPerHouseRoom = 8;

    /// <summary>A room's regulars: a house room's <see cref="RegularsPerHouseRoom"/>, a players' table none.</summary>
    public static int RegularsOf(int table) => IsHouseRoom(table) ? RegularsPerHouseRoom : 0;

    /// <summary>The game's people at the peak: what its bot settings' seats and guests are sized for.</summary>
    public static int GuestsAtPeak => GuestsAtPeakByTable.Sum();

    /// <summary>The game's seat names, as many at any hour: its bot settings' <c>seats_size</c> (32).</summary>
    public static int SeatNames => Enumerable.Range(0, XocDiaSevenGatesWire.Rooms).Sum(RegularsOf);

    /// <summary>The game's standing guests at the peak: its bot settings' <c>guests_size</c> (575).</summary>
    public static int StandingAtPeak => Enumerable.Range(0, XocDiaSevenGatesWire.Rooms).Sum(StandingAtPeakOf);

    /// <summary>A room's standing guests at the peak: its people less its regulars.</summary>
    public static int StandingAtPeakOf(int table) => Math.Max(0, GuestsAtPeakByTable[table] - RegularsOf(table));

    /// <summary>A room's stake: a table's own, a house room's <see cref="XocDiaSevenGatesWire.HouseStake"/>.</summary>
    public static long StakeOf(int table)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(table);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(table, XocDiaSevenGatesWire.Rooms);
        return table < XocDiaSevenGatesWire.FirstHouseRoom ? XocDiaSevenGatesWire.Stakes[table] : XocDiaSevenGatesWire.HouseStake;
    }

    /// <summary>
    /// The numbers of room <paramref name="table"/> (0 the 100 table … 5 the 100K table, 6 Long … 9 Phụng). A players' table has no
    /// guest — its shares are 0, no name is ever placed there —: its numbers are a small house room's, never drawn with.
    /// </summary>
    public static XocDiaRoomShape Of(int table)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(table);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(table, XocDiaSevenGatesWire.Rooms);
        return table == XocDiaSevenGatesWire.RoomOf(XocDiaSevenGatesHouse.Phoenix) ? Phoenix : Small(GuestsAtPeakByTable[table]);
    }

    /// <summary>A table's chips as its virtual table clicks them: the table's own, in whole stakes.</summary>
    public static XocDiaVirtualChips ChipsOf(XocDiaSevenGatesTableOptions table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return new XocDiaVirtualChips(table.Chips, table.Stake);
    }

    private static bool IsHouseRoom(int table) => table >= XocDiaSevenGatesWire.FirstHouseRoom && table < XocDiaSevenGatesWire.Rooms;

    // Long, Hổ, Sư: Tứ Linh's small rooms (35 people at the peak), their crowd in proportion to the room's people — guests of 1–20 million,
    // around 4; a seated guest clicking about 100 thousand, 5 million at the most; Chẵn and Lẻ some 350 thousand a person at the lock, a
    // long-odds gate 43 thousand (Tứ Linh's 12 and 1.5 million over 35).
    private static XocDiaRoomShape Small(int people) => new(
        GuestsAtPeak: people,
        SeatNames: RegularsPerHouseRoom,
        AudienceShare: 0,
        FlightScale: 0.25 * people / 35.0,
        EvenOddMedian: 350_000L * people,
        EvenOddSpread: 0.5,
        SideMedian: 43_000L * people,
        SideSpread: 0.6,
        MoneyMedian: 4_000_000,
        MoneySpread: 0.8,
        LeastMoney: 1_000_000,
        MostMoney: 20_000_000,
        SeatAmountMedian: 100_000,
        SeatAmountSpread: 1.0,
        SeatAmountMost: 5_000_000,
        SeatLeastMoney: 1_000_000);

    // Phụng, the big room — the jackpot's, as Hoàng Kim Long was Tứ Linh's, with its numbers: guests of 5 to 200 million, around 50 — its
    // eight seats the richest of some 560, 100–200 million —; a seated guest clicking about 2 million, 50 at the most; Chẵn and Lẻ 150 million
    // a gate at the lock, the other gates 50.
    private static readonly XocDiaRoomShape Phoenix = new(
        GuestsAtPeak: GuestsAtPeakByTable[XocDiaSevenGatesWire.RoomOf(XocDiaSevenGatesHouse.Phoenix)],
        SeatNames: RegularsPerHouseRoom,
        AudienceShare: 0,
        FlightScale: 1.0,
        EvenOddMedian: 150_000_000,
        EvenOddSpread: 0.2,
        SideMedian: 50_000_000,
        SideSpread: 0.45,
        MoneyMedian: 50_000_000,
        MoneySpread: 0.75,
        LeastMoney: 5_000_000,
        MostMoney: BotSeats.MaxSeatMoney,
        SeatAmountMedian: 2_000_000,
        SeatAmountSpread: 1.0,
        SeatAmountMost: 50_000_000,
        SeatLeastMoney: 100_000_000);
}
