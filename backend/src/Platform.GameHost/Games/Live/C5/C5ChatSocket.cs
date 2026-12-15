using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Platform.Core.Identity;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Chat;

namespace Platform.GameHost.Games.Live.C5;

/// <summary>
/// One C5 live page's chat socket (docs/THIET-KE-LIVE.md §6.2, C3b step 4; §6.6, live-core-3): the room its <c>room_id</c> names, if a
/// lane registered it (<see cref="ILivestreamChat"/>) — our own chat, never the upstream's (the owner, 2026-11-13); else open, and mute.
/// It must be open all the same: Rồng Hổ and Tài Xỉu JP reconnect BOTH their sockets every 5 s while their chat is not
/// (C5_RHLViewController.ts:772-778). JSON objects <c>{type, …}</c>: the page asks its room as it opens (<c>FRONT_ROOM_DATA</c>:
/// C5BCLChatNetworkHandler.ts:123-127, C5SBL_ChatWebSocketHandler.ts:41-45, C5_RHLNetworkController.ts:93-98) and is told an empty one
/// (<see cref="RoomFrame"/>: all three read <c>body.messages</c>, C5BCLChatController.ts, C5SBL_ChatController.ts,
/// C5_RHLChatViewController.ts:78-84); a line it sends is dropped. A <c>PONG</c> every <see cref="KeepAlive"/> — a type the families
/// know (C5SBL_Define.ts:35) or let pass: Bầu Cua and the Xóc Đĩa reconnect a chat silent for 60 s, their loading view shown while they
/// do (C5BCLChatNetworkHandler.ts:51, 83, 159-162). A page whose dialect answers its pings (<see cref="IC5Dialect.AnswersChatPing"/>: the
/// generation-B bundles, step C5) is also told a <c>PONG</c> for each <c>PING</c>, at once; one whose chat reads more than Sunwin's
/// frames (<see cref="IC5Dialect.ChatExtras"/>, step C5b) is told it: who said each line, who the page is, the room's least balance, a
/// refusal's own kind.
/// </summary>
/// <remarks>
/// The transport keeps the rules of every socket of the host (<see cref="SocketConnection"/>), as <see cref="C5LiveSocket"/>: one
/// writer, a client that stops reading cut off, a close that sends what was queued before it.
/// </remarks>
internal sealed partial class C5ChatSocket : IC5Socket, ILivestreamChatListener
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

    private readonly ILivestreamChat _chat;
    private readonly LivestreamChatRoom? _room;

    private readonly WebSocket _socket;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly TokenBucket _messages;
    private readonly bool _answersPing;
    private readonly C5ChatExtras _extras;
    private readonly Channel<Outgoing> _outbox = Channel.CreateBounded<Outgoing>(
        new BoundedChannelOptions(SendQueueCapacity) { SingleReader = true, SingleWriter = false, FullMode = BoundedChannelFullMode.Wait });

    private int _closing;

    /// <param name="roomId">The <c>room_id</c> of the socket's URL: a room only if a lane registered it.</param>
    /// <param name="answersPing">Whether a <c>PING</c> is answered (<see cref="IC5Dialect.AnswersChatPing"/>); else dropped, as Sunwin's.</param>
    /// <param name="extras">What the frames carry beyond Sunwin's (<see cref="IC5Dialect.ChatExtras"/>); none, Sunwin's frames.</param>
    public C5ChatSocket(
        WebSocket socket, Session session, ILivestreamChat chat, string? roomId, TimeProvider time, ILogger logger, bool answersPing = false, C5ChatExtras? extras = null)
    {
        _answersPing = answersPing;
        _extras = extras ?? C5ChatExtras.None;
        _socket = socket;
        _chat = chat;
        _room = string.IsNullOrEmpty(roomId) ? null : chat.RoomOfC5(roomId);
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
        using var listening = _room is { } room ? _chat.Listen(room.GameId, this) : null;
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

    /// <summary>A line of the socket's room, kept or told: sent as the page reads it. On the chat's turn: queued, never waited on.</summary>
    public void Heard(LivestreamChatLine line) => Send(FrameOf(line, _extras));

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

            var frame = FrameIn(buffer.AsSpan(0, length));
            var type = TextOf(frame?["type"]);
            if (type == "FRONT_ROOM_DATA")
            {
                Send(_room is null ? RoomFrame : RoomFrameOf(await _chat.RecentAsync(_room.GameId, stop), _extras, PlayerId, _room.Rules.LeastBalance));
            }
            else if (type == "FRONT_MESSAGE" && _room is not null)
            {
                // The line comes back as every line does, to the whole room — its sender too (no page shows its own line first).
                var written = TextOf((frame!["body"] as JsonObject)?["message"]);
                if (await _chat.SayAsync(_room.GameId, Session, written, stop) is { } refusal && ErrorFrameOf(refusal, _extras) is { } error)
                {
                    Send(error);
                }
            }
            else if (type == "PING" && _answersPing)
            {
                Send(PongFrame);
            }

            // Anything else — a line of a page whose room nobody registered, a Sunwin page's pings, what is not JSON — is dropped.
        }
    }

    /// <summary>A line as its page reads it: a player's or a bot's in BACK_MESSAGE, a tip in BACK_USER_EVENT — family B shows a tip only there (C5SBL_ChatWebSocketHandler.ts:33-36, 120-126).</summary>
    internal static byte[] FrameOf(LivestreamChatLine line, C5ChatExtras? extras = null) => Utf8(new JsonObject
    {
        ["type"] = line.Kind == LivestreamChatKind.Tip ? "BACK_USER_EVENT" : "BACK_MESSAGE",
        ["body"] = MessageOf(line, extras ?? C5ChatExtras.None),
    });

    /// <summary>
    /// The room's history: BACK_ROOM_DATA, its messages oldest first (C5BCLChatController.ts:72-120, C5SBL_ChatController.ts:114-118); to a
    /// page that reads them (step C5b), who it is (<paramref name="playerId"/>) and the room's <paramref name="leastBalance"/> to chat — the
    /// one its lines are refused under (<see cref="LivestreamChatRules.LeastBalance"/>), so the page's check and the room's never differ.
    /// </summary>
    internal static byte[] RoomFrameOf(IReadOnlyList<LivestreamChatLine> lines, C5ChatExtras? extras = null, long playerId = 0, long leastBalance = 0)
    {
        extras ??= C5ChatExtras.None;
        var body = new JsonObject { ["messages"] = new JsonArray([.. lines.Select(line => (JsonNode)MessageOf(line, extras))]) };
        if (extras.Members)
        {
            body["memberId"] = MemberIdOf(playerId);
        }

        if (extras.LeastBalance)
        {
            body["minBalance"] = leastBalance;
        }

        return Utf8(new JsonObject { ["type"] = "BACK_ROOM_DATA", ["body"] = body });
    }

    /// <summary>
    /// What a refused line tells its sender alone, in BACK_ERROR: a balance too low (INSUFFICIENT_BALANCE: family A writes its own red
    /// line, C5BCLChatController.ts:196-201; family C a popup, C5_RHLChatViewController.ts:110-111), or a line the page counts as spam
    /// (MESSAGE_LENGTH_EXCEEDED, C5BCLChatController.ts:202). Null for what says nothing (an empty line, the database out of reach). A
    /// page that reads a refusal's own kind (<see cref="C5ChatExtras.RefusalKinds"/>: the generation-B bundles, XD:1790-1806) is told a
    /// flood as RATE_LIMIT_EXCEEDED — the room's budget of lines spent (<see cref="LivestreamChatRefusal.TooFast"/>) — and the admin's
    /// chat ban as USER_BLOCKED, each shown in the page's own words.
    /// </summary>
    internal static byte[]? ErrorFrameOf(LivestreamChatRefusal refusal, C5ChatExtras? extras = null) => (refusal, (extras ?? C5ChatExtras.None).RefusalKinds) switch
    {
        (LivestreamChatRefusal.InsufficientBalance, _) => ErrorFrame("INSUFFICIENT_BALANCE", "Số dư không đủ để chat"),
        (LivestreamChatRefusal.TooFast, true) => ErrorFrame("RATE_LIMIT_EXCEEDED", "Bạn đang chat quá nhanh"),
        (LivestreamChatRefusal.Banned, true) => ErrorFrame("USER_BLOCKED", IdentityMessages.ChatBanned),

        // A chat ban (part B3) on a page that does not read the kind: said nothing — Sunwin's C5 pages show an error's words of their
        // own, never the server's (BACK_ERROR: C5BCLChatController.ts:202-208, C5_RHLChatViewController.ts:110-111), and none is a ban's.
        (LivestreamChatRefusal.Banned, false) => null,
        (LivestreamChatRefusal.TooLong or LivestreamChatRefusal.LongWord or LivestreamChatRefusal.TooFast, _) => ErrorFrame("MESSAGE_LENGTH_EXCEEDED", "Bạn không thể spam chat"),
        _ => null,
    };

    /// <summary>
    /// A tip's <c>message</c>: <c>"&lt;amount&gt;-&lt;label&gt;"</c> — the amount picks the gift's picture, the label is shown as "đã tip &lt;label&gt;"
    /// (C5BCLChatController.ts:186-194, C5BCLChatItemView.ts:168-173); a label never holds a "-". The label is the dealer the tip names
    /// (owner 2026-11-17: "&lt;User&gt; đã tip &lt;dealer&gt;") when it has one that fits the slot — a name with no "-" —, else the amount formatted, as before.
    /// </summary>
    internal static string TipMessageOf(long amount, string? dealer = null)
    {
        var label = !string.IsNullOrWhiteSpace(dealer) && !dealer.Contains('-')
            ? dealer.Trim()
            : amount % 1_000_000 == 0 ? $"{amount / 1_000_000}M" : amount % 1_000 == 0 ? $"{amount / 1_000}K" : amount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{amount}-{label}");
    }

    private static JsonObject MessageOf(LivestreamChatLine line, C5ChatExtras extras)
    {
        var message = new JsonObject
        {
            ["senderFullName"] = line.SenderName,
            ["type"] = line.Kind == LivestreamChatKind.Tip ? "DEALER_TIPS" : "MESSAGE",
            ["message"] = line.Kind == LivestreamChatKind.Tip ? TipMessageOf(line.TipAmount ?? 0, line.DealerName) : line.Text,
        };

        // A bot's line has no player: none, and no page takes it for its own.
        if (extras.Members && line.PlayerId is { } playerId)
        {
            message["memberId"] = MemberIdOf(playerId);
        }

        return message;
    }

    /// <summary>A player as the generation-B chat names it: the id as text, as the login's <c>uid</c> and the ranking's rows name them.</summary>
    private static string MemberIdOf(long playerId) => playerId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static byte[] ErrorFrame(string type, string message) => Utf8(new JsonObject
    {
        ["type"] = "BACK_ERROR",
        ["body"] = new JsonObject { ["senderFullName"] = string.Empty, ["type"] = type, ["message"] = message },
    });

    private static byte[] Utf8(JsonObject frame) => System.Text.Encoding.UTF8.GetBytes(frame.ToJsonString());

    private static JsonObject? FrameIn(ReadOnlySpan<byte> message)
    {
        try
        {
            return JsonNode.Parse(message) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? TextOf(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>A message to send, or the close that ends the socket's sending.</summary>
    private readonly record struct Outgoing(byte[]? Message, Closing? Close);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A C5 live chat socket (player {PlayerId}) stopped reading: cut off")]
        public static partial void TooSlow(ILogger logger, long playerId);
    }
}
