using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;
using Platform.Core.Identity;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Chat;

namespace Platform.GameHost.Games.Volta;

/// <summary>
/// One Volta chat socket (<c>/ws/sport</c>, both versions; docs/HOP-DONG-VOLTA.md §10, docs/THIET-KE-VOLTA.md §B.3.5): the page logs in with
/// its first message — the lobby's access token (r002/VoltaChatWebSocketHandler.ts:115-124), checked once through the host's database door —
/// and is answered <c>{"command":"login"}</c>; then it asks its room and sends its lines. The rooms are the core's live chat
/// (<see cref="ILivestreamChat"/>): a line is checked by the room's rules, kept, and told to every page in the room on every host — its
/// writer too. The page's pings (<c>[7,"Simms",N,0]</c>) need no answer.
/// </summary>
/// <remarks>
/// <para>
/// The lines heard while the room's history is read are held, then told after it — never before it (the page would draw them above its
/// history), never twice (a line in the history is not told again).
/// </para>
/// <para>
/// The transport keeps the rules of every socket of the host (<see cref="SocketConnection"/>): one writer; a page that stops reading is cut
/// off (<see cref="SendQueueCapacity"/>); a close sends what was queued before it. In the core's registry of live sockets
/// (<see cref="C5LiveSockets"/>): drained with 1012, closed when its login ends.
/// </para>
/// </remarks>
internal sealed partial class VoltaChatSocket : IC5Socket, ILivestreamChatListener
{
    /// <summary>The largest message read: a line of 50 characters, JSON inside JSON, is well under it.</summary>
    public const int MaxMessageBytes = 8 * 1024;

    /// <summary>Messages waiting for a slow page. Full means it stopped reading: it is cut off, nothing else waits.</summary>
    public const int SendQueueCapacity = 256;

    /// <summary>Messages a socket may send at once; then <see cref="MessageInterval"/> earns one more (a ping every 10 s, a line now and then).</summary>
    public const int MessageBurst = 20;

    public static readonly TimeSpan MessageInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>A socket that has not logged in by then is closed: the page logs in the moment it opens (r002/VoltaChatWebSocketHandler.ts:51-56).</summary>
    public static readonly TimeSpan LoginWithin = TimeSpan.FromSeconds(10);

    private readonly WebSocket _socket;
    private readonly IReadOnlyDictionary<string, short> _rooms;
    private readonly ILivestreamChat _chat;
    private readonly IIdentityService _identity;
    private readonly DatabaseWork _database;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly TokenBucket _messages;
    private readonly Channel<Outgoing> _outbox = Channel.CreateBounded<Outgoing>(
        new BoundedChannelOptions(SendQueueCapacity) { SingleReader = true, SingleWriter = false, FullMode = BoundedChannelFullMode.Wait });

    private readonly Lock _gate = new();
    private string? _room;
    private List<LivestreamChatLine>? _held;
    private IDisposable? _listening;
    private Session? _session;
    private int _closing;

    /// <param name="rooms">The rooms of this host, by the name the pages give them: only those the core's chat has.</param>
    public VoltaChatSocket(
        WebSocket socket, IReadOnlyDictionary<string, short> rooms, ILivestreamChat chat, IIdentityService identity, DatabaseWork database,
        TimeProvider time, ILogger logger)
    {
        _socket = socket;
        _rooms = rooms;
        _chat = chat;
        _identity = identity;
        _database = database;
        _time = time;
        _logger = logger;
        _messages = new TokenBucket(time, MessageBurst, MessageInterval);
    }

    public bool IsLoggedIn => Volatile.Read(ref _session) is not null;

    public long PlayerId => Volatile.Read(ref _session)?.PlayerId ?? 0;

    public long LoginId => Volatile.Read(ref _session)?.LoginId ?? 0;

    private bool IsClosing => Volatile.Read(ref _closing) != 0;

    /// <summary>Reads until the page goes, is cut off, or answers a close; then lets the writer finish within the grace.</summary>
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
            // The page went, or was cut off.
        }
        finally
        {
            lock (_gate)
            {
                _listening?.Dispose();
                _listening = null;
            }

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

    /// <summary>A line of the socket's room, kept or told: held while the history is read, then told. On the chat's turn: never waits.</summary>
    public void Heard(LivestreamChatLine line)
    {
        string? room;
        lock (_gate)
        {
            if (_held is { } held)
            {
                held.Add(line);
                return;
            }

            room = _room;
        }

        if (room is not null && VoltaChatFrames.Told(room, line) is { } told)
        {
            Send(told);
        }
    }

    /// <summary>The socket's login ended (the bus): closed with 1008 — the page reconnects, and its login's end takes it back to the lobby.</summary>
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

    private void Send(string text)
    {
        if (IsClosing)
        {
            return;
        }

        if (!_outbox.Writer.TryWrite(new Outgoing(Encoding.UTF8.GetBytes(text), null)) && !IsClosing)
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

            await OnMessageAsync(buffer.AsSpan(0, length), stop);
        }
    }

    private Task OnMessageAsync(ReadOnlySpan<byte> message, CancellationToken stop)
    {
        var ask = VoltaChatFrames.Read(message);
        switch (ask?.Command)
        {
            case VoltaChatFrames.LogIn:
                return LogInAsync(ask.AccessToken, stop);

            case VoltaChatFrames.FetchChatBox when IsLoggedIn && ask.RoomName is { } name && _rooms.TryGetValue(name, out var gameId):
                return FetchAsync(name, gameId, stop);

            case VoltaChatFrames.Chat when IsLoggedIn && ask.RoomName is { } name && _rooms.TryGetValue(name, out var gameId):
                return SayAsync(gameId, ask.Content, stop);

            default:
                // A ping, a room of no game of this host, a command before the login: nothing to answer.
                return Task.CompletedTask;
        }
    }

    private async Task LogInAsync(string? token, CancellationToken stop)
    {
        if (IsLoggedIn)
        {
            // Once a socket: a second login is answered as the first was, the session kept.
            Send(VoltaChatFrames.LoggedIn());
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
            // Not a refusal: the page tries again (1013) with the same token.
            Log.LoginUnavailable(_logger, DatabaseWork.Describe(ex));
            Close(Closing.TryAgainLater);
            return;
        }

        if (session is null)
        {
            Send(VoltaChatFrames.Refused());
            Close(Closing.Normal);
            return;
        }

        Volatile.Write(ref _session, session);
        Send(VoltaChatFrames.LoggedIn());
    }

    /// <summary>The room's history, the socket listening to it from before it is read: a page has one room (the first it asks).</summary>
    private async Task FetchAsync(string name, short gameId, CancellationToken stop)
    {
        lock (_gate)
        {
            if (_room is not null && _room != name)
            {
                return;
            }

            _room = name;
            _held ??= [];
            _listening ??= _chat.Listen(gameId, this);
        }

        // A history the database could not give is what this host's memory holds (the core's chat): never an error.
        var history = await _chat.RecentAsync(gameId, stop);

        List<LivestreamChatLine> held;
        lock (_gate)
        {
            Send(VoltaChatFrames.Box(name, history));
            held = _held ?? [];
            _held = null;
            foreach (var line in held)
            {
                if (!history.Contains(line) && VoltaChatFrames.Told(name, line) is { } told)
                {
                    Send(told);
                }
            }
        }
    }

    /// <summary>A line of the page's: the room's rules decide; kept, it comes back as every line does. Refused, nothing is told.</summary>
    private async Task SayAsync(short gameId, string? content, CancellationToken stop)
    {
        var session = Volatile.Read(ref _session)!;
        if (await _chat.SayAsync(gameId, session, content, stop) is { } refusal)
        {
            Log.LineRefused(_logger, gameId, session.PlayerId, refusal);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Volta chat (player {PlayerId}): too slow to take its messages; cut off")]
        public static partial void TooSlow(ILogger logger, long playerId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Volta chat: a login could not be checked ({Reason}); the page tries again")]
        public static partial void LoginUnavailable(ILogger logger, string reason);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Volta chat (game {GameId}, player {PlayerId}): a line refused ({Refusal})")]
        public static partial void LineRefused(ILogger logger, short gameId, long playerId, LivestreamChatRefusal refusal);
    }

    private readonly record struct Outgoing(byte[]? Message, Closing? Close);
}
