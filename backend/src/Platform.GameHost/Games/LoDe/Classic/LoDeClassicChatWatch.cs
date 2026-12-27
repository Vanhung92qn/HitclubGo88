using System.Net.WebSockets;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Chat;
using Platform.Infrastructure.Games.LoDe;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.LoDe.Classic;

/// <summary>
/// A MINIGAME zone listening to Lô Đề's (302) chat (<see cref="LoDeClassicChat"/>), from its 1105 to its 1106, its LogOut or its socket's
/// end (the watch disposed either way): the room's new lines and tickets wait here, in the order told, until the socket's work loop takes
/// them in the zone's turn. A chat, not a table: nothing replaces what waits. Past <see cref="MaxWaiting"/> the oldest waiting is dropped —
/// the page keeps its newest 30 (CLC:110-113).
/// </summary>
internal sealed class LoDeClassicChatWatch : IZoneWatch
{
    /// <summary>Lines and tickets a zone may have waiting.</summary>
    public const int MaxWaiting = 32;

    private readonly LoDeClassicChat _owner;
    private readonly IZoneWatches _zone;
    private readonly Lock _gate = new();

    // Under _gate. A line is known by itself, a ticket by the record told.
    private readonly List<(LivestreamChatLine? Line, LoDeChatTicket? Ticket, Outgoing[] Frames)> _waiting = [];
    private bool _disposed;

    // 1 while a turn of the work loop is queued for the zone.
    private int _queued;

    public LoDeClassicChatWatch(LoDeClassicChat owner, IZoneWatches zone)
    {
        _owner = owner;
        _zone = zone;
        Codec = zone.PushCodec;
    }

    public string Plugin => LoDeClassicChat.Plugin;

    /// <summary>The frame type the zone logged in with: everything told to it is encoded in it.</summary>
    public WebSocketMessageType Codec { get; }

    /// <summary>The chat: a line of the room or a sale's ticket, encoded for the zone, waits for its turn.</summary>
    public void Offer(LivestreamChatLine? line, LoDeChatTicket? ticket, Outgoing[] frames)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (_waiting.Count >= MaxWaiting)
            {
                _waiting.RemoveAt(0);
            }

            _waiting.Add((line, ticket, frames));
        }

        if (Interlocked.Exchange(ref _queued, 1) == 0 && !_zone.Waiting(this))
        {
            // The socket's queue is full, or it is closing: what waits goes with the next one's turn.
            Volatile.Write(ref _queued, 0);
        }
    }

    /// <summary>Work loop, 1105 answered with this history: a line or a ticket waiting that is in it is not told again.</summary>
    public void Told(IReadOnlyList<LivestreamChatLine> lines, IReadOnlyList<LoDeChatTicket> tickets)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(tickets);
        lock (_gate)
        {
            _waiting.RemoveAll(waiting => waiting.Line is { } line
                ? lines.Contains(line)
                : waiting.Ticket is { } ticket && tickets.Contains(ticket));
        }
    }

    public ValueTask<Outgoing[]> TakeAsync(CancellationToken cancellationToken)
    {
        // Before anything is taken: what is told from now on queues another turn.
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
