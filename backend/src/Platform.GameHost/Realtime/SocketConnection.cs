using System.Buffers;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Platform.GameHost.Realtime.Dialects;
using Platform.Protocol;
using Log = Platform.GameHost.Realtime.SocketLog;

namespace Platform.GameHost.Realtime;

/// <summary>
/// What a socket does once its connection has decoded a frame, and the loops it runs beside the connection's own. The
/// session (<see cref="SocketSession"/>) is the one implementation; the connection knows nothing of zones or logins.
/// </summary>
internal interface ISocketProtocol
{
    /// <summary>
    /// A frame that is [type, zone, …] and not a ping (the connection answers pings itself). Called on the read loop: it
    /// must never wait. Null to read on; otherwise how to close the socket.
    /// </summary>
    Closing? OnFrame(long type, string zone, JsonArray items, WebSocketMessageType codec);

    /// <summary>The protocol's own loops, started once the writer runs; they end once <paramref name="stop"/> is cancelled.</summary>
    Task RunAsync(CancellationTokenSource stop);

    /// <summary>The read loop ended: no frame will come any more.</summary>
    void InputEnded();

    /// <summary>Everything stopped: give up what the protocol holds (its places in the registry).</summary>
    void Released();
}

/// <summary>
/// The transport of one client WebSocket: the READ loop decodes and checks every frame and answers pings itself — a pong
/// never waits behind the database, so a slow database can no longer make the client reconnect (its ping timeout is 5 s,
/// GNRH:62-75); the WRITE loop is the only one sending; a close sends the replies already queued first, and cuts off a
/// client that has not answered it within a grace of the decision. The envelope, its codecs and the ping are the socket's
/// dialect's (<see cref="ISocketDialect"/>). Client sources: see <see cref="SocketSession"/>.
/// </summary>
internal sealed class SocketConnection(WebSocket socket, TimeProvider time, ILogger logger, RealtimeMetrics metrics, ISocketDialect dialect)
{
    /// <summary>
    /// The largest frame accepted. The client's largest (LogIn) is a few hundred bytes; at 8 KB a frame costs little to
    /// decode and 5,000 sockets pin 40 MB of receive buffers.
    /// </summary>
    public const int MaxMessageBytes = 8 * 1024;

    /// <summary>
    /// From the moment a close is decided, how long the client has to take the last replies and answer the close frame
    /// before the socket is cut off. Counted from the decision, not from the close frame: a client that stopped reading
    /// held the replies and the close frame in the send for good, and the keep-alive never fires while frames keep
    /// coming in (review round 4).
    /// </summary>
    public static readonly TimeSpan CloseGrace = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Frames a socket may send at once; then <see cref="FrameInterval"/> earns one more. The client pings every 5 s
    /// (GNRH:62-75) and sends a few frames per login; a human player never comes near.
    /// </summary>
    public const int FrameBurst = 40;

    public static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>The wire this socket speaks: a request's answer is in its words (the lobby's balances, <see cref="RefreshMoneyCommand"/>).</summary>
    public ISocketDialect Dialect => dialect;

    /// <summary>Replies waiting for a slow client. Full means it stopped reading: it is disconnected, nothing else waits.</summary>
    internal const int SendQueueCapacity = 256;

    private readonly Channel<Outgoing> _outbox = Channel.CreateBounded<Outgoing>(
        new BoundedChannelOptions(SendQueueCapacity) { SingleReader = true, SingleWriter = false, FullMode = BoundedChannelFullMode.Wait });

    private readonly Lock _sending = new();

    // Read loop only.
    private readonly TokenBucket _frames = new(time, FrameBurst, FrameInterval);

    // When this socket last proved a live page: its last ping as the READ loop saw it arrive — or, until one came, its
    // opening (the connection is made the moment its WebSocket is accepted). Written by the read loop, read by any thread.
    private long _lastPingAt = time.GetTimestamp();

    // Completed once the close that decided has sent the replies queued before it and its close frame (or failed to).
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private int _closing;
    private Task _writer = Task.CompletedTask;
    private Task _cutOff = Task.CompletedTask;
    private CancellationTokenSource? _stop;
    private CancellationTokenSource? _closeDone;

    private bool IsClosing => Volatile.Read(ref _closing) != 0;

    /// <summary>
    /// How long ago this socket last proved a LIVE PAGE: its last PING (frame type 7) — or its opening, when it has sent
    /// none yet (docs/THIET-KE-P6.md §5.10: a card table deals to a seat only while this is within its policy). Counted
    /// from the moment the ping ARRIVED on the read loop: not from its pong queued or sent, and behind no budget and no
    /// queue of the session — a hidden tab sends no ping and still answers frames, so no other frame counts. Any thread.
    /// </summary>
    public TimeSpan SinceLastPing => time.GetElapsedTime(Volatile.Read(ref _lastPingAt));

    public async Task RunAsync(ISocketProtocol protocol, CancellationToken cancellationToken)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var closeDone = new CancellationTokenSource();
        _stop = stop;
        _closeDone = closeDone;
        _writer = WriteLoopAsync(stop.Token);
        var loops = protocol.RunAsync(stop);
        try
        {
            await ReadLoopAsync(protocol, stop.Token);
        }
        finally
        {
            // The client is gone or the socket closed: database work still in flight is for nobody. The token turns cancelled
            // at once; its callbacks — another thread's code: Npgsql's, a P5 handler's — run on the pool, and one that threw
            // skipped the whole teardown, the release with it (review P4.6 round 9). Its fault goes on after the release.
            protocol.InputEnded();
            var cancelled = stop.CancelAsync();
            try
            {
                try
                {
                    await cancelled;
                }
                finally
                {
                    // The protocol's loops end with the cancel; a close one of them decided ends with its own send (cut off
                    // at the grace at worst), before the queue is completed here.
                    await loops;
                }
            }
            finally
            {
                try
                {
                    // Whatever a loop did: a loop that failed skipped all this, and the socket's place, its lobby and its
                    // login's count were held for good (review P4.6 round 7). Its fault goes on to the endpoint.
                    CompleteOutbox();
                    await _writer;
                    // Only now that no close of ours is still sending: the session's own end (the client's close frame, a
                    // frame over 8 KB) disarmed the cut-off of a close frame stuck in the send (review round 5).
                    await closeDone.CancelAsync();
                    await _cutOff;
                }
                finally
                {
                    // Released whatever the teardown met: a cut-off that failed rethrew at its await, ahead of the release
                    // (review P4.6 round 8).
                    protocol.Released();
                    Log.Ended(logger);
                }
            }
        }
    }

    /// <summary>Replies in the frame type the request came in: a JSON-mode client cannot read a binary frame.</summary>
    public Closing? Reply(WebSocketMessageType codec, JsonArray frame) => Enqueue(Encode(codec, frame));

    /// <summary>Every frame of a reply is encoded before any is queued: one that cannot be encoded sends none of them.</summary>
    public static Outgoing[] Encode(WebSocketMessageType codec, params JsonArray[] frames) =>
        frames
            .Select(frame => new Outgoing(
                codec == WebSocketMessageType.Binary ? WireCodec.EncodeMessagePack(frame) : WireCodec.EncodeJson(frame),
                codec,
                FrameValues.TryInteger(frame[0], out var type) ? type : 0))
            .ToArray();

    /// <summary>A reply goes out whole or not at all: never a "logged in" without the balance after it.</summary>
    public Closing? Enqueue(Outgoing[] reply)
    {
        int depth;
        lock (_sending)
        {
            if (_outbox.Reader.Count + reply.Length > SendQueueCapacity)
            {
                // The client stopped reading.
                return Closing.TooSlow;
            }

            foreach (var outgoing in reply)
            {
                if (!_outbox.Writer.TryWrite(outgoing))
                {
                    // Completed under this lock: the socket is closing, so nothing of the reply went out.
                    return Closing.TooSlow;
                }
            }

            depth = _outbox.Reader.Count;
        }

        metrics.Queued(depth);
        return null;
    }

    /// <summary>
    /// Sends the replies already queued, THEN the close frame: written straight to the socket, a close would overtake
    /// them and the client would never see the last answers (a race the login-deadline test caught). Once only — the
    /// supervisor and the read loop can both decide to close. The client's own close then ends the read loop and the
    /// session; one that has not taken it all and answered within <see cref="CloseGrace"/> of the decision is cut off.
    /// False when a close was already on its way: this call decided nothing, and that close still sends.
    /// </summary>
    public async Task<bool> CloseAsync(Closing closing)
    {
        if (Interlocked.Exchange(ref _closing, 1) != 0)
        {
            return false;
        }

        try
        {
            metrics.Closed(closing);
            _cutOff = CutOffAfterGraceAsync();
            CompleteOutbox();
            await _writer;
            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                try
                {
                    // Not cancellable: a cancelled send aborts the socket mid-frame. The cut-off aborts it if it never ends.
                    await socket.CloseOutputAsync(closing.Status, closing.Reason, CancellationToken.None);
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

    /// <summary>
    /// Closes; or, a close already on its way, waits until it has sent the replies queued before it and its close frame
    /// (the cut-off bounds that): the session ends when this returns, and an end under that close cancelled its writer
    /// mid-way — the replies lost, the client seeing 1006 instead of the close (review P4.6 round 2, the shape round 1 fixed
    /// for a frame's reply).
    /// </summary>
    private async Task CloseOrAwaitAsync(Closing closing)
    {
        if (!await CloseAsync(closing))
        {
            await _closed.Task;
        }
    }

    private async Task ReadLoopAsync(ISocketProtocol protocol, CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(MaxMessageBytes);
        try
        {
            while (socket.State is WebSocketState.Open or WebSocketState.CloseSent)
            {
                if (await ReceiveAsync(buffer, cancellationToken) is not { } received)
                {
                    return;
                }

                var readAt = time.GetTimestamp();
                if (IsClosing)
                {
                    // Our close is on its way: read on (and drop) until the client's close or the cut-off. Returning here
                    // cancelled the writer while it still drained the last replies (review round 3).
                    continue;
                }

                Closing? closing;
                try
                {
                    closing = ReadFrame(protocol, buffer.AsMemory(0, received.Length), received.Codec, readAt);
                }
                catch (Exception ex)
                {
                    // A server fault, not the client's: it is told so (1011) and reconnects; the host never sees it.
                    Log.HandlerFailed(logger, ex);
                    closing = Closing.ServerError;
                }

                // Ours: sent, its replies before it. Another's, decided between the check above and this frame's reply — the
                // supervisor's, a drain's, an eviction: the reply found the queue completed. Read on as above while that close
                // sends the replies queued before it: returning cancelled the writer under it, the replies were lost and the
                // client saw 1006, not the close (review P4.6 round 1).
                if (closing is { } close && await CloseAsync(close))
                {
                    return;
                }
            }
        }
        catch (Exception ex) when (ex is WebSocketException or IOException)
        {
            // The connection broke (Kestrel reports WebSocketException, an in-memory test transport IOException).
            Log.Dropped(logger, ex);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The request ended, or the supervisor cut off a client that never answered its close.
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// One frame as it arrives: checked, then a ping answered at once and anything else handed to the protocol.
    /// Null to read on; otherwise how to close the socket.
    /// </summary>
    /// <param name="readAt">When the frame was read: a pong's duration, in the meters, counts from there.</param>
    private Closing? ReadFrame(ISocketProtocol protocol, ReadOnlyMemory<byte> bytes, WebSocketMessageType codec, long readAt)
    {
        if (!_frames.TryTake())
        {
            Log.OverBudget(logger, "frames");
            return Closing.TooManyFrames;
        }

        // A frame type the wire never sends (a binary frame where the client writes only text) did not come from the client.
        if (!dialect.Accepts(codec))
        {
            Log.NotAFrame(logger);
            return Closing.Malformed;
        }

        // The client's ping in the exact shape it sends, read and answered without a node tree: nearly all the traffic of
        // a socket at rest, and through the tree the garbage that set the host's collections (Heartbeat). Any other shape
        // is decoded below like every frame — a ping among them is answered there.
        var binary = codec == WebSocketMessageType.Binary;
        if (dialect.TryAnswerPing(bytes, binary, out var answer))
        {
            Volatile.Write(ref _lastPingAt, readAt);
            metrics.FrameReceived(dialect.PingType);
            return Enqueue([new Outgoing(answer, codec, Heartbeat.PongType, readAt)]);
        }

        JsonNode? frame;
        try
        {
            frame = binary ? WireCodec.DecodeMessagePack(bytes) : WireCodec.DecodeJson(bytes);
        }
        catch (WireFormatException ex)
        {
            Log.Malformed(logger, ex);
            return Closing.Malformed;
        }

        // Every frame the client sends is [type, zone, …] as its dialect writes it: anything else did not come from it.
        if (frame is not JsonArray items || !dialect.TryReadHead(items, out var type, out var zone))
        {
            Log.NotAFrame(logger);
            return Closing.Malformed;
        }

        metrics.FrameReceived(type);
        if (type == dialect.PingType)
        {
            // Answered logged in or not, and never behind database work: unanswered for 5 s, the client reconnects.
            Volatile.Write(ref _lastPingAt, readAt);
            var pong = Encode(codec, dialect.PongTo(items));
            return Enqueue([pong[0] with { ReadAt = readAt }]);
        }

        return protocol.OnFrame(type, zone, items, codec);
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
            await foreach (var outgoing in _outbox.Reader.ReadAllAsync(cancellationToken))
            {
                await socket.SendAsync(outgoing.Bytes, outgoing.Codec, endOfMessage: true, cancellationToken);
                metrics.FrameSent(outgoing.Type, outgoing.Bytes.Length);
                if (outgoing.ReadAt != 0)
                {
                    metrics.PongSent(time.GetElapsedTime(outgoing.ReadAt));
                }
            }
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException)
        {
            // The reader sees the same failure and ends the session.
        }
    }

    private async Task<Message?> ReceiveAsync(byte[] buffer, CancellationToken cancellationToken)
    {
        var length = 0;
        while (true)
        {
            if (length >= MaxMessageBytes)
            {
                Log.TooBig(logger);
                await CloseOrAwaitAsync(Closing.FrameTooBig);
                return null;
            }

            var result = await socket.ReceiveAsync(buffer.AsMemory(length, MaxMessageBytes - length), cancellationToken);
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
            await Task.Delay(CloseGrace, time, _closeDone!.Token);
        }
        catch (OperationCanceledException)
        {
            // The close finished within the grace.
            return;
        }

        if (socket.State is WebSocketState.Closed or WebSocketState.Aborted)
        {
            // Both close frames went through (or the connection is gone already), and the session is only slow to wind
            // down — a cancellation callback that blocks: nothing to cut off, and no "cut off" line to mislead whoever
            // reads the logs during database trouble (review round 6).
            return;
        }

        // The cancel first — the token turns cancelled at once — so the loops see a cancellation they expect, not the
        // abort's failure. Then the abort, which ends the one send no token reaches, the close frame's, whatever the token's
        // callbacks do: one that threw skipped it, one that blocked held it (review P4.6 round 9). The line last: one that
        // threw before them left the stuck close alive (round 8).
        var cancelled = stop.CancelAsync();
        socket.Abort();
        await cancelled;
        Log.CutOff(logger);
    }

    private readonly record struct Message(WebSocketMessageType Codec, int Length);

    /// <param name="Type">The response type, index 0 of the frame (for the meters).</param>
    /// <param name="ReadAt">A pong's: when its ping was read (0 for every other frame).</param>
    internal readonly record struct Outgoing(byte[] Bytes, WebSocketMessageType Codec, long Type, long ReadAt = 0);
}
