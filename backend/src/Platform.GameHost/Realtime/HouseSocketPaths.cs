using System.Collections.Frozen;
using Platform.GameHost.Games.House;

namespace Platform.GameHost.Realtime;

/// <summary>
/// A path of house rooms only, as its sockets serve it: the games it serves, the zone requests it answers and its server id —
/// the <c>sid</c> its games give (<see cref="HousePath.ServerId"/>).
/// </summary>
internal sealed record HouseSocketPath(string Endpoint, FrozenSet<long> Games, ZoneCommands Commands, long ServerId);

/// <summary>
/// The paths of house rooms only the host serves (docs/HOP-DONG-PHONG-NHA.md §4 — the classic Bầu Cua's <c>ws_bc</c>): each
/// with a table of zone requests of its own — the lobby's, as on a host that holds no card table, with the table list, quick
/// play and a new table of its games answered by them — so no request of the path ever reaches the card tables' lobby, and
/// its sockets never reach a card table (<see cref="SocketSession"/>). Built at startup.
/// </summary>
internal sealed class HouseSocketPaths
{
    private readonly FrozenDictionary<string, HouseSocketPath> _paths;

    private HouseSocketPaths(FrozenDictionary<string, HouseSocketPath> paths) => _paths = paths;

    /// <summary>No path of house rooms only.</summary>
    public static HouseSocketPaths None { get; } = new(FrozenDictionary<string, HouseSocketPath>.Empty);

    /// <summary>The house games' paths, each refused — and so the host stopped at startup — when it is a path the host serves otherwise.</summary>
    /// <param name="served">Every other path the host serves: a house path is none of them.</param>
    public static HouseSocketPaths From(
        HouseRooms houses, BalanceReader balances, RealtimeMetrics metrics, TimeProvider time, IReadOnlySet<string> served)
    {
        ArgumentNullException.ThrowIfNull(houses);
        ArgumentNullException.ThrowIfNull(served);
        var paths = new Dictionary<string, HouseSocketPath>(StringComparer.Ordinal);
        foreach (var path in houses.Paths)
        {
            if (served.Contains(path.Endpoint))
            {
                throw new ArgumentException($"House path {path.Endpoint} is a path the host serves otherwise.", nameof(houses));
            }

            paths.Add(path.Endpoint, new HouseSocketPath(path.Endpoint, path.Games.ToFrozenSet(), ZoneCommands.ForHousePath(balances, metrics, time, houses, path), path.ServerId));
        }

        return new HouseSocketPaths(paths.ToFrozenDictionary(StringComparer.Ordinal));
    }

    /// <summary>The path of house rooms only at <c>/ws/<paramref name="endpoint"/></c>, or none.</summary>
    public HouseSocketPath? Of(string endpoint) => _paths.GetValueOrDefault(endpoint);
}
