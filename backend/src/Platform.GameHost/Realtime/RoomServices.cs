using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;

namespace Platform.GameHost.Realtime;

/// <summary>
/// The card tables of a host as its sockets reach them (seam 3, <c>Tables/Abstractions/RoomGateway.cs</c>; docs/
/// THIET-KE-P6.md §5.9): the rooms a JoinRoom, a LeaveRoom and a room command go to, the seat registry a LogIn of the
/// card-game zone reads where its player stands from (seam 1), and the door a socket on a table server's path is met at.
/// </summary>
/// <remarks>
/// Registered by a host that holds tables. A host that registers none serves no room frame: frame types 3, 4 and 5 are
/// ignored there with one debug line, and its LogIn reads what it read before the tables came.
/// </remarks>
internal sealed record RoomServices(ITableRooms Rooms, ISeatRegistry Registry, ITableDoor Door)
{
    /// <summary>
    /// Whether the host's slot takes new seats now (<see cref="TableHost.TakesNewSeats"/>): a pool's join refused on a host that
    /// takes none, on a wire whose client joins on the socket it has, closes the socket (docs/cong/go88/THIET-KE-BAN-CHOI.md §2, D1),
    /// to reconnect where new seats are taken. A host that does not say takes them.
    /// </summary>
    public Func<bool> TakesNewSeats { get; init; } = static () => true;
}
