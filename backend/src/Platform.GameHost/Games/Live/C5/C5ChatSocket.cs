using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Platform.Core.Identity;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.Live.C5;

/// <summary>
/// One C5 live page's chat socket (docs/THIET-KE-LIVE.md §6.2, C3b step 4): open, and mute — the upstream's chat is not carried (Q7).
/// It must be open all the same: Rồng Hổ and Tài Xỉu JP reconnect BOTH their sockets every 5 s while their chat is not
/// (C5_RHLViewController.ts:772-778). JSON objects <c>{type, …}</c>: the page asks its room as it opens (<c>FRONT_ROOM_DATA</c>:
/// C5BCLChatNetworkHandler.ts:123-127, C5SBL_ChatWebSocketHandler.ts:41-45, C5_RHLNetworkController.ts:93-98) and is told an empty one
/// (<see cref="RoomFrame"/>: all three read <c>body.messages</c>, C5BCLChatController.ts, C5SBL_ChatController.ts,
/// C5_RHLChatViewController.ts:78-84); a line it sends is dropped. A <c>PONG</c> every <see cref="KeepAlive"/> — a type the families
/// know (C5SBL_Define.ts:35) or let pass: Bầu Cua and the Xóc Đĩa reconnect a chat silent for 60 s, their loading view shown while they
/// do (C5BCLChatNetworkHandler.ts:51, 83, 159-162).
/// </summary>
/// <remarks>
/// The transport keeps the rules of every socket of the host (<see cref="SocketConnection"/>), as <see cref="C5LiveSocket"/>: one
/// writer, a client that stops reading cut off, a close that sends what was queued before it.
/// </remarks>
internal sealed partial class C5ChatSocket : IC5Socket
{
    /// <summary>The largest message read: a chat line, JSON inside JSON, is well under it.</summary>
    public const int MaxMessageBytes = 8 * 1024;

    /// <summary>Messages waiting for a slow client: a room and a pong at a time, at most.</summary>
    public const int SendQueueCapacity = 64;

    /// <summary>Messages a socket may send at once; then <see cref="MessageInterval"/> earns one more.</summary>
    public const int MessageBurst = 20;

    public static readonly TimeSpan MessageInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>How often the chat says it is there: half of the 60 s after which Bầu Cua and the Xóc Đĩa reconnect a silent chat.</summary>
    public static readonly TimeSpan KeepAlive = TimeSpan.FromSeconds(30);

    /// <summary>The room, empty: nothing of the upstream's chat is carried (Q7).</summary>
    internal static readonly byte[] RoomFrame = """{"type":"BACK_ROOM_DATA","body":{"messages":[]}}"""u8.ToArray();

    internal static readonly byte[] PongFrame = """{"type":"PONG"}"""u8.ToArray();

    private readonly WebSocket _socket;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly TokenBucket _messages;
    private readonly Channel<Outgoing> _outbox = Channel.CreateBounded<Outgoing>(
        new BoundedChannelOptions(SendQueueCapacity) { SingleReader = true, SingleWriter = false, FullMode = BoundedChannelFullMode.Wait });

    private int _closing;

    public C5ChatSocket(WebSocket socket, Session session, TimeProvider time, ILogger logger)
    {
        _socket = socket;
        Session = session;
        _time = time;
        _logger = logger;
        _messages = new TokenBucket(time, MessageBurst, MessageInterval);
    }

    /// <summary>The login the socket's ticket stood for at admission.</summary>
    public Session Session { get; }

    public long PlayerId => Session.PlayerId;

    public long LoginId => Session.LoginId;

    private bool IsClosing => Volatile.Read(ref _closing) != 0;

    /// <summary>Reads until the page goes, is cut off, or answers a close; then lets the writer finish within the grace.</summary>
    public async Task RunAsync(CancellationToken aborted)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        var writer = WriteLoopAsync(stop.Token);
        var keeper = KeepAliveLoopAsync(stop.Token);
        try
        {
            await ReadLoopAsync(stop.Token);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException)
        {
            // The page went, or was cut off.
        }
        finally
        {
            Close(Closing.Normal);
            try
            {
                await writer.WaitAsync(SocketConnection.CloseGrace, _time, CancellationToken.None);
            }
            catch (TimeoutException)
            {
                _socket.Abort();
            }

            await stop.CancelAsync();
            await keeper.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>The socket's login ended (the bus): closed with 1008 — its game socket tells the page why. Any thread.</summary>
    public void LoginEnded() => Close(Closing.LoginEnded);

    /// <summary>Closes the socket once: what was queued goes first, then the close frame; no answer within the grace, it is cut off. Any thread.</summary>
    public void Close(Closing closing)
    {
        if (Interlocked.Exchange(ref _closing, 1) != 0)
        {
            return;
        }

        if (!_outbox.Writer.TryWrite(new Outgoing(null, closing)))
        {
            Abort();
            return;
        }

        _outbox.Writer.TryComplete();
        _ = CutOffAsync();
    }

    private void Send(byte[] message)
    {
        if (IsClosing)
        {
            return;
        }

        if (!_outbox.Writer.TryWrite(new Outgoing(message, null)) && !IsClosing)
        {
            // Not a close that completed the queue meanwhile: the queue is full.
            Log.TooSlow(_logger, PlayerId);
            Abort();
        }
    }

    private void Abort()
    {
        Interlocked.Exchange(ref _closing, 1);
        _outbox.Writer.TryComplete();
        _socket.Abort();
    }

    private async Task CutOffAsync()
    {
        await Task.Delay(SocketConnection.CloseGrace, _time).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (_socket.State != WebSocketState.Closed)
        {
            _socket.Abort();
        }
    }

    private async Task KeepAliveLoopAsync(CancellationToken stop)
    {
        try
        {
            while (!IsClosing)
            {
                await Task.Delay(KeepAlive, _time, stop);
                Send(PongFrame);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The socket ended.
        }
    }

    private async Task WriteLoopAsync(CancellationToken stop)
    {
        try
        {
            await foreach (var outgoing in _outbox.Reader.ReadAllAsync(stop))
            {
                if (outgoing.Close is { } closing)
                {
                    if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                    {
                        await _socket.CloseOutputAsync(closing.Status, closing.Reason, stop);
                    }

                    return;
                }

                await _socket.SendAsync(outgoing.Message.AsMemory(), WebSocketMessageType.Text, endOfMessage: true, stop);
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException or ObjectDisposedException)
        {
            // The page went, or was cut off: nothing more is sent.
        }
    }

    private async Task ReadLoopAsync(CancellationToken stop)
    {
        var buffer = new byte[MaxMessageBytes];
        while (true)
        {
            var length = 0;
            ValueWebSocketReceiveResult received;
            do
            {
                if (length == buffer.Length)
                {
                    Close(Closing.FrameTooBig);
                    return;
                }

                received = await _socket.ReceiveAsync(buffer.AsMemory(length), stop);
                if (received.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }

                length += received.Count;
            }
            while (!received.EndOfMessage);

            if (IsClosing)
            {
                // A close of ours is on its way: the page's last messages are read, and not answered.
                continue;
            }

            if (received.MessageType != WebSocketMessageType.Text)
            {
                Close(Closing.Malformed);
                return;
            }

            if (!_messages.TryTake())
            {
                Close(Closing.TooManyFrames);
                return;
            }

            if (TypeOf(buffer.AsSpan(0, length)) == "FRONT_ROOM_DATA")
            {
                Send(RoomFrame);
            }

            // Anything else — a line of the page (FRONT_MESSAGE), its pings, what is not JSON — is dropped: the chat is mute (Q7).
        }
    }

    private static string? TypeOf(ReadOnlySpan<byte> message)
    {
        try
        {
            return JsonNode.Parse(message) is JsonObject frame && frame["type"] is JsonValue type && type.TryGetValue<string>(out var text) ? text : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>A message to send, or the close that ends the socket's sending.</summary>
    private readonly record struct Outgoing(byte[]? Message, Closing? Close);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A C5 live chat socket (player {PlayerId}) stopped reading: cut off")]
        public static partial void TooSlow(ILogger logger, long playerId);
    }
}
