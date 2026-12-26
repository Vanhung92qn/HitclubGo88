using System.Net.WebSockets;
using Platform.Core.Identity;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Realtime;

/// <summary>
/// A game a minigame zone watches — Tài Xỉu after its cmd 1005 (docs/THIET-KE-P5.md §4.9): what the game narrates waits in
/// it, and the socket's work loop takes it in its turn, in order with the zone's own requests and replies. One per plugin
/// and zone; the zone's LogOut, a LogIn as another session or the socket's end disposes it.
/// </summary>
internal interface IZoneWatch : IDisposable
{
    /// <summary>The plugin the client names the game by ("taixiuPlugin"): a zone watches each game once.</summary>
    string Plugin { get; }

    /// <summary>
    /// Work loop: what waits for the zone now, encoded in its push codec — the frames narrated since it was last taken, or a
    /// fresh snapshot in their place when the zone fell behind. Empty when nothing waits, and once disposed. The array may be
    /// one every zone of the codec is given: read, never written. A ValueTask: nearly every turn is taken without a wait,
    /// and there is one for every zone at every narration.
    /// </summary>
    ValueTask<Outgoing[]> TakeAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Work loop: the frames the last <see cref="TakeAsync"/> returned were taken by the socket's send queue. Never
    /// called for frames the queue refused — that socket is closing — nor for a take that returned none.
    /// </summary>
    void Queued();
}

/// <summary>A game zone of one socket — the minigame's, or the Dual socket's (docs/HOP-DONG-DUAL.md) — as the games it watches see it.</summary>
internal interface IZoneWatches
{
    /// <summary>The frame type the zone logged in with: what a game pushes there goes in it (C11, docs/THIET-KE-P4.md §2.1).</summary>
    WebSocketMessageType PushCodec { get; }

    /// <summary>Work loop: the zone watches through <paramref name="watch"/> from now on, in place of what it watched of that game.</summary>
    void Watch(IZoneWatch watch);

    /// <summary>
    /// Work loop: the zone stops watching the game the client names <paramref name="plugin"/>, its watch disposed; nothing
    /// when it watches none. For a game the client leaves on the same socket (the Dual socket's 1951, a room changed).
    /// </summary>
    void Unwatch(string plugin);

    /// <summary>Work loop: whether the zone watches the game the client names <paramref name="plugin"/>.</summary>
    bool IsWatching(string plugin);

    /// <summary>
    /// Work loop: what the zone watches the game the client names <paramref name="plugin"/> through now — null when it
    /// does not watch it. For a game that answers a zone it did not just subscribe: through the watch the zone has,
    /// which remembers what that zone was told.
    /// </summary>
    IZoneWatch? Watching(string plugin);

    /// <summary>
    /// Any thread: something waits in <paramref name="watch"/> — queue the work that takes it. False when it could not be
    /// queued (the work queue is full, or the socket closing): never a close for it.
    /// </summary>
    bool Waiting(IZoneWatch watch);
}

/// <summary>
/// A game the minigame zone follows without ever asking for it: its page reads what the zone is told and never says it listens (Siêu Tốc
/// MD5's chat), so the host starts it in the page's place (<see cref="ZoneCommands.Follower"/>).
/// </summary>
internal interface IMiniGameFollower
{
    /// <summary>
    /// Work loop: the minigame zone is <paramref name="session"/>'s — it has just logged in, or the game asked for the zones of its login
    /// (<see cref="SocketRegistry.FollowMiniGame"/>). What the game tells it waits for a later turn; never throws, never waits.
    /// </summary>
    void Reached(Session session, IZoneWatches zone);
}
