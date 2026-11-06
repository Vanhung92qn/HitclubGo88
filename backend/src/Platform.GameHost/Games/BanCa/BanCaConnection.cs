using System.Buffers;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Platform.GameHost.Realtime;
using Platform.Protocol;
using Platform.Protocol.BanCa;

namespace Platform.GameHost.Games.BanCa;

/// <summary>What a Bắn Cá socket does with what its connection reads: the lobby, a desk, or a refusal.</summary>
internal interface IBanCaProtocol
{
    /// <summary>A frame other than the ping, on the READ loop: it must never wait. Null to read on; otherwise how to close.</summary>
    Closing? OnRequest(BanCaRequest request);

    /// <summary>The protocol's own loop, started once the writer runs; it ends once <paramref name="stop"/> is cancelled.</summary>
    Task RunAsync(CancellationToken stop);

    /// <summary>Everything stopped: give up what the protocol holds.</summary>
    void Released();
}

/// <summary>
/// The transport of one Bắn Cá WebSocket (docs/HOP-DONG-BAN-CA.md §2): binary MessagePack frames <c>{requestId, content}</c>
/// both ways, through the platform's one codec (<see cref="WireCodec"/>). It answers the client's ping (3999, every 2 s, a
/// pong within 3 s or the client reconnects: gfNetworkSocket.ts:162-190) itself on the READ loop — never behind a money call
/// — and is the only one sending, on its WRITE loop. A client that stops reading is closed, never waited for; a close sends
/// what was queued before it (a 3000 or 2019 the client must read before the socket ends, docs §2.4), and cuts off a client
/// that does not answer it within <see cref="SocketConnection.CloseGrace"/>, as the cc30 sockets do (Cc30Connection).
/// </summary>
internal sealed partial class BanCaConnection
{
    /// <summary>The client's frames are small maps; a laser's list of fish (2014) the largest. Room to spare, no more.</summary>
    public const int MaxMessageBytes = 16 * 1024;

    /// <summary>Frames waiting for a slow client. Full means it stopped reading: it is disconnected.</summary>
    public const int SendQueueCapacity = 256;

    /// <summary>
    /// Frames a socket may send at once; then <see cref="FrameInterval"/> earns one more. The client at its fastest fires every
    /// 0.15 s, hits as often and pings every 2 s (~15 frames a second): this closes floods, never play. Each command's own
    /// budget (2005 by the room's fire rate) drops frames instead (docs/THIET-KE-BAN-CA.md §4).
    /// </summary>
    public const int FrameBurst = 100;

    public static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(25);

    private readonly WebSocket _socket;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly TokenBucket _frames;
    private readonly Channel<byte[][]> _outbox = Channel.CreateBounded<byte[][]>(
        new BoundedChannelOptions(SendQueueCapacity) { SingleReader = true, SingleWriter = false, FullMode = BoundedChannelFullMode.Wait });

    private readonly Lock _sending = new();
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _closing;
    private Task _writer = Task.CompletedTask;
    private Task _cutOff = Task.CompletedTask;
    private CancellationTokenSource? _stop;
    private CancellationTokenSource? _closeDone;

    public BanCaConnection(WebSocket socket, TimeProvider time, ILogger logger)
    {
        _socket = socket;
        _time = time;
        _logger = logger;
        _frames = new TokenBucket(time, FrameBurst, FrameInterval);
    }

    public async Task RunAsync(IBanCaProtocol protocol, CancellationToken cancellationToken)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var closeDone = new CancellationTokenSource();
        _stop = stop;
        _closeDone = closeDone;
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

    /// <summary>Frames queued whole or not at all, in order; a client that stopped reading is told to close.</summary>
    public Closing? Send(params JsonObject[] frames)
    {
        ArgumentNullException.ThrowIfNull(frames);
        var group = new byte[frames.Length][];
        for (var i = 0; i < frames.Length; i++)
        {
            group[i] = WireCodec.EncodeMessagePack(frames[i]);
        }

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
    /// 3000 <c>{code}</c>, then the close: the client reads it first and never comes back (gfNetworkSocket.ts:191-210). Any
    /// thread; never waits.
    /// </summary>
    public void Kick(int code, Closing closing)
    {
        Send(BanCaFrames.Kick(code));
        _ = CloseAsync(closing);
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

    private async Task ReadLoopAsync(IBanCaProtocol protocol, CancellationToken cancellationToken)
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

    /// <summary>One frame: the ping answered here, anything else handed to the protocol.</summary>
    private Closing? Read(IBanCaProtocol protocol, ReadOnlyMemory<byte> bytes, WebSocketMessageType codec)
    {
        if (!_frames.TryTake())
        {
            Log.OverBudget(_logger);
            return Closing.TooManyFrames;
        }

        if (codec != WebSocketMessageType.Binary)
        {
            // The gf client has no JSON mode (gfNetworkSocket.ts:217-223).
            Log.Rejected(_logger, "a text frame");
            return Closing.Malformed;
        }

        BanCaRequest? request;
        try
        {
            request = BanCaRequest.Of(WireCodec.DecodeMessagePack(bytes));
        }
        catch (WireFormatException ex)
        {
            Log.Rejected(_logger, ex.Message);
            return Closing.Malformed;
        }

        if (request is null)
        {
            Log.Rejected(_logger, "no {requestId, content} frame");
            return Closing.Malformed;
        }

        return request.RequestId == BanCaWire.Ping ? Send(BanCaFrames.Pong()) : protocol.OnRequest(request);
    }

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
                foreach (var frame in group)
                {
                    await _socket.SendAsync(frame, WebSocketMessageType.Binary, endOfMessage: true, cancellationToken);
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
        [LoggerMessage(Level = LogLevel.Error, Message = "A Bắn Cá frame could not be handled: the socket is closed with 1011")]
        public static partial void HandlerFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "A Bắn Cá socket broke: {Reason}")]
        public static partial void Dropped(ILogger logger, string reason);

        [LoggerMessage(Level = LogLevel.Information, Message = "A Bắn Cá socket sent more frames than its budget: closed")]
        public static partial void OverBudget(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "A Bắn Cá socket sent what the client never sends ({Reason}): closed")]
        public static partial void Rejected(ILogger logger, string reason);

        [LoggerMessage(Level = LogLevel.Information, Message = "A Bắn Cá socket sent a frame over the size limit: closed")]
        public static partial void TooBig(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "A Bắn Cá socket did not answer its close in time: cut off")]
        public static partial void CutOff(ILogger logger);
    }
}
