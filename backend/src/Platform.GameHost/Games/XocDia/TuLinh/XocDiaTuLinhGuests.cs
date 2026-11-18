using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.XocDia;
using Platform.Protocol.XocDia.TuLinh;

namespace Platform.GameHost.Games.XocDia.TuLinh;

/// <summary>
/// Which of the crowd's names are guests of which Tứ Linh room in a round (docs/THIET-KE-BOT-CHUNG.md §2.1, §3.1; owner,
/// 2026-10-16: the seated games all virtual, one name in ONE place at a time). The names are those <see cref="CrowdNames"/>
/// holds for game 14 at the round's opening — the same on every host, and never a name another game shows then — each in ONE
/// room for its stay:
/// <list type="bullet">
/// <item>its <see cref="CrowdUseKind.Seats"/> — as many at any hour — drawn by the rooms' <see cref="XocDiaRoomShape.SeatNames"/>:
///   Hoàng Kim Long's are its seat candidates, so that its seats hold 100–200 million whenever it is quiet (seat source (b) of
///   §3.1: one spread of guests leaves its eighth seat below 100 million in 94 % of the quiet rounds); a small room's are its
///   regulars, so that its eight seats are full at the quietest hour too (owner, 2026-10-16: "ghế không được trống");</item>
/// <item>its <see cref="CrowdUseKind.Guests"/> — as many as the room is full — stand in the four rooms, drawn by the rooms'
///   shares of the standing guests at the peak: <see cref="XocDiaRoomShape.GuestsAtPeak"/> less the room's seat names.</item>
/// </list>
/// The seats are the room's richest (<see cref="XocDiaTuLinhVirtualTable"/>). Pure: the same opening, names and uses give the same
/// guests on every host.
/// </summary>
internal static class XocDiaTuLinhGuests
{
    private const ulong RoomSalt = 0x5D5D_200A_0000_0006UL;
    private const ulong SeatRoomSalt = 0x5D5D_200A_0000_0009UL;

    /// <summary>The guests of every room in the round that opens at <paramref name="opensAt"/>, in the order of <paramref name="identities"/>.</summary>
    public static IReadOnlyDictionary<XocDiaTuLinhRoom, XocDiaRoomGuests> At(
        DateTimeOffset opensAt, IReadOnlyList<CrowdIdentity> identities, CrowdTimeline uses, BusinessCalendar calendar)
    {
        var rooms = XocDiaGuests.At(
            opensAt,
            identities,
            uses,
            calendar,
            XocDiaTuLinhWire.GameId,
            XocDiaTuLinhOptions.AllRooms.Count,
            room => XocDiaTuLinhVirtualShape.Of((XocDiaTuLinhRoom)room).SeatNames,
            room => StandingAtPeak((XocDiaTuLinhRoom)room),
            new XocDiaGuestSalts(RoomSalt, SeatRoomSalt));
        return XocDiaTuLinhOptions.AllRooms.ToDictionary(room => room, room => rooms[(int)room]);
    }

    /// <summary>A room's standing guests at the peak: its guests at the peak less its seat names.</summary>
    public static long StandingAtPeak(XocDiaTuLinhRoom room) =>
        Math.Max(0, XocDiaTuLinhVirtualShape.Of(room).GuestsAtPeak - XocDiaTuLinhVirtualShape.Of(room).SeatNames);
}
