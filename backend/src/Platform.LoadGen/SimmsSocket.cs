using System.Diagnostics.CodeAnalysis;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Platform.Protocol;

namespace Platform.LoadGen;

/// <summary>Opens a client WebSocket to a path of the gateway (<c>/ws/cardgame?token=…</c>).</summary>
internal delegate Task<WebSocket> SocketConnector(string pathAndQuery, CancellationToken cancellationToken);

/// <summary>
/// One client socket driven the way the web client drives it: every frame in one codec (MessagePack binary frames, or
/// JSON text frames — GameNetworkHandler.ts:120-133), and every frame the server sends read, in order, by one receive
/// loop that never stops reading (a WebSocket answers the server's keep-alive pings only while a receive is pending).
/// </summary>
internal sealed class SimmsSocket : IAsyncDisposable
{
    private const int MaxFrameBytes = 64 * 1024;

    // A socket at rest only ever receives pongs: its buffer starts small and grows for the rare large push. At 64 KB each,
    // 20,000 sockets held 1.3 GB, and the generator's own collections paused the latencies it measures.
    private const int FirstBufferBytes = 4 * 1024;

    private readonly WebSocket _socket;
    private readonly bool _json;
    private readonly Channel<JsonArray> _frames =
        Channel.CreateUnbounded<JsonArray>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });

    // Pongs apart, by id, without a node tree (Heartbeat): they are nearly every frame of a run.
    private readonly Channel<long> _pongs =
        Channel.CreateUnbounded<long>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
    private readonly Action? _undecodable;
    private readonly Task _receiving;
    private volatile bool _ended;
    private FrameObserver? _observer;
    private long[] _kept = [];
    private int _undecoded;

    private SimmsSocket(WebSocket socket, bool json, Action? undecodable)
    {
        _socket = socket;
        _json = json;
        _undecodable = undecodable;
        _receiving = ReceiveLoopAsync();
    }

    /// <summary>The close status the server sent, once the socket ended; null while open or when it was cut off.</summary>
    public WebSocketCloseStatus? CloseStatus => _socket.CloseStatus;

    /// <summary>
    /// Set once the server stopped sending: it closed the socket, or the connection broke. Set BEFORE a reader waiting for a
    /// frame or a pong learns that none will come: a wait that ended so is told from one that ran out of patience by this
    /// alone. (It was the receive loop's task being done, which comes after: a ping whose pong a close cut off was counted
    /// "ping.timeout" — CI on the VPS, 2026-10-11, in a run too short for any patience to run out.)
    /// </summary>
    public bool Ended => _ended;

    /// <summary>
    /// Frames this side could not decode: malformed, or holding more values than a frame of <see cref="MaxFrameBytes"/> can.
    /// A frame the run cannot read is one it measures nothing of: each is told as it happens (OpenAsync's undecodable).
    /// </summary>
    public int Undecoded => Volatile.Read(ref _undecoded);

    /// <param name="undecodable">Called, on the receive loop, for each frame from the server that could not be decoded.</param>
    public static async Task<SimmsSocket> OpenAsync(
        SocketConnector connector, string pathAndQuery, bool json, CancellationToken cancellationToken, Action? undecodable = null)
    {
        ArgumentNullException.ThrowIfNull(connector);
        return new SimmsSocket(await connector(pathAndQuery, cancellationToken), json, undecodable);
    }

    public Task SendAsync(JsonArray frame, CancellationToken cancellationToken) =>
        _json
            ? _socket.SendAsync(WireCodec.EncodeJson(frame), WebSocketMessageType.Text, endOfMessage: true, cancellationToken)
            : _socket.SendAsync(WireCodec.EncodeMessagePack(frame), WebSocketMessageType.Binary, endOfMessage: true, cancellationToken);

    /// <summary>The client's ping, <c>[7, "Simms", id, 0]</c>, in the bytes the client's encoder would send.</summary>
    public Task SendPingAsync(long id, CancellationToken cancellationToken) =>
        _socket.SendAsync(Heartbeat.Ping(id, binary: !_json), _json ? WebSocketMessageType.Text : WebSocketMessageType.Binary, endOfMessage: true, cancellationToken);

    /// <summary>
    /// True once the pong of <paramref name="id"/> arrived, skipping older ones; false when it does not come within
    /// <paramref name="patience"/> or the socket ends first.
    /// </summary>
    public async Task<bool> WaitForPongAsync(long id, TimeSpan patience, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(patience);
        try
        {
            while (await _pongs.Reader.ReadAsync(deadline.Token) != id)
            {
            }

            return true;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (ChannelClosedException)
        {
            return false;
        }
    }

    /// <summary>
    /// The first frame <paramref name="wanted"/> accepts, skipping the others (pushes the run does not look at); null
    /// when it does not come within <paramref name="patience"/> or the socket ends first. Pongs never come here
    /// (<see cref="WaitForPongAsync"/>).
    /// </summary>
    public async Task<JsonArray?> WaitForAsync(Func<JsonArray, bool> wanted, TimeSpan patience, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wanted);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(patience);
        try
        {
            while (true)
            {
                var frame = await _frames.Reader.ReadAsync(deadline.Token);
                if (wanted(frame))
                {
                    return frame;
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (ChannelClosedException)
        {
            return null;
        }
    }

    /// <summary>
    /// A frame already received and queued for <see cref="WaitForAsync"/>, taken without waiting; false when none is. A reader
    /// that acts at a given moment — the Tài Xỉu probe placing a bet on what the room shows — first takes everything that
    /// arrived before it.
    /// </summary>
    public bool TryTake([NotNullWhen(true)] out JsonArray? frame) => _frames.Reader.TryRead(out frame);

    /// <summary>
    /// From now on every extension response (<see cref="ServerFrame"/>) goes to <paramref name="observer"/>, on the receive
    /// loop, and no frame waits for <see cref="WaitForAsync"/> any more: once logged in, a socket's frames are pushes nobody
    /// waits for, and the narrator pushes to every minigame zone that watches Tài Xỉu — kept, 20,000 sockets held millions
    /// of them (P5.5). The few values a run reads come straight off the bytes; no tree is built for a frame read that way.
    /// </summary>
    public void Observe(FrameObserver observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        Volatile.Write(ref _observer, observer);
    }

    /// <summary>
    /// While observed, frames of <paramref name="cmd"/> are ALSO decoded in full and queued for <see cref="WaitForAsync"/>:
    /// the answer to a request a run sends on a socket whose pushes an observer reads — a stake's tile (cmd 313) on a lobby
    /// socket, whose <c>ri</c> the observer's shortcut does not read. Only those: nothing else piles up unread.
    /// </summary>
    public void Keep(long cmd)
    {
        var kept = Volatile.Read(ref _kept);
        if (Array.IndexOf(kept, cmd) < 0)
        {
            Volatile.Write(ref _kept, [.. kept, cmd]);
        }
    }

    /// <summary>Waits until the socket ends (the server closed it, or the connection broke), or the token fires.</summary>
    public Task WhenEndedAsync(CancellationToken cancellationToken) => _receiving.WaitAsync(cancellationToken);

    /// <summary>A normal closure, as a page that goes away sends; waits a little for the server's answer.</summary>
    public async Task CloseAsync()
    {
        try
        {
            using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", patience.Token);
            }

            await _receiving.WaitAsync(patience.Token);
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException)
        {
            // The server or the network got there first: the socket is gone either way.
        }
    }

    public async ValueTask DisposeAsync()
    {
        _socket.Abort();
        _socket.Dispose();
        try
        {
            await _receiving;
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException)
        {
            // Ended by the abort above.
        }
    }

    private async Task ReceiveLoopAsync()
    {
        var buffer = new byte[FirstBufferBytes];
        Exception? failure = null;
        try
        {
            while (true)
            {
                var length = 0;
                ValueWebSocketReceiveResult result;
                do
                {
                    if (length == buffer.Length)
                    {
                        if (buffer.Length == MaxFrameBytes)
                        {
                            throw new InvalidDataException($"A frame from the server is larger than {MaxFrameBytes} bytes.");
                        }

                        Array.Resize(ref buffer, Math.Min(buffer.Length * 2, MaxFrameBytes));
                    }

                    result = await _socket.ReceiveAsync(buffer.AsMemory(length), CancellationToken.None);
                    length += result.Count;
                }
                while (!result.EndOfMessage && result.MessageType != WebSocketMessageType.Close);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }

                var message = buffer.AsMemory(0, length);
                if (Heartbeat.TryReadPong(message, result.MessageType == WebSocketMessageType.Binary, out var pong))
                {
                    _pongs.Writer.TryWrite(pong);
                }
                else if (Volatile.Read(ref _observer) is { } observer)
                {
                    // Off the bytes when the shortcut knows the frame; decoded in full otherwise — where an unreadable
                    // frame is counted — and read from the tree.
                    if (ServerFrame.TryRead(message, result.MessageType == WebSocketMessageType.Binary, out var read)
                        || ServerFrame.TryRead(Decode(message, result.MessageType), out read))
                    {
                        observer(in read);
                        if (Array.IndexOf(Volatile.Read(ref _kept), read.Cmd) >= 0 && Decode(message, result.MessageType) is JsonArray whole)
                        {
                            _frames.Writer.TryWrite(whole);
                        }
                    }
                }
                else if (Decode(message, result.MessageType) is JsonArray frame)
                {
                    _frames.Writer.TryWrite(frame);
                }
            }
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or ObjectDisposedException or InvalidDataException or OperationCanceledException)
        {
            failure = ex;
        }
        finally
        {
            // Ended first; then readers waiting for a frame learn at once that none will come.
            _ended = true;
            _frames.Writer.TryComplete(failure is InvalidDataException ? failure : null);
            _pongs.Writer.TryComplete();
        }
    }

    private JsonNode? Decode(ReadOnlyMemory<byte> bytes, WebSocketMessageType type)
    {
        try
        {
            // The server's frames, not a client's: a Tài Xỉu snapshot (1005) holds ten times the values a client may send
            // (WireCodec.MaxNodes), and read with that limit it was dropped unseen. The bound here is the frame's size: a
            // value takes a byte at least.
            return type == WebSocketMessageType.Binary
                ? WireCodec.DecodeMessagePack(bytes, MaxFrameBytes)
                : WireCodec.DecodeJson(bytes, MaxFrameBytes);
        }
        catch (WireFormatException)
        {
            Interlocked.Increment(ref _undecoded);
            _undecodable?.Invoke();
            return null;
        }
    }
}
