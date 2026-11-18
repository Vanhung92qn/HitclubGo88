using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.XocDia;

/// <summary>A room's guests in a round, by the crowd name's id: its seat names — as many at any hour — and its standing guests.</summary>
internal sealed record XocDiaRoomGuests(IReadOnlyList<long> Candidates, IReadOnlyList<long> Standing)
{
    public static readonly XocDiaRoomGuests None = new([], []);
}

/// <summary>The salts a version's guests are placed in its rooms under: its standing guests' and its seat names', its own.</summary>
internal readonly record struct XocDiaGuestSalts(ulong Room, ulong SeatRoom);

/// <summary>
/// Which of the crowd's names are guests of which room of a version in a round (docs/THIET-KE-BOT-CHUNG.md §2.1, §3.1; owner,
/// 2026-10-16: the seated games all virtual, one name in ONE place at a time). The names are those <see cref="CrowdNames"/>
/// holds for the version's game at the round's opening — the same on every host, and never a name another game shows then —
/// each in ONE room for its stay: its <see cref="CrowdUseKind.Seats"/> — as many at any hour — drawn by the rooms' seat shares,
/// its <see cref="CrowdUseKind.Guests"/> — as many as the game is full — by the rooms' standing shares. Pure: the same opening,
/// names, uses and shares give the same guests on every host.
/// </summary>
internal static class XocDiaGuests
{
    /// <summary>
    /// The guests of each of <paramref name="rooms"/> rooms of game <paramref name="gameId"/> in the round that opens at
    /// <paramref name="opensAt"/>, by room index, in the order of <paramref name="identities"/>.
    /// </summary>
    public static IReadOnlyList<XocDiaRoomGuests> At(
        DateTimeOffset opensAt,
        IReadOnlyList<CrowdIdentity> identities,
        CrowdTimeline uses,
        BusinessCalendar calendar,
        long gameId,
        int rooms,
        Func<int, long> seatShare,
        Func<int, long> standingShare,
        XocDiaGuestSalts salts)
    {
        ArgumentNullException.ThrowIfNull(identities);
        ArgumentNullException.ThrowIfNull(uses);
        ArgumentNullException.ThrowIfNull(calendar);
        ArgumentNullException.ThrowIfNull(seatShare);
        ArgumentNullException.ThrowIfNull(standingShare);
        ArgumentOutOfRangeException.ThrowIfLessThan(rooms, 1);
        var seats = Placed(CrowdUseKind.Seats, salts.SeatRoom, seatShare);
        var standing = Placed(CrowdUseKind.Guests, salts.Room, standingShare);
        return [.. Enumerable.Range(0, rooms).Select(room => new XocDiaRoomGuests(seats[room], standing[room]))];

        // The names the game shows now as `kind`, each in the room of its stay, drawn by the rooms' shares.
        List<long>[] Placed(CrowdUseKind kind, ulong salt, Func<int, long> share)
        {
            var placed = Enumerable.Range(0, rooms).Select(_ => new List<long>()).ToArray();
            foreach (var name in CrowdNames.InUse(identities, gameId, kind, opensAt, uses, calendar))
            {
                // Shown now, so within a stay: the room is the stay's, whichever room asks.
                var stay = CrowdNames.Stay(name.Id, opensAt, uses, calendar) ?? throw new InvalidOperationException($"Crowd name {name.Id} is shown with no stay.");
                placed[RoomOf(name.Id, stay.From, salt, rooms, share)].Add(name.Id);
            }

            return placed;
        }
    }

    // The name's room for a stay: drawn by the rooms' shares.
    private static int RoomOf(long nameId, DateTimeOffset stayFrom, ulong salt, int rooms, Func<int, long> share)
    {
        var total = Enumerable.Range(0, rooms).Sum(share);
        var roll = (long)(BotPresence.Mix(BotPresence.Mix((ulong)nameId ^ salt) ^ (ulong)stayFrom.ToUnixTimeSeconds()) % (ulong)total);
        for (var room = 0; room < rooms; room++)
        {
            roll -= share(room);
            if (roll < 0)
            {
                return room;
            }
        }

        throw new InvalidOperationException("The rooms' shares add up to less than the game's guests.");
    }
}
