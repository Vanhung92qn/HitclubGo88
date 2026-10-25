using System.Collections.Concurrent;

namespace Platform.GameHost.Games.XocDia.Classic;

/// <summary>
/// The players whose page lost its socket at a table — never one that left it —, each kept for <see cref="Grace"/> (owner,
/// 2026-10-17). The client closes its own socket whenever its page is shown again (XocDiaFullScreenGameView.ts:412,
/// forceCardGameSocketReconnect) and, logged in again, goes back to the table list unless cmd 100 names a room (<c>lr</c>,
/// :663-675): named in time, it joins that table back, its balance not asked again — a player who bet it all is still at the
/// table whose round pays it. In memory, on this host: a host that stops forgets, and a reconnect that lands on ANOTHER host (a
/// colour switch, a drain) finds no place there — its page goes to the table list, as before: an accepted degradation (lead,
/// 2026-10-17). Its bets are in their round whatever happens.
/// </summary>
internal sealed class XocDiaClassicAway(TimeProvider time)
{
    /// <summary>60 s from the socket's end (owner, 2026-10-17): a page shown again reconnects within a second or two.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(60);

    // Past this many, a remember sweeps the places whose time is up: a player who never comes back is not kept for ever.
    private const int SweepAbove = 1_024;

    private readonly ConcurrentDictionary<long, Place> _away = new();

    /// <summary>The player's socket at <paramref name="table"/> ended without a leave: its place is kept from now.</summary>
    public void Remember(long playerId, int table)
    {
        var now = time.GetUtcNow();
        _away[playerId] = new Place(table, now + Grace);
        if (_away.Count > SweepAbove)
        {
            foreach (var (id, place) in _away)
            {
                if (place.Until <= now)
                {
                    _away.TryRemove(new KeyValuePair<long, Place>(id, place));
                }
            }
        }
    }

    /// <summary>The places kept, their time up or not (the tests' view of the sweep).</summary>
    internal int Count => _away.Count;

    /// <summary>The table whose place the player still has, or null — none, or its time is up (and then forgotten).</summary>
    public int? TableOf(long playerId) => Live(playerId) is { } place ? place.Table : null;

    /// <summary>
    /// A join of <paramref name="table"/> by the player: true when it is the table of its place, in time — the place is used
    /// up. Any join ends the place: a player who goes to another table has left the one it lost.
    /// </summary>
    public bool TakeBack(long playerId, int table) =>
        Live(playerId) is { } place && _away.TryRemove(new KeyValuePair<long, Place>(playerId, place)) && place.Table == table;

    private Place? Live(long playerId)
    {
        if (!_away.TryGetValue(playerId, out var place))
        {
            return null;
        }

        if (place.Until > time.GetUtcNow())
        {
            return place;
        }

        _away.TryRemove(new KeyValuePair<long, Place>(playerId, place));
        return null;
    }

    private readonly record struct Place(int Table, DateTimeOffset Until);
}
