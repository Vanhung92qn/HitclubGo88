using System.Net.WebSockets;
using Platform.GameHost.Realtime;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.Live.GenerationB;

/// <summary>
/// A minigame zone whose LOBBY ICON follows a gen-B Live game (10003 / 10004, docs/cong/go88/HOP-DONG-LIVE.md §4): from the lobby's 10001 to
/// its 10002, the zone's LogOut or its socket's end (the watch disposed either way). A watch of STATE, not of frames: the narrator only says
/// something changed (<see cref="Tell"/>) — a new round, a result, the switch —, and the zone's turn builds ONE frame from where the game
/// stands at that instant (<see cref="ILiveGenerationBNarrator.LobbyFrame"/>; the time left read then). Nothing waits here, so a zone never
/// falls behind: a turn that could not be queued is the next change's. A frame the same as the last one sent is not sent again — Xóc Đĩa
/// Live's icon reads the maintenance alone, which changes only with the switch.
/// </summary>
/// <remarks>Its key in the zone, <see cref="Plugin"/>, is never on the wire: it keeps the icon's watch apart from the game's own.</remarks>
internal sealed class LiveGenerationBLobbyWatch : IZoneWatch
{
    private readonly ILiveGenerationBNarrator _narrator;
    private readonly IZoneWatches _zone;

    // 1 when the game changed since the last turn took a frame; the zone starts so: its first turn tells where the game stands.
    private int _changed = 1;

    // 1 while a turn of the work loop is queued for the zone.
    private int _queued;

    // 1 once disposed.
    private int _disposed;

    // The work loop's own: the last frame taken, as sent.
    private Outgoing[]? _last;

    public LiveGenerationBLobbyWatch(ILiveGenerationBNarrator narrator, IZoneWatches zone)
    {
        _narrator = narrator;
        _zone = zone;
        Codec = zone.PushCodec;
        Plugin = KeyOf(narrator.Plugin);
    }

    /// <summary>The zone's key of this watch: the game's plugin and the place it is watched from — not a name the client sends.</summary>
    public string Plugin { get; }

    /// <summary>The frame type the zone logged in with: everything told to it is encoded in it.</summary>
    public WebSocketMessageType Codec { get; }

    /// <summary>The key of the lobby watch of the game named <paramref name="plugin"/>.</summary>
    public static string KeyOf(string plugin) => plugin + "@lobby";

    /// <summary>Any thread: the game changed — the zone's next turn tells it where the game stands.</summary>
    public void Tell()
    {
        if (Volatile.Read(ref _disposed) == 1)
        {
            return;
        }

        Volatile.Write(ref _changed, 1);
        if (Interlocked.Exchange(ref _queued, 1) == 0 && !_zone.Waiting(this))
        {
            // The socket's queue is full, or it is closing: the change stays marked, for the next one to bring.
            Volatile.Write(ref _queued, 0);
        }
    }

    /// <summary>
    /// Work loop, the zone's 10001 again: its next turn tells where the game stands even if the icon was told that last — the client redraws
    /// its icon from it.
    /// </summary>
    public void TellAfresh()
    {
        _last = null;
        Tell();
    }

    public ValueTask<Outgoing[]> TakeAsync(CancellationToken cancellationToken)
    {
        // Before anything is taken: a change from now on queues another turn.
        Volatile.Write(ref _queued, 0);
        if (Volatile.Read(ref _disposed) == 1 || Interlocked.Exchange(ref _changed, 0) == 0)
        {
            return ValueTask.FromResult<Outgoing[]>([]);
        }

        // Nothing to tell yet (no table told, the game open): the narrator's first telling marks the zone again.
        if (_narrator.LobbyFrame(Codec) is not { } frame || (_last is { } last && Same(last, frame)))
        {
            return ValueTask.FromResult<Outgoing[]>([]);
        }

        _last = frame;
        return ValueTask.FromResult(frame);
    }

    public void Queued()
    {
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _narrator.LeaveLobby(this);
        }
    }

    private static bool Same(Outgoing[] left, Outgoing[] right) =>
        left.Length == right.Length && left.Zip(right).All(pair => pair.First.Bytes.AsSpan().SequenceEqual(pair.Second.Bytes));
}
