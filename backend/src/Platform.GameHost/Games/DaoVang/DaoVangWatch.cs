using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Platform.GameHost.Realtime;
using Platform.Protocol.DaoVang;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.DaoVang;

/// <summary>
/// A minigame zone playing Đào Vàng, from its 1502 to its 1503 (<see cref="IZoneWatch"/>). Its <see cref="Token"/> is what the
/// session's row names as the socket holding it (docs/cong/go88/HOP-DONG-DAO-VANG.md §4): a rock is broken, and the money taken,
/// only by the socket the session was last shown to — so a player who comes back on a new socket takes the session over and the
/// old one can no longer move it.
/// </summary>
/// <remarks>
/// It remembers nothing of the board. A session is one row and every answer is read from it, so the only thing the host pushes
/// of its own accord is the end of a session the clock ran out on, which no request of the zone's is waiting for.
/// </remarks>
internal sealed class DaoVangWatch : IZoneWatch
{
    private readonly DaoVangNarrator _narrator;
    private readonly IZoneWatches _zone;
    private readonly Lock _gate = new();
    private readonly Queue<Outgoing[]> _waiting = new();

    private bool _disposed;

    public DaoVangWatch(DaoVangNarrator narrator, IZoneWatches zone, long playerId)
    {
        _narrator = narrator;
        _zone = zone;
        PlayerId = playerId;
        Codec = zone.PushCodec;
    }

    public string Plugin => DaoVangWire.Plugin;

    public Guid Token { get; } = Guid.NewGuid();

    public long PlayerId { get; }

    public WebSocketMessageType Codec { get; }

    /// <summary>The narrator: a frame for the zone's next turn. Never a close — a zone that cannot queue one reads its session again at its next 1502.</summary>
    public void Offer(params JsonArray[] frames)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _waiting.Enqueue(Encode(Codec, frames));
        }

        _zone.Waiting(this);
    }

    public ValueTask<Outgoing[]> TakeAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_disposed || _waiting.Count == 0)
            {
                return ValueTask.FromResult(Array.Empty<Outgoing>());
            }

            var all = _waiting.SelectMany(frames => frames).ToArray();
            _waiting.Clear();
            return ValueTask.FromResult(all);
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

        _narrator.Forget(this);
    }
}
