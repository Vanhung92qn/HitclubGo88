using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Platform.Core.Identity;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.Live.C5;

/// <summary>
/// One C5 live page's game socket (docs/THIET-KE-LIVE.md §6.2, C3b step 3): JSON objects <c>{code, …}</c>, one a WebSocket text
/// message, both ways (C5BCLNetWorkHandler.ts:104-126, 133-175, 195-221). Its ticket stood for a live login at admission
/// (<see cref="C5LiveHosting"/>): the socket is that login's, for the one game its URL names. The page's commands go to the game's
/// seat (<see cref="IC5LiveSeat.HandleAsync"/>); the table as this host reads it goes to the seat at each change, and after a second
/// in which nothing was sent (<see cref="Heartbeat"/>): every family closes a socket that stays silent.
/// </summary>
/// <remarks>
/// <para>
/// The transport keeps the rules of every socket of the host (<see cref="SocketConnection"/>): one writer; a client that stops reading
/// is cut off, never waited for (<see cref="SendQueueCapacity"/>); a close sends what was queued before it, and a client that does
/// not answer it is cut off <see cref="SocketConnection.CloseGrace"/> after.
/// </para>
/// <para>
/// The seat is called on ONE work loop, one call at a time: a command or a tell, never two at once. A seat that throws ends the socket
/// (1011): a game in a state nobody knows is not served on, and the page reconnects. Nothing here decides money: a bet goes through
/// the bets' way, which decides it on the login's state in its ledger transaction (LiveBetRefusal.SessionEnded).
/// </para>
/// </remarks>
internal sealed partial class C5LiveSocket : IC5Socket
{
    /// <summary>The largest message read: a bet on every gate of a table is well under it.</summary>
    public const int MaxMessageBytes = 16 * 1024;

    /// <summary>Messages waiting for a slow client. Full means it stopped reading: it is cut off, nothing else waits.</summary>
    public const int SendQueueCapacity = 256;

    /// <summary>Commands and tells waiting for the seat; the page's commands wait for room, a tell that finds none is dropped.</summary>
    public const int WorkQueueCapacity = 64;

    /// <summary>
    /// Nothing sent for this long: the seat is asked for the table as it stands. Rồng Hổ and Tài Xỉu JP close a socket silent for 3 s
    /// (C5_RHLNetworkController.ts:66-75): a second leaves room for a slow second.
    /// </summary>
    public static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(1);

    /// <summary>
    /// What a ticket that stands for nobody — or a login that ended — is told on Sunwin's wire (<see cref="SunwinC5Dialect"/>): the code
    /// of both families with a branch for it. Sicbo
    /// and Baccarat read <c>"Anonymous" == user || 400 == code</c> and ask a new ticket (C5SBL_WebSocketHandler.ts:16-20); Rồng Hổ and
    /// Tài Xỉu JP read <c>ANONYMOUS_NETWORK = 400</c> and <c>user == "Anonymous"</c>, and close the game (C5_RHLDefine.ts:48,
    /// C5_RHLViewController.ts:569, 748). Bầu Cua and the two Xóc Đĩa have no branch: they ask a new ticket at their next reconnect
    /// (C5BCLGameController.ts:95-106).
    /// </summary>
    internal static readonly byte[] TicketEndedFrame = """{"code":400,"user":"Anonymous"}"""u8.ToArray();

    private readonly WebSocket _socket;
    private readonly IC5LiveGame _game;
    private readonly IC5Dialect _dialect;
    private readonly LiveTables _tables;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly TokenBucket _messages;
    private readonly Channel<Outgoing> _outbox = Channel.CreateBounded<Outgoing>(
        new BoundedChannelOptions(SendQueueCapacity) { SingleReader = true, SingleWriter = false, FullMode = BoundedChannelFullMode.Wait });

    private readonly Channel<Work> _work = Channel.CreateBounded<Work>(
        new BoundedChannelOptions(WorkQueueCapacity) { SingleReader = true, SingleWriter = false, FullMode = BoundedChannelFullMode.Wait });

    private IC5LiveSeat? _seat;
    private long _sentAt;
    private int _closing;

    /// <param name="pageGameId">The <c>gameId</c> the page named in its URL, as it spelled it (<see cref="PageGameId"/>).</param>
    /// <param name="dialect">The host's wire: what the socket is told when its login ends while it is open, and when a bet or tip is refused.</param>
    public C5LiveSocket(
        WebSocket socket,
        Session session,
        IC5LiveGame game,
        string pageGameId,
        IC5Dialect dialect,
        LiveTables tables,
        TimeProvider time,
        ILogger logger)
    {
        _socket = socket;
        Session = session;
        _game = game;
        PageGameId = pageGameId;
        _dialect = dialect;
        _tables = tables;
        _time = time;
        _logger = logger;
        _messages = new TokenBucket(time, game.MessageBudget.Burst, game.MessageBudget.Interval);
        _sentAt = time.GetTimestamp();
    }

    /// <summary>The login the socket's ticket stood for at admission.</summary>
    public Session Session { get; }

    public long PlayerId => Session.PlayerId;

    public long LoginId => Session.LoginId;

    /// <summary>The game the socket's URL named.</summary>
    public short GameId => _game.GameId;

    /// <summary>
    /// The <c>gameId</c> the page named in its URL, exactly as it spelled it — what its commands name: on Sunwin's wire the game's own
    /// (<see cref="IC5LiveGame.WireGameId"/>, the one the URL is matched to, ordinal), on the generation-B clients' their <c>lctp_*</c> id:
    /// they put one config's <c>gameId</c> in the URL and in every command they send (C5XocDiaLiveBigWinBuild.ts:7251-7261, 7268-7271, the
    /// same in the eight bundles; docs/cong/THIET-KE-C5-DOI-B.md §2.2).
    /// </summary>
    public string PageGameId { get; }

    private bool IsClosing => Volatile.Read(ref _closing) != 0;

    /// <summary>
    /// A socket whose ticket stands for nobody, just accepted: told so (<paramref name="frame"/>, its wire's: <see cref="TicketEndedFrame"/>
    /// on Sunwin's), then closed with 1008; nothing of it is read but its close. Within <see cref="SocketConnection.CloseGrace"/>, or it is
    /// cut off.
    /// </summary>
    public static async Task TellTicketEndedAsync(WebSocket socket, byte[] frame, TimeProvider time, CancellationToken aborted)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(frame);
        using var grace = new CancellationTokenSource(SocketConnection.CloseGrace, time);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(aborted, grace.Token);
        try
        {
            await socket.SendAsync(frame, WebSocketMessageType.Text, endOfMessage: true, bounded.Token);
            await socket.CloseOutputAsync(Closing.LoginEnded.Status, Closing.LoginEnded.Reason, bounded.Token);
            var buffer = new byte[MaxMessageBytes];
            while ((await socket.ReceiveAsync(buffer.AsMemory(), bounded.Token)).MessageType != WebSocketMessageType.Close)
            {
                // What the page sent before it read the frame: not answered.
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException)
        {
            socket.Abort();
        }
    }

    /// <summary>
    /// Serves the socket: reads until the page goes, is cut off, or answers a close; then lets the writer finish within the grace. The
    /// seat is made here, once.
    /// </summary>
    public async Task RunAsync(CancellationToken aborted)
    {
        _seat = _game.Seat(this);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        var writer = WriteLoopAsync(stop.Token);
        var worker = WorkLoopAsync(stop.Token);
        var teller = TellLoopAsync(stop.Token);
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
            // The page's close is answered; a close of ours is already queued, after what was queued before it.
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
            _work.Writer.TryComplete();
            await worker.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            await teller.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>A frame for the page, queued behind what is already; a client too slow to take it is cut off. Any thread.</summary>
    public void Send(JsonNode frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        Send(Encoding.UTF8.GetBytes(frame.ToJsonString()));
    }

    /// <summary>
    /// Whether a command of the page names another game than its URL did (<see cref="PageGameId"/>): the seat drops it, as the families
    /// drop a frame of another game. A command that names none is the page's game.
    /// </summary>
    public bool NamesAnotherGame(JsonObject command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command["gameId"] is JsonValue named && named.TryGetValue<string>(out var gameId) && gameId != PageGameId;
    }

    /// <summary>
    /// A bet or tip of the page refused by the seat, told on the host's wire (<see cref="IC5Dialect.Refusal"/>): <paramref name="sunwinFrame"/>,
    /// the frame the seat built as Sunwin's pages were always told, on Sunwin's; the code its bundle reads for <paramref name="refusal"/>'s
    /// kind on the generation-B clients'. Any thread.
    /// </summary>
    public void Refuse(C5Refusal refusal, JsonObject sunwinFrame) => Send(_dialect.Refusal(PageGameId, refusal, sunwinFrame));

    /// <summary>What the page reads beyond its seat's Sunwin frames (<see cref="IC5Dialect.ExtrasOf"/>): what it reads, never which portal.</summary>
    public C5Extras Extras => _dialect.ExtrasOf(PageGameId);

    /// <summary>102 BALANCE_UPDATE, the code every C5 bundle reads a balance in (RH:9790, SBW:10398, XD:7304-7306, BAC:7514-7516…).</summary>
    internal const int BalanceCode = 102;

    /// <summary>
    /// The player's balance, 102, to a page that reads it beyond its seat's frames (<see cref="C5Extras.Balance"/>): as the ledger's own
    /// transaction gave it back after its COMMIT, or as read after the round's settlement committed — never a 0 or an old one for one not read
    /// (CLAUDE.md rules 12, 19, 20). A page that does not read it is never told one. Any thread.
    /// </summary>
    public void TellBalance(long balance)
    {
        if (!Extras.Balance)
        {
            throw new InvalidOperationException($"The C5 page {PageGameId} reads no balance beyond its seat's frames.");
        }

        Send(new JsonObject { ["code"] = BalanceCode, ["balance"] = balance });
    }

    /// <summary>
    /// The balance a bet's or a tip's answer gave back (<c>LiveBetAnswer.Balance</c>, <c>LiveTipAnswer.Balance</c>: read under its lock in
    /// the money's own transaction, told after its COMMIT), as 102 to a page that reads it (<see cref="TellBalance"/>). Nothing to a page that
    /// does not, nor for an answer read back outside that transaction (null): never a balance not read. Any thread.
    /// </summary>
    public void TellBalanceIfAny(long? balance)
    {
        if (Extras.Balance && balance is { } read)
        {
            TellBalance(read);
        }
    }

    /// <summary>
    /// <paramref name="frame"/> with the Dealer round's number as its <c>roundId</c> on a page that tells a new round by it
    /// (<see cref="C5Extras.RoundId"/>), as it is on one that does not, nor for a table with no Dealer round yet (0: the page takes any
    /// non-empty string as a round, "0" too). The number never repeats on a table: it is the Dealer round's key in the database
    /// (<c>game.live_round</c>, game and session) and goes on past a new shoe (docs/cong/THIET-KE-C5-DOI-B.md §2.7).
    /// </summary>
    public JsonObject WithRoundId(JsonObject frame, long roundNumber)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (Extras.RoundId && roundNumber > 0)
        {
            frame["roundId"] = roundNumber.ToString(CultureInfo.InvariantCulture);
        }

        return frame;
    }

    /// <summary>
    /// A round the page bet in, voided and its stakes refunded, told on the host's wire (<see cref="IC5Dialect.RoundVoided"/>):
    /// <paramref name="sunwinFrame"/> on Sunwin's; on the generation-B clients', a code its bundle shows the words of. Any thread.
    /// </summary>
    public void TellRoundVoided(JsonObject sunwinFrame) => Send(_dialect.RoundVoided(PageGameId, sunwinFrame));

    /// <summary>The socket's login ended (the bus): told its wire's frame (<see cref="IC5Dialect.LoginEndedFrame"/>), then closed with 1008. Any thread.</summary>
    public void LoginEnded()
    {
        Send(_dialect.LoginEndedFrame);
        Close(Closing.LoginEnded);
    }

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

        if (!_outbox.Writer.TryWrite(new Outgoing(message, null)))
        {
            if (!IsClosing)
            {
                // Not a close that completed the queue meanwhile: the queue is full.
                Log.TooSlow(_logger, GameId, PlayerId);
                Abort();
            }

            return;
        }

        Volatile.Write(ref _sentAt, _time.GetTimestamp());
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

            // Past the game's budget the reading waits for the next message it earns (live-core-13): the page's messages arrive late,
            // never lost, never out of order — closing lost every command the page sent after it (its socket not OPEN, it drops them
            // silently), and a page that floods slows only itself. The host's socket cap and the per-address limit stand.
            while (!_messages.TryTake())
            {
                await Task.Delay(TimeSpan.FromTicks(Math.Max(_messages.UntilNext().Ticks, TimeSpan.TicksPerMillisecond)), _time, stop);
            }

            if (CommandOf(buffer.AsSpan(0, length)) is { } command)
            {
                try
                {
                    // Waits for room: a page that sends faster than its game answers is held back, never dropped.
                    await _work.Writer.WriteAsync(command, stop);
                }
                catch (ChannelClosedException)
                {
                    // The work loop ended — the socket is closing: what follows is read as the close's (above), and not answered.
                    continue;
                }
            }
        }
    }

    /// <summary>A command of the page: a JSON object with an integral <c>code</c>. Anything else is dropped, as the families drop it.</summary>
    private static Work? CommandOf(ReadOnlySpan<byte> message)
    {
        try
        {
            return JsonNode.Parse(message) is JsonObject frame && frame["code"] is JsonValue code && code.TryGetValue<int>(out var number)
                ? new Work(number, frame, null, Heartbeat: false)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task WorkLoopAsync(CancellationToken stop)
    {
        try
        {
            await foreach (var work in _work.Reader.ReadAllAsync(stop))
            {
                if (IsClosing)
                {
                    return;
                }

                try
                {
                    if (work.Command is { } command)
                    {
                        await _seat!.HandleAsync(work.Code, command, stop);
                    }
                    else
                    {
                        await _seat!.TellAsync(work.View!, work.Heartbeat, stop);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
                {
                    Log.SeatFailed(_logger, ex, GameId, PlayerId);
                    Close(Closing.ServerError);
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The socket ended.
        }
        finally
        {
            // Nothing more is handled: a read loop waiting for room in the queue is let go, to read the page's close.
            _work.Writer.TryComplete();
        }
    }

    /// <summary>
    /// The table to the seat: each change as this host reads it; and when nothing was sent for <see cref="Heartbeat"/> — a second after the
    /// later of the last frame queued and the last heartbeat — the table as it stands, so a seat with nothing to say is asked once a
    /// second, never in a loop.
    /// </summary>
    private async Task TellLoopAsync(CancellationToken stop)
    {
        var told = 0L;
        var heartbeatAt = _time.GetTimestamp();
        try
        {
            while (!stop.IsCancellationRequested && !IsClosing)
            {
                var quiet = Heartbeat - _time.GetElapsedTime(Math.Max(Volatile.Read(ref _sentAt), heartbeatAt));
                if (quiet <= TimeSpan.Zero)
                {
                    heartbeatAt = _time.GetTimestamp();
                    if (_tables.TableOf(GameId) is { } now)
                    {
                        // A version not told yet (read between two waits) is a change, told as one.
                        Tell(now, heartbeat: now.Version <= told);
                        told = Math.Max(told, now.Version);
                    }

                    continue;
                }

                using var timeout = new CancellationTokenSource(quiet, _time);
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(stop, timeout.Token);
                LiveTableView changed;
                try
                {
                    changed = await _tables.WaitForChangeAsync(GameId, told, wait.Token);
                }
                catch (OperationCanceledException) when (!stop.IsCancellationRequested)
                {
                    // Quiet for the rest of the second: the heartbeat is next.
                    continue;
                }

                told = changed.Version;
                Tell(changed, heartbeat: false);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The socket ended.
        }
    }

    /// <summary>A tell that finds the seat's queue full waits for nothing: the next change or the next second tells the table again.</summary>
    private void Tell(LiveTableView view, bool heartbeat) => _work.Writer.TryWrite(new Work(0, null, view, heartbeat));

    /// <summary>A message to send, or the close that ends the socket's sending.</summary>
    private readonly record struct Outgoing(byte[]? Message, Closing? Close);

    /// <summary>A command of the page, or a tell of the table.</summary>
    private readonly record struct Work(int Code, JsonObject? Command, LiveTableView? View, bool Heartbeat);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A C5 live socket of game {GameId} (player {PlayerId}) stopped reading: cut off")]
        public static partial void TooSlow(ILogger logger, short gameId, long playerId);

        [LoggerMessage(Level = LogLevel.Error, Message = "The C5 live game {GameId}'s seat failed (player {PlayerId}); the socket is closed with 1011")]
        public static partial void SeatFailed(ILogger logger, Exception exception, short gameId, long playerId);
    }
}
