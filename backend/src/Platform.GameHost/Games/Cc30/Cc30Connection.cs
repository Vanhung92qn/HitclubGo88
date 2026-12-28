using System.Buffers;
using System.Net.WebSockets;
using System.Threading.Channels;
using Platform.GameHost.Realtime;
using Platform.Protocol.Cc30;

namespace Platform.GameHost.Games.Cc30;

/// <summary>What a cc30 socket does with what its connection has read; <see cref="Cc30Session"/> is the one implementation.</summary>
internal interface ICc30Protocol
{
    /// <summary>A <c>q52</c> request, already acknowledged. On the read loop: it must never wait. Null to read on; otherwise how to close.</summary>
    Closing? OnRequest(Cc30Request request);

    /// <summary>The protocol's own loop, started once the writer runs; it ends once <paramref name="stop"/> is cancelled.</summary>
    Task RunAsync(CancellationToken stop);

    /// <summary>Everything stopped: give up what the protocol holds (its place in the room and in the registry).</summary>
    void Released();
}

/// <summary>
/// The transport of one cc30 WebSocket (docs/HOP-DONG-SICBO.md §3): engine.io v3 and socket.io as the client speaks them.
/// It opens as the live server does — the open packet, the root CONNECT, <c>socket-info</c> with the session id that gives
/// the client its XOR key — answers pings and channel CONNECTs itself on the READ loop, acknowledges every <c>q52</c> before
/// handing it to the protocol, and is the only one sending, on its WRITE loop. A server message is a group of WebSocket
/// messages (a binary event is a text and its attachment, back to back): a group is queued whole or not at all. A client
/// that stops reading is closed, never waited for; a close sends what was queued before it, and cuts off a client that does
/// not answer it within <see cref="SocketConnection.CloseGrace"/>, as the Simms sockets do.
/// GN = Client/assets/_restored_scripts/_chunks_common/game-network.ts.
/// </summary>
internal sealed partial class Cc30Connection
{
    /// <summary>The live server's (docs/HOP-DONG-SICBO.md §3.1): the client pings every 10 s and waits 3 s for the pong.</summary>
    public const int PingIntervalMilliseconds = 10_000;

    public const int PingTimeoutMilliseconds = 3_000;

    /// <summary>The largest message read: a <c>q52</c> attachment's limit, and one byte of engine.io type.</summary>
    public const int MaxMessageBytes = Cc30Decoder.DefaultMaxAttachmentBytes + 1;

    /// <summary>Server message groups waiting for a slow client. Full means it stopped reading: it is disconnected.</summary>
    public const int SendQueueCapacity = 256;

    /// <summary>
    /// Messages a socket may send at once; then <see cref="MessageInterval"/> earns one more. A request is two messages
    /// (its text and its attachment); the client pings every 10 s, joins with a few requests and bets a few times a second
    /// at the most (its bets are debounced, BTGameState.ts:1370-1380).
    /// </summary>
    public const int MessageBurst = 60;

    public static readonly TimeSpan MessageInterval = TimeSpan.FromMilliseconds(100);

    private readonly WebSocket _socket;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly Cc30Decoder _decoder = new();
    private readonly TokenBucket _messages;
    private readonly Channel<Cc30WireMessage[]> _outbox = Channel.CreateBounded<Cc30WireMessage[]>(
        new BoundedChannelOptions(SendQueueCapacity) { SingleReader = true, SingleWriter = false, FullMode = BoundedChannelFullMode.Wait });

    private readonly Lock _sending = new();

    // The channels the client has opened on this socket (docs/HOP-DONG-SICBO.md §3.1), read by any thread.
    private readonly HashSet<string> _namespaces = new(StringComparer.Ordinal);
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _closing;
    private Task _writer = Task.CompletedTask;
    private Task _cutOff = Task.CompletedTask;
    private CancellationTokenSource? _stop;
    private CancellationTokenSource? _closeDone;

    public Cc30Connection(WebSocket socket, string sessionId, TimeProvider time, ILogger logger)
    {
        ArgumentException.ThrowIfNullOrEmpty(sessionId);
        _socket = socket;
        _time = time;
        _logger = logger;
        SessionId = sessionId;
        Key = Cc30Key.FromSessionId(sessionId);
        _messages = new TokenBucket(time, MessageBurst, MessageInterval);
    }

    /// <summary>The engine.io <c>sid</c>, and the <c>sId</c> of <c>socket-info</c>: the key is taken from it.</summary>
    public string SessionId { get; }

    public Cc30Key Key { get; }

    /// <summary>Whether the client has this channel open (a CONNECT answered, no DISCONNECT since). Any thread.</summary>
    public bool HasOpened(string namespaceName)
    {
        lock (_namespaces)
        {
            return _namespaces.Contains(namespaceName);
        }
    }

    public async Task RunAsync(ICc30Protocol protocol, CancellationToken cancellationToken)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var closeDone = new CancellationTokenSource();
        _stop = stop;
        _closeDone = closeDone;

        // The opening as the live server writes it (docs/HOP-DONG-SICBO.md §3.1): the client counts as connected, and its
        // requests go out, only after socket-info (GN:1329-1338).
        Enqueue(
        [
            EngineIo.Open(SessionId, PingIntervalMilliseconds, PingTimeoutMilliseconds),
            SocketIoEncoder.Connect(SocketIoEncoder.Root),
            Cc30Envelope.SocketInfo(SessionId),
        ]);
        _writer = WriteLoopAsync(stop.Token);
        var loop = protocol.RunAsync(stop.Token);
        try
        {
            await ReadLoopAsync(protocol, stop.Token);
        }
        finally
        {
            var cancelled = stop.CancelAsync();
            try
            {
                try
                {
                    await cancelled;
                }
                finally
                {
                    await loop;
                }
            }
            finally
            {
                try
                {
                    CompleteOutbox();
                    await _writer;
                    await closeDone.CancelAsync();
                    await _cutOff;
                }
                finally
                {
                    protocol.Released();
                }
            }
        }
    }

    /// <summary>A server message group, queued whole or not at all; a client that stopped reading is told to close.</summary>
    public Closing? Enqueue(Cc30WireMessage[] group)
    {
        ArgumentNullException.ThrowIfNull(group);
        lock (_sending)
        {
            if (_outbox.Reader.Count >= SendQueueCapacity || !_outbox.Writer.TryWrite(group))
            {
                return Closing.TooSlow;
            }
        }

        return null;
    }

    /// <summary>
    /// Sends what was queued, THEN the close frame; once only. False when a close was already on its way. The client's own
    /// close then ends the read loop; one that does not answer within the grace is cut off.
    /// </summary>
    public async Task<bool> CloseAsync(Closing closing)
    {
        if (Interlocked.Exchange(ref _closing, 1) != 0)
        {
            return false;
        }

        try
        {
            _cutOff = CutOffAfterGraceAsync();
            CompleteOutbox();
            await _writer;
            if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                try
                {
                    await _socket.CloseOutputAsync(closing.Status, closing.Reason, CancellationToken.None);
                }
                catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException)
                {
                    // Already gone, or cut off.
                }
            }
        }
        finally
        {
            _closed.TrySetResult();
        }

        return true;
    }

    private bool IsClosing => Volatile.Read(ref _closing) != 0;

    private async Task CloseOrAwaitAsync(Closing closing)
    {
        if (!await CloseAsync(closing))
        {
            await _closed.Task;
        }
    }

    private async Task ReadLoopAsync(ICc30Protocol protocol, CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(MaxMessageBytes);
        try
        {
            while (_socket.State is WebSocketState.Open or WebSocketState.CloseSent)
            {
                if (await ReceiveAsync(buffer, cancellationToken) is not { } received)
                {
                    return;
                }

                if (IsClosing)
                {
                    // Our close is on its way: read on (and drop) until the client's close or the cut-off.
                    continue;
                }

                Closing? closing;
                try
                {
                    closing = Read(protocol, buffer.AsMemory(0, received.Length), received.Codec);
                }
                catch (Exception ex)
                {
                    Log.HandlerFailed(_logger, ex);
                    closing = Closing.ServerError;
                }

                if (closing is { } close && await CloseAsync(close))
                {
                    return;
                }
            }
        }
        catch (Exception ex) when (ex is WebSocketException or IOException)
        {
            Log.Dropped(_logger, ex.Message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The request ended, or the cut-off.
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>One WebSocket message: the transport's own packets answered here, a request acknowledged and handed on.</summary>
    private Closing? Read(ICc30Protocol protocol, ReadOnlyMemory<byte> bytes, WebSocketMessageType codec)
    {
        if (!_messages.TryTake())
        {
            Log.OverBudget(_logger);
            return Closing.TooManyFrames;
        }

        var input = codec == WebSocketMessageType.Binary ? _decoder.ReadBinary(bytes.Span) : _decoder.ReadText(bytes);
        switch (input)
        {
            case Cc30Ping ping:
                return Enqueue([EngineIo.Pong(ping.Data)]);

            case Cc30AwaitingAttachments:
                return null;

            case Cc30Rejected rejected:
                Log.Rejected(_logger, rejected.Reason);
                return Closing.Malformed;

            case SocketIoPacket { Type: SocketIoPacketType.Connect, Namespace: SocketIoEncoder.Root }:
                // The root is connected by the opening (40 above); a client that asks again is told nothing new.
                return null;

            case SocketIoPacket { Type: SocketIoPacketType.Connect } connect when IsChannel(connect.Namespace):
                lock (_namespaces)
                {
                    _namespaces.Add(connect.Namespace);
                }

                // Answered by namespace alone (GN:1768-1771, 4702); its token is the socket's, checked at the opening.
                return Enqueue([SocketIoEncoder.Connect(connect.Namespace)]);

            case SocketIoPacket { Type: SocketIoPacketType.Disconnect, Namespace: SocketIoEncoder.Root }:
                // The client leaves: socket.close() / disconnect() sends DISCONNECT on its namespace, "41" on the root
                // (GN:4780-4784) — when it logs in again or leaves the game. A goodbye, closed as one.
                return Closing.Normal;

            case SocketIoPacket { Type: SocketIoPacketType.Disconnect } disconnect when IsChannel(disconnect.Namespace):
                lock (_namespaces)
                {
                    _namespaces.Remove(disconnect.Namespace);
                }

                return null;

            case SocketIoPacket packet:
                if (!Cc30Envelope.TryReadRequest(packet, Key, out var request, out var rejection))
                {
                    Log.RejectedPacket(_logger, rejection, packet.Type, packet.Namespace.Length <= 64 ? packet.Namespace : packet.Namespace[..64]);
                    return Closing.Malformed;
                }

                // Acknowledged first: the client marks the message sent on the ack (GN:1463-1467), and resends one that
                // never got it — with the same message id and command id (GN:346-356).
                return Enqueue([SocketIoEncoder.Ack(SocketIoEncoder.Root, packet.Id!.Value)]) ?? protocol.OnRequest(request);

            default:
                Log.Rejected(_logger, Cc30Rejection.NotARequest);
                return Closing.Malformed;
        }
    }

    /// <summary>
    /// A channel the client opens (GN:1535-1552): <c>/p-…</c>, "presence" written "p"; and, at a table of Xì Dách 7994, the player's own,
    /// <c>/private-&lt;user id&gt;</c> (ktNetworkGameState.js:1416-1420), which nothing is sent on. A socket closed for opening it comes back
    /// and opens it again, without end: the table under the client's loading screen, no bet possible.
    /// </summary>
    private static bool IsChannel(string namespaceName) =>
        (namespaceName.StartsWith("/p-", StringComparison.Ordinal) || namespaceName.StartsWith("/private-", StringComparison.Ordinal))
        && namespaceName.Length <= 64;

    private void CompleteOutbox()
    {
        lock (_sending)
        {
            _outbox.Writer.TryComplete();
        }
    }

    private async Task WriteLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var group in _outbox.Reader.ReadAllAsync(cancellationToken))
            {
                foreach (var message in group)
                {
                    await _socket.SendAsync(
                        message.Payload,
                        message.IsBinary ? WebSocketMessageType.Binary : WebSocketMessageType.Text,
                        endOfMessage: true,
                        cancellationToken);
                }
            }
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException)
        {
            // The reader sees the same failure and ends the socket.
        }
    }

    private async Task<Message?> ReceiveAsync(byte[] buffer, CancellationToken cancellationToken)
    {
        var length = 0;
        while (true)
        {
            if (length >= MaxMessageBytes)
            {
                Log.TooBig(_logger);
                await CloseOrAwaitAsync(Closing.FrameTooBig);
                return null;
            }

            var result = await _socket.ReceiveAsync(buffer.AsMemory(length, MaxMessageBytes - length), cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                await CloseOrAwaitAsync(Closing.Normal);
                return null;
            }

            length += result.Count;
            if (result.EndOfMessage)
            {
                return new Message(result.MessageType, length);
            }
        }
    }

    private async Task CutOffAfterGraceAsync()
    {
        var stop = _stop!;
        try
        {
            await Task.Delay(SocketConnection.CloseGrace, _time, _closeDone!.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (_socket.State is WebSocketState.Closed or WebSocketState.Aborted)
        {
            return;
        }

        var cancelled = stop.CancelAsync();
        _socket.Abort();
        await cancelled;
        Log.CutOff(_logger);
    }

    private readonly record struct Message(WebSocketMessageType Codec, int Length);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "A cc30 message could not be handled: the socket is closed with 1011")]
        public static partial void HandlerFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "A cc30 socket broke: {Reason}")]
        public static partial void Dropped(ILogger logger, string reason);

        [LoggerMessage(Level = LogLevel.Information, Message = "A cc30 socket sent more messages than its budget: closed")]
        public static partial void OverBudget(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "A cc30 socket sent what the client never sends ({Reason}): closed")]
        public static partial void Rejected(ILogger logger, Cc30Rejection reason);

        [LoggerMessage(Level = LogLevel.Information, Message = "A cc30 socket sent a socket.io packet that is not a request ({Reason}: type {PacketType} on namespace {Namespace}): closed")]
        public static partial void RejectedPacket(ILogger logger, Cc30Rejection reason, SocketIoPacketType packetType, string @namespace);

        [LoggerMessage(Level = LogLevel.Information, Message = "A cc30 socket sent a message over the size limit: closed")]
        public static partial void TooBig(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "A cc30 socket did not answer its close in time: cut off")]
        public static partial void CutOff(ILogger logger);
    }
}
