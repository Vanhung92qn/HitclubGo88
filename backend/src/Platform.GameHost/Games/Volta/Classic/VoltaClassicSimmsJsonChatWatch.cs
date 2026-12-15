using System.Net.WebSockets;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Chat;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.Volta.Classic;

/// <summary>
/// A MINIGAME zone listening to Volta 313's chat (<see cref="VoltaClassicSimmsJsonChat"/>), from its 1805 to its 1806, its LogOut or its
/// socket's end (the watch disposed either way): the room's new lines wait here, in the order told, until the socket's work loop takes them
/// in the zone's turn. A chat, not a table: nothing replaces what waits. Past <see cref="MaxWaitingLines"/> the oldest waiting line is
/// dropped — the page keeps its newest 30 (VCC:545, 553-555).
/// </summary>
internal sealed class VoltaClassicSimmsJsonChatWatch : IZoneWatch
{
    /// <summary>Lines a zone may have waiting.</summary>
    public const int MaxWaitingLines = 32;

    private readonly VoltaClassicSimmsJsonChat _owner;
    private readonly IZoneWatches _zone;
    private readonly Lock _gate = new();

    // Under _gate.
    private readonly List<(LivestreamChatLine Line, Outgoing[] Frames)> _waiting = [];
    private bool _disposed;

    // 1 while a turn of the work loop is queued for the zone.
    private int _queued;

    public VoltaClassicSimmsJsonChatWatch(VoltaClassicSimmsJsonChat owner, IZoneWatches zone)
    {
        _owner = owner;
        _zone = zone;
        Codec = zone.PushCodec;
    }

    public string Plugin => VoltaClassicSimmsJsonChat.Plugin;

    /// <summary>The frame type the zone logged in with: every line told to it is encoded in it.</summary>
    public WebSocketMessageType Codec { get; }

    /// <summary>The chat: a line of the room, encoded for the zone, waits for its turn.</summary>
    public void Offer(LivestreamChatLine line, Outgoing[] frames)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (_waiting.Count >= MaxWaitingLines)
            {
                _waiting.RemoveAt(0);
            }

            _waiting.Add((line, frames));
        }

        if (Interlocked.Exchange(ref _queued, 1) == 0 && !_zone.Waiting(this))
        {
            // The socket's queue is full, or it is closing: the lines wait for the next one's turn.
            Volatile.Write(ref _queued, 0);
        }
    }

    /// <summary>Work loop, 1805 answered with <paramref name="history"/>: a line waiting that is in it is not told again.</summary>
    public void Told(IReadOnlyList<LivestreamChatLine> history)
    {
        ArgumentNullException.ThrowIfNull(history);
        lock (_gate)
        {
            _waiting.RemoveAll(waiting => history.Contains(waiting.Line));
        }
    }

    public ValueTask<Outgoing[]> TakeAsync(CancellationToken cancellationToken)
    {
        // Before anything is taken: a line told from now on queues another turn.
        Volatile.Write(ref _queued, 0);
        lock (_gate)
        {
            if (_disposed || _waiting.Count == 0)
            {
                return ValueTask.FromResult<Outgoing[]>([]);
            }

            Outgoing[] frames = [.. _waiting.SelectMany(waiting => waiting.Frames)];
            _waiting.Clear();
            return ValueTask.FromResult(frames);
        }
    }

    public void Queued()
    {
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _waiting.Clear();
        }

        _owner.Leave(this);
    }
}
