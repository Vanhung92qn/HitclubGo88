using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.LoDe;

/// <summary>
/// One Lô Đề chat socket (docs/HOP-DONG-LO-DE.md §2.11): JSON objects <c>{command, …}</c>, one a WebSocket text message. The
/// client logs in with its first message — the lobby's access token, checked once through the host's database door — and
/// is answered <c>{"command": "login"}</c>; then it asks for the room's lines and sends its own. Its pings (<c>{"c": "p"}</c>
/// every 10 s, LDSTController.ts:982-994) need no answer: the client sets its next one itself.
/// </summary>
/// <remarks>
/// <para>
/// What the client checks before it sends a line, the host checks again (docs/THIET-KE-LO-DE.md §9): a balance of at least
/// <see cref="LeastBalance"/>, at most one line every <see cref="ChatEvery"/> (LDSTChatView.ts:148-157), and a line of at most
/// <see cref="ChatMaxLength"/> characters (its EditBox) that shows as one (<see cref="TaiXiuChatCommand.Line"/>). A line that
/// fails is dropped, as the client would have kept it.
/// </para>
/// <para>
/// A token refused at login is answered <c>{"command":"error","status":500,"code":500}</c> — both names: 303 reads
/// <c>status</c>, 302 <c>code</c> (contract §1.3) — and the socket is closed, so the client's renewal opens a new one with the
/// new token (its reconnect on an open socket would send no login, LDSTWebSocketHandler.ts:53). The client must read the
/// renewed token's right name (<c>data.accessToken</c>, client patch V2): before it, it read <c>data.assToken</c>.
/// </para>
/// <para>
/// The transport keeps the rules of every socket of the host (<see cref="SocketConnection"/>): one writer; a client that stops
/// reading is cut off, never waited for (<see cref="SendQueueCapacity"/>); a close sends what was queued before it, and a client
/// that does not answer it is cut off <see cref="SocketConnection.CloseGrace"/> after.
/// </para>
/// </remarks>
internal sealed partial class LoDeChatSocket
{
    /// <summary>The largest message read: a line of 150 characters, JSON inside JSON, is well under a kilobyte.</summary>
    public const int MaxMessageBytes = 8 * 1024;

    /// <summary>Messages waiting for a slow client. Full means it stopped reading: it is cut off, nothing else waits.</summary>
    public const int SendQueueCapacity = 256;

    /// <summary>Messages a socket may send at once; then <see cref="MessageInterval"/> earns one more. The client pings every 10 s and chats once a second at most.</summary>
    public const int MessageBurst = 20;

    public static readonly TimeSpan MessageInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>A socket that has not logged in by then is closed: the client logs in the moment it opens (LDSTWebSocketHandler.ts:63-65).</summary>
    public static readonly TimeSpan LoginWithin = TimeSpan.FromSeconds(10);

    /// <summary>LDSTChatView.ts:150: at most one line a second.</summary>
    public static readonly TimeSpan ChatEvery = TimeSpan.FromSeconds(1);

    /// <summary>The client's chat EditBox takes at most 150 characters (lodesieutoc.scene, _maxLength).</summary>
    public const int ChatMaxLength = 150;

    /// <summary>LDSTChatView.ts:148: below 20,000 coins the client does not let a player chat.</summary>
    public const long LeastBalance = 20_000;

    private static readonly byte[] LoggedInFrame = """{"command":"login"}"""u8.ToArray();

    private static readonly byte[] RefusedFrame = """{"command":"error","status":500,"code":500}"""u8.ToArray();

    private readonly WebSocket _socket;
    private readonly LoDeChatRoom _room;
    private readonly IIdentityService _identity;
    private readonly DatabaseWork _database;
    private readonly ILedgerAccounts _ledger;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly TokenBucket _messages;
    private readonly Channel<Outgoing> _outbox = Channel.CreateBounded<Outgoing>(
        new BoundedChannelOptions(SendQueueCapacity) { SingleReader = true, SingleWriter = false, FullMode = BoundedChannelFullMode.Wait });

    private Session? _session;
    private long _lastChatAt;
    private int _closing;

    // The admin's chat bans as the host reads them (part B3): null bans nobody (a bare test host).
    private readonly PlayerRestrictions? _restrictions;

    public LoDeChatSocket(
        WebSocket socket,
        LoDeChatRoom room,
        IIdentityService identity,
        DatabaseWork database,
        ILedgerAccounts ledger,
        TimeProvider time,
        ILogger logger,
        PlayerRestrictions? restrictions = null)
    {
        _restrictions = restrictions;
        _socket = socket;
        _room = room;
        _identity = identity;
        _database = database;
        _ledger = ledger;
        _time = time;
        _logger = logger;
        _messages = new TokenBucket(time, MessageBurst, MessageInterval);
    }

    public bool IsLoggedIn => Volatile.Read(ref _session) is not null;

    public long PlayerId => Volatile.Read(ref _session)?.PlayerId ?? 0;

    public long LoginId => Volatile.Read(ref _session)?.LoginId ?? 0;

    private bool IsClosing => Volatile.Read(ref _closing) != 0;

    /// <summary>Reads until the client goes, the socket is cut off, or a close is answered; then lets the writer finish within the grace.</summary>
    public async Task RunAsync(CancellationToken aborted)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        var writer = WriteLoopAsync(stop.Token);
        var watch = WatchLoginAsync(stop.Token);
        try
        {
            await ReadLoopAsync(stop.Token);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException)
        {
            // The client went, or was cut off.
        }
        finally
        {
            // The client's close is answered; a close of ours is already queued, after what was queued before it.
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
            await watch.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>A message for the client, queued behind what is already; a client too slow to take it is cut off. Any thread.</summary>
    public void Send(byte[] message)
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

    /// <summary>
    /// A message the client may go without, queued behind what is already — or dropped, when the queue is full: never waited for, never a cut
    /// off (the next line the room tells cuts a client that stopped reading). False when it was not queued. Any thread.
    /// </summary>
    public bool Offer(byte[] message) => !IsClosing && _outbox.Writer.TryWrite(new Outgoing(message, null));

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

    private async Task WatchLoginAsync(CancellationToken stop)
    {
        await Task.Delay(LoginWithin, _time, stop);
        if (!IsLoggedIn)
        {
            Close(Closing.NoLogin);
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
            // The client went, or was cut off: nothing more is sent.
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
                // A close of ours is on its way: the client's last messages are read, and not answered.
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

            await OnMessageAsync(buffer.AsMemory(0, length), stop);
        }
    }

    private async Task OnMessageAsync(ReadOnlyMemory<byte> message, CancellationToken stop)
    {
        JsonObject? frame;
        try
        {
            frame = JsonNode.Parse(message.Span) as JsonObject;
        }
        catch (JsonException)
        {
            // The client sends JSON only: anything else is dropped.
            return;
        }

        switch (frame is null ? null : TextOf(frame, "command"))
        {
            case "login":
                await LogInAsync(TextOf(frame!, "accessToken"), stop);
                break;

            case "fetchChatBox" when IsLoggedIn && TextOf(frame!, "roomName") == _room.Name:
                Send(_room.HistoryFrame());
                break;

            case "chat" when IsLoggedIn && TextOf(frame!, "roomName") == _room.Name:
                await ChatAsync(TextOf(frame!, "message"), stop);
                break;

            default:
                // The client's pings ({"c":"p"}), a room of another game, a command before the login: nothing to answer.
                break;
        }
    }

    private async Task LogInAsync(string? token, CancellationToken stop)
    {
        if (IsLoggedIn)
        {
            // Once per socket: a second login is answered as the first was, the session kept.
            Send(LoggedInFrame);
            return;
        }

        Session? session;
        try
        {
            session = string.IsNullOrEmpty(token)
                ? null
                : await _database.BoundedAsync(ct => _identity.AuthenticateAccessTokenAsync(token, ct), stop);
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !stop.IsCancellationRequested)
        {
            // Not a refusal: the client tries again (1013) with the same token.
            Log.LoginUnavailable(_logger, DatabaseWork.Describe(ex));
            Close(Closing.TryAgainLater);
            return;
        }

        if (session is null)
        {
            Send(RefusedFrame);
            Close(Closing.Normal);
            return;
        }

        Volatile.Write(ref _session, session);
        Send(LoggedInFrame);
    }

    private async Task ChatAsync(string? message, CancellationToken stop)
    {
        var session = Volatile.Read(ref _session)!;

        // A person whose chat the admin closed, everywhere or in this game (part B3, gate C6): the line is told to nobody, and the person alone
        // is answered the words (§8, or busy) on the page's own warning line (part B3b) — behind what is queued, dropped if the queue is full.
        if (_restrictions?.ChatRefusal(session.PlayerId, _room.GameId) is { } words)
        {
            Log.LineMuted(_logger, session.PlayerId, _room.GameId);
            if (!Offer(_room.WarningFrame(words)))
            {
                Log.WarningDropped(_logger, session.PlayerId);
            }

            return;
        }

        if (ContentOf(message) is not { } written
            || TaiXiuChatCommand.Line(written.Trim()) is not { Length: > 0 and <= ChatMaxLength } line
            || (_lastChatAt != 0 && _time.GetElapsedTime(_lastChatAt) < ChatEvery))
        {
            return;
        }

        _lastChatAt = _time.GetTimestamp();
        IReadOnlyList<PlayerBalances> balances;
        try
        {
            balances = await _database.BoundedAsync(ct => _ledger.ReadPlayerBalancesAsync([session.PlayerId], ct), stop);
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !stop.IsCancellationRequested)
        {
            // The balance could not be read: the line is not told — a chat line is never worth a guess.
            Log.LineDropped(_logger, session.PlayerId, DatabaseWork.Describe(ex));
            return;
        }

        if (balances.Count == 1 && balances[0].Gold >= LeastBalance)
        {
            _room.Tell(session.DisplayName, line);
        }
    }

    /// <summary>The text of a line as the client writes it: <c>message</c> is the JSON text <c>{"chatContent": …}</c> (LDSTChatView.ts:152).</summary>
    private static string? ContentOf(string? message)
    {
        if (message is null)
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(message) is JsonObject content ? TextOf(content, "chatContent") : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? TextOf(JsonObject frame, string name) =>
        frame[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>A message to send, or the close that ends the socket's sending.</summary>
    private readonly record struct Outgoing(byte[]? Message, Closing? Close);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A Lô Đề chat socket (player {PlayerId}) stopped reading: cut off")]
        public static partial void TooSlow(ILogger logger, long playerId);

        [LoggerMessage(Level = LogLevel.Information, Message = "A Lô Đề chat line of player {PlayerId} not told: its chat is closed in game {GameId}")]
        public static partial void LineMuted(ILogger logger, long playerId, short gameId);

        [LoggerMessage(Level = LogLevel.Information, Message = "A Lô Đề chat warning for player {PlayerId} was dropped: its socket's queue is full or closing")]
        public static partial void WarningDropped(ILogger logger, long playerId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A Lô Đề chat login could not be checked: {Reason}; the socket is closed with 1013")]
        public static partial void LoginUnavailable(ILogger logger, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A Lô Đề chat line of player {PlayerId} was not told: its balance could not be read ({Reason})")]
        public static partial void LineDropped(ILogger logger, long playerId, string reason);
    }
}
