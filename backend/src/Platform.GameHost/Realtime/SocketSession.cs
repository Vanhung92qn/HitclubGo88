using System.Net.WebSockets;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.House;
using Platform.GameHost.Realtime.Dialects;
using Platform.GameHost.Tables;
using Platform.Protocol.Dual;
using Platform.Protocol.Tables;
using Log = Platform.GameHost.Realtime.SocketLog;

namespace Platform.GameHost.Realtime;

/// <summary>
/// One client WebSocket (the lobby socket, zone "Simms", the minigame socket, zone "MiniGame", or the Dual socket, zone
/// "ShakeDisk" — docs/HOP-DONG-DUAL.md): its zones' logins over a <see cref="SocketConnection"/>. LogIn / LogOut, cmd 100
/// and 104 after a lobby LogIn, the zone requests of
/// <see cref="ZoneCommands"/>, and the lobby's pushes — cmd 310 and 104 (<see cref="LobbyDirectory"/>, docs/THIET-KE-P4.md
/// §4.6) — and, on a host that holds card tables, the room frames of the card-game zone (SocketSession.Rooms.cs;
/// docs/THIET-KE-P6.md §5.9); on a host with house-banked games, those of their rooms (SocketSession.Houses.cs;
/// docs/HOP-DONG-PHONG-NHA.md). Client sources under Client/assets/: GPM = lobby/_restored_scripts/r000/GamePlayManager.ts,
/// GNH = lobby/_restored_scripts/r003/GameNetworkHandler.ts, GNRH = lobby/_restored_scripts/r003/
/// GameNetworkReconnectHandler.ts, MGNH = minigame/_restored_scripts/r003/MiniGameNetworkHandler.ts, MGNC = minigame/
/// _restored_scripts/r002/MiniGameNodeController.ts, MGR = minigame/_restored_scripts/r000/CCMiniGameRoot.ts (lines as of
/// client commit d06eb84a). Contract: docs/HOP-DONG-DANG-NHAP.md.
/// </summary>
/// <remarks>
/// Beside the connection's read and write loops, two of its own: the WORK loop handles the frames that need the database,
/// one at a time and in order (a LogOut before the LogIn after it); the SUPERVISOR closes a socket that never logs in, or
/// that another part asks to close. Everything a client can make a socket do is bounded (review rounds 1-4): frame size
/// and shape, frame rate, queued work, database work and its duration, sessions per login, the time a close takes.
/// </remarks>
/// <param name="slot">
/// The table server's slot the socket's path names (<c>/ws/cardgame-s&lt;slot&gt;</c>, docs/THIET-KE-P6.md §4.4), or null
/// for the lobby's and the minigame's paths.
/// </param>
/// <param name="housePath">
/// The path of house rooms only the socket's path is (docs/HOP-DONG-PHONG-NHA.md §4, <c>ws_bc</c>): its zone requests are
/// the path's own, and no frame of it reaches a card table. Null for every other path.
/// </param>
internal sealed partial class SocketSession(
    WebSocket socket,
    IIdentityService identity,
    SocketRegistry registry,
    TimeProvider time,
    ILogger logger,
    SocketServices services,
    int? slot = null,
    HouseSocketPath? housePath = null) : ISocketProtocol, ILobbyListener
{
    /// <summary>A session without a host (the close tests): its own database door, commands and meters, on the wire it is given.</summary>
    public SocketSession(WebSocket socket, IIdentityService identity, ILedgerAccounts ledger, SocketRegistry registry, TimeProvider time, ILogger logger, ISocketDialect dialect)
        : this(socket, identity, registry, time, logger, SocketServices.Standalone(dialect, ledger, time))
    {
    }

    /// <summary>The largest frame accepted (<see cref="SocketConnection.MaxMessageBytes"/>).</summary>
    public const int MaxMessageBytes = SocketConnection.MaxMessageBytes;

    /// <summary>
    /// A socket that has not logged in this long after opening is closed (1008 "no login"). The client logs in right
    /// after opening (GNH:46-48, MGNH:43-44). A socket left with no zone logged in — by a LogOut, a LogIn refused, a kick —
    /// has this long again, counted from then: the client's re-login sends its LogIn right after the LogOut's answer
    /// (GPM:284-287), and otherwise closes its sockets (client patch #2). Never closed by it once logged in, a socket that
    /// logged out left the registry yet stayed open for good: one account could hold any number of them and fill the
    /// host's socket cap (review P4.6 round 1). A LogIn queued or waiting on the database holds it off until it ends: a
    /// login waiting out a slow database is not "no login" (review round 3).
    /// </summary>
    public static readonly TimeSpan LoginDeadline = TimeSpan.FromSeconds(60);

    /// <summary>How often a deadline held off by a LogIn in progress looks again.</summary>
    private static readonly TimeSpan LoginInProgressPoll = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long a LogIn keeps trying a database that fails or does not answer. It never answers "busy" instead: the
    /// LogIn failure frame makes the client forget it was logged in (GPM:515-530: IS_LAST_LOGIN_SUCCEED = "false", no
    /// more reconnects), and the server cannot tell a page whose ping loop runs from a first login — every recovery of
    /// the client lands on a fresh socket (review round 3). So the LogIn waits, pings answered, and finishes when the
    /// database answers; only past this backstop does it close with 1013, a database down for that long.
    /// </summary>
    public static readonly TimeSpan LoginPatience = TimeSpan.FromMinutes(10);

    /// <summary>
    /// LogIns that read the database may come this many at once; then <see cref="LoginInterval"/> earns one more.
    /// The client sends one per socket at each (re)connect and tab return; a minigame re-login with the signature the
    /// socket is already logged in with (MGNC:831, MGR:57-60) is answered from memory and costs nothing.
    /// </summary>
    public const int LoginBurst = 10;

    public static readonly TimeSpan LoginInterval = TimeSpan.FromSeconds(5);

    /// <summary>Frames waiting for the database work of earlier ones. Full: the client floods LogIns or LogOuts.</summary>
    private const int WorkQueueCapacity = 16;

    /// <summary>
    /// Zone requests (type 6) that may be dropped hold at most this many places of the queue; one more is dropped
    /// unanswered, never a close. Behind a LogIn waiting out the database the client goes on polling — the table list
    /// every 5 s (TableListView.ts:256-265) — and a full queue closed the socket after 80 s (review round 4); the places
    /// left are for the LogOut and LogIn of a recovery. An <see cref="QueueClass.Ordered"/> request is never dropped.
    /// </summary>
    private const int ZoneRequestsQueued = 8;

    // The session's zones, each a role of its own: a frame's zone is mapped onto one by the socket's dialect (ISocketDialect.ZoneOf).
    internal const string LobbyZone = "Simms";
    internal const string MiniGameZone = "MiniGame";

    // The Dual socket's zone (docs/HOP-DONG-DUAL.md): the minigame zone's ways in all — a signature login, a registration
    // under its login, a push codec, a watch per plugin — but told of a kick, as the lobby is: its client reads [2,true,R].
    internal const string DualZone = DualWire.Zone;

    // Request types (Define.ts:1147-1153).
    private const long LogInRequest = 1;
    private const long LogOutRequest = 2;
    private const long ZonePluginRequest = 6;

    // Work of the server's own, never a client's frame (types are client-sent and non-negative): a kick, and the lobby's
    // pushes (docs/THIET-KE-P4.md §4.6).
    private const long KickRequest = -1;
    private const long BalancePush = -2;
    private const long TickerPush = -3;
    private const long WatchPush = -4;
    private const long FollowTurn = -7;

    // What a watch's turn carries as its frame: nothing — one array for them all, never read or written (a new one for
    // every zone at every narration was garbage on the fan-out path; P5.6, P-1).
    private static readonly JsonArray NoFrame = [];

    // _loggedOutEpoch once the deadline after a logout closed the socket: a LogIn finishing then is late.
    private const int ClosedForNoLogin = int.MinValue;

    // _loginState: one compare-and-swap decides between the login deadline and a LogIn finishing at the same moment.
    private const int NeverLoggedIn = 0;
    private const int LoggedInOnce = 1;
    private const int ClosingForNoLogin = 2;

    private static readonly TimeSpan[] LoginBackoff =
        [TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8)];

    private readonly SocketConnection _connection = new(socket, time, logger, services.Metrics, services.Dialect);
    private readonly ISocketDialect _dialect = services.Dialect;
    private readonly DatabaseWork _database = services.Database;
    private readonly BalanceReader _balances = services.Balances;
    private readonly ZoneCommands _commands = housePath?.Commands ?? services.Commands;
    private readonly RetryJitter _jitter = services.Jitter;
    private readonly RealtimeMetrics _metrics = services.Metrics;
    private readonly LobbyDirectory _lobbies = services.Lobbies;
    private readonly TickerBoard _ticker = services.Ticker;
    private readonly BadgeQueue _badgeAsks = services.BadgeAsks;
    private readonly PlayerBudgets _playerBudgets = services.PlayerBudgets;
    private readonly PlayerRestrictions? _restrictions = services.Restrictions;

    // Written by the read loop, by kicks (the bus, the sweep, a registration meeting a tombstone) and by pushes (the bus).
    private readonly Channel<Work> _work = Channel.CreateBounded<Work>(
        new BoundedChannelOptions(WorkQueueCapacity) { SingleReader = true, SingleWriter = false, FullMode = BoundedChannelFullMode.Wait });

    private readonly TaskCompletionSource<Closing> _closeRequest = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Work loop only.
    private readonly TokenBucket _logins = new(time, LoginBurst, LoginInterval);
    private readonly Dictionary<RequestBudget, TokenBucket> _budgets = [];
    private Session? _lobby;
    private Session? _miniGame;
    private string? _miniGameSignature;
    private Session? _dual;
    private string? _dualSignature;

    // Whether this socket's Dual zone is a live page's (zone "Livestream", docs/THIET-KE-LIVE.md §6.1; ISocketDialect.ZoneOf): set by the
    // read loop on the first such frame, read by the work loop when it words a refused LogIn.
    private volatile bool _speaksLivestream;
    private IDisposable? _lobbyRegistration;
    private IDisposable? _miniGameRegistration;
    private IDisposable? _dualRegistration;

    // This socket's place under the login it last authenticated as (SocketRegistry.Hold), and that login: taken at its first
    // LogIn, kept through LogOuts and LogIns refused, moved when it authenticates as another login, given up when it ends.
    private IDisposable? _place;
    private long _placeLogin;

    // The lobby's place in the directory, with the balances it shows: set exactly while the lobby is logged in.
    private LobbyMember? _lobbyMember;

    // The frame type each zone logged in with: a frame the server pushes there goes in it (C11, docs/THIET-KE-P4.md §2.1).
    private WebSocketMessageType _lobbyCodec = WebSocketMessageType.Binary;
    private WebSocketMessageType _miniGameCodec = WebSocketMessageType.Binary;
    private WebSocketMessageType _dualCodec = WebSocketMessageType.Binary;

    // The games the minigame zone watches, by plugin (docs/THIET-KE-P5.md §4.9): set by their cmd 1005, gone with the zone's
    // session. Work loop only.
    private readonly Dictionary<string, IZoneWatch> _watches = [];
    private MiniGameWatches? _miniGameWatches;

    // The same for the Dual zone: by plugin, set by a game's 1950, left by its 1951, gone with the zone's session.
    private readonly Dictionary<string, IZoneWatch> _dualWatches = [];
    private DualWatches? _dualZoneWatches;

    // 1 while a ticker push waits in the queue: it sends the lines current in its turn (the bus sets it, the work loop clears it).
    private int _tickerQueued;

    // The unread mails the lobby was last told of, and the lobby it was (a new LogIn starts again from 0): a wire whose bell is not
    // cmd 104's is told a mail arrived when they rise (ISocketDialect.MailArrived). _newsTold is the lobby's count of news publishes
    // at that same moment, which the news half of that bell rises with. Work loop only.
    private LobbyMember? _bellMember;
    private int _unreadTold;
    private long _newsTold;
    private long _newsAtJoin;

    // The ticker lines this lobby has already been shown (generation B: cmd 10, TickerBoard.Snapshot.Shown). The same push path
    // carries a bell or news event, which must not run the marquee again. Work loop only.
    private TickerBoard.Snapshot? _linesShown;

    private int _loginState;
    private int _loginsInProgress;

    // The deadline after a logout (LoginDeadline, §4.5.2): armed when the socket is left with no zone logged in, unless
    // one already runs; a LogIn's success moves the epoch on, and an armed deadline fires only if its epoch is still the
    // current one (one compare-and-swap).
    private int _loggedOutEpoch;

    // Work loop only: a deadline after a logout is armed and no LogIn has succeeded since. Logouts that follow keep its
    // start: a client sending LogOut over and over starts no timer of its own each time.
    private bool _loggedOutDeadlineArmed;
    private CancellationToken _stopping;
    private string? _miniGameLogInQueued;

    // Per declared command: 1 while a Foldable one waits in the queue (the read loop sets it, the work loop clears it).
    private int[]? _folded;

    private int[] Folded => Volatile.Read(ref _folded) ?? CreateFolded();

    public Task RunAsync(CancellationToken cancellationToken) => _connection.RunAsync(this, cancellationToken);

    /// <summary>
    /// Closes this socket because a newer session of the same login took its place (<see cref="SocketRegistry"/>). Only
    /// asked for here, on the newer socket's LogIn: the line is this socket's own, after its close (SuperviseAsync) — a line
    /// that threw here left this socket open and failed that LogIn with 1011 (review P4.6 round 8).
    /// </summary>
    public void Evict() => _closeRequest.TrySetResult(Closing.Replaced);

    /// <summary>
    /// The host is draining (<see cref="SocketDrain"/>): closed with 1012 "service restart", the replies already queued sent
    /// first. Any thread; a socket already closing keeps its own reason.
    /// </summary>
    public void Drain() => _closeRequest.TrySetResult(Closing.ServiceRestart);

    /// <summary>
    /// The login ended (docs/THIET-KE-P4.md §4.5.3): its zones are logged out in their turn on the work loop, in order with
    /// LogIn and LogOut — the answer to a LogOut already waiting goes out first (C6). A full queue closes the socket at once:
    /// its login ended, closing is the right outcome. Any thread.
    /// </summary>
    public void Kick(long loginId, LoginEnd reason)
    {
        if (!_work.Writer.TryWrite(new Work(KickRequest, "", [], default, null, -1, loginId, reason)))
        {
            // Only asked for, on the sweep's or the bus's thread: the line is this socket's own, after its close — a line
            // that threw here stopped the kicks of the login's other sockets (review P4.6 round 8).
            _closeRequest.TrySetResult(Closing.LoginEnded);
        }
    }

    /// <summary>
    /// The minigame zone, if <paramref name="loginId"/> has it in its turn, is handed to the game it follows unasked
    /// (<see cref="SocketRegistry.FollowMiniGame"/>). Not queued when the queue is full or the socket closing: never a close for it. Any
    /// thread.
    /// </summary>
    public void FollowMiniGame(long loginId) => _work.Writer.TryWrite(new Work(FollowTurn, "", NoFrame, default, null, -1, loginId));

    /// <summary>
    /// Balances wait in <paramref name="member"/> (<see cref="LobbyDirectory"/>): one work item shows them in their turn,
    /// after the frames queued before it. Not queued when the queue is full — a client flooding it — or the socket is
    /// closing: never a close for it; the balances wait for the next offer, and the client's next cmd 310 reads them anyway.
    /// Any thread.
    /// </summary>
    bool ILobbyListener.BalanceOffered(LobbyMember member)
    {
        if (_work.Writer.TryWrite(new Work(BalancePush, "", [], default, null, -1, Member: member)))
        {
            return true;
        }

        _metrics.Pushed(PushKind.Balance, PushOutcome.Dropped);
        Log.PushDropped(logger, PushKind.Balance);
        return false;
    }

    /// <summary>The ticker changed: one work item at most waits, and sends the lines current in its turn. Any thread.</summary>
    void ILobbyListener.TickerChanged() => QueueTickerPush();

    /// <summary>
    /// News was published: a wire that counts its unread news by a call of its own is nudged to ask again, even when the lobby's cmd 104
    /// says what it said before (<see cref="ISocketDialect.CountsInboxByItself"/>). On any other wire the frame carries the news mark
    /// itself, and TickerChanged has already queued the push if it moved. Any thread.
    /// </summary>
    void ILobbyListener.NewsPublished()
    {
        if (_dialect.CountsInboxByItself)
        {
            QueueTickerPush();
        }
    }

    private void QueueTickerPush()
    {
        if (Interlocked.Exchange(ref _tickerQueued, 1) == 1)
        {
            return;
        }

        if (!_work.Writer.TryWrite(new Work(TickerPush, "", [], default, null, -1)))
        {
            Volatile.Write(ref _tickerQueued, 0);
            _metrics.Pushed(PushKind.Ticker, PushOutcome.Dropped);
            Log.PushDropped(logger, PushKind.Ticker);
        }
    }

    /// <summary>
    /// A LogIn gives up once the database has failed it for <see cref="LoginPatience"/> or more — past it, not before:
    /// giving up as soon as the next pause would cross it closed up to 8 s short of the contract's 10 minutes (review
    /// round 6).
    /// </summary>
    internal static bool PatienceExhausted(TimeSpan waited) => waited >= LoginPatience;

    Task ISocketProtocol.RunAsync(CancellationTokenSource stop)
    {
        _stopping = stop.Token;
        return Task.WhenAll(WorkLoopAsync(stop.Token), SuperviseAsync(stop));
    }

    void ISocketProtocol.InputEnded() => _work.Writer.TryComplete();

    void ISocketProtocol.Released()
    {
        // Every loop has ended and the queue is complete: a push still in it was never sent. Counted, as a refused one is —
        // the work loop ends at its first close, and every push queued behind it went uncounted (review P4.6 round 5).
        while (_work.Reader.TryRead(out var work))
        {
            if (work.Type is BalancePush or TickerPush)
            {
                _metrics.Pushed(work.Type == BalancePush ? PushKind.Balance : PushKind.Ticker, PushOutcome.Dropped);
            }
        }

        _lobbyRegistration?.Dispose();
        _miniGameRegistration?.Dispose();
        _dualRegistration?.Dispose();
        _place?.Dispose();
        _lobbyMember?.Dispose();
        ForgetWatches();
        ForgetDualWatches();
        EndRoom();
        EndHouse();
        Count(LobbyZone, _lobby, null);
        Count(MiniGameZone, _miniGame, null);
        Count(DualZone, _dual, null);
    }

    /// <summary>One frame as it arrives, on the read loop: queued for the work loop. Null to read on; otherwise how to close.</summary>
    Closing? ISocketProtocol.OnFrame(long type, string zone, JsonArray items, WebSocketMessageType codec)
    {
        // The zone the frame names, as the session's own: Sunwin's Aviator and live pages are served where the Dual zone is.
        zone = _dialect.ZoneOf(zone, out var livePage);
        if (livePage)
        {
            _speaksLivestream = true;
        }

        switch (type)
        {
            case LogInRequest or LogOutRequest or ZonePluginRequest:
                var command = type == ZonePluginRequest ? _commands.Find(zone, items, _dialect) : -1;
                var queue = command >= 0 ? _commands[command].Queue : QueueClass.Droppable;
                if (queue == QueueClass.Foldable && Interlocked.Exchange(ref Folded[command], 1) == 1)
                {
                    Log.ZoneRequestFolded(logger, zone, _commands[command].Plugin, _commands[command].Command);
                    return null;
                }

                if (type == ZonePluginRequest && queue != QueueClass.Ordered && _work.Reader.Count >= ZoneRequestsQueued)
                {
                    if (queue == QueueClass.Foldable)
                    {
                        // Never queued: the next one may be.
                        Volatile.Write(ref Folded[command], 0);
                    }

                    Log.ZoneRequestDropped(logger, zone);
                    return null;
                }

                var miniGameSignature = type == LogInRequest && zone == MiniGameZone ? _dialect.CredentialOf(items) : null;
                if (miniGameSignature is not null && Volatile.Read(ref _miniGameLogInQueued) == miniGameSignature)
                {
                    // The minigame sends its LogIn again at every tab return (MGR:57-60), answered or not: behind one waiting
                    // out the database they piled up to 1008 (review round 5). The one waiting answers for them all.
                    Log.LogInFolded(logger);
                    return null;
                }

                if (type == LogOutRequest && zone == MiniGameZone)
                {
                    // A LogIn after this LogOut is a new login, not the waiting one again: folded into it, it went unanswered
                    // and the zone stayed logged out (review round 6). The waiting one's release then finds nothing to clear.
                    Volatile.Write(ref _miniGameLogInQueued, null);
                }

                if (type == LogInRequest)
                {
                    // Counted from the moment it is queued: the login deadline waits for its outcome.
                    Interlocked.Increment(ref _loginsInProgress);
                }

                if (miniGameSignature is not null)
                {
                    // Before the write: once queued, the work loop may finish it at once and clear the mark.
                    Volatile.Write(ref _miniGameLogInQueued, miniGameSignature);
                }

                if (!_work.Writer.TryWrite(new Work(type, zone, items, codec, miniGameSignature, command, ReadAt: time.GetTimestamp())))
                {
                    // Full (or completed: the socket is closing).
                    Log.OverBudget(logger, "queued frames");
                    return Closing.TooManyRequests;
                }

                return null;

            case TableWire.JoinRoomRequest or TableWire.LeaveRoomRequest or TableWire.RoomPluginRequest when zone == LobbyZone && TakesRoomFrame(type, items):
                return OnRoomFrame(type, zone, items, codec);

            default:
                Log.IgnoredType(logger, type);
                return null;
        }
    }

    private async Task WorkLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var work in _work.Reader.ReadAllAsync(cancellationToken))
            {
                Closing? closing;
                try
                {
                    closing = await HandleAsync(work, cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    // The close requested, then the line: a line that threw killed the loop with no close asked for — the socket
                    // lived on answering pings and nothing else, holding its place (review P4.6 round 7).
                    closing = Closing.ServerError;
                    _closeRequest.TrySetResult(Closing.ServerError);
                    Log.HandlerFailed(logger, ex);
                }

                if (closing is { } close)
                {
                    _closeRequest.TrySetResult(close);
                }

                if (work.Type == LogInRequest)
                {
                    // A LogIn stops counting as in progress only now, after the close it decided is requested: the deadlines
                    // read the two in the other order and, between them, saw neither — a LogIn that gave up after 10 minutes
                    // (1013) closed "no login" (1008) now and then (review P4.6 round 5: a test flaked).
                    Interlocked.Decrement(ref _loginsInProgress);
                }

                if (closing is not null)
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The session ended.
        }
    }

    private async Task<Closing?> HandleAsync(Work work, CancellationToken cancellationToken)
    {
        switch (work.Type)
        {
            case LogInRequest:
                var turn = time.GetTimestamp();
                string? result = null;
                try
                {
                    Closing? closing;
                    (closing, result) = await LogInAsync(work, cancellationToken);
                    return closing;
                }
                finally
                {
                    _metrics.LoggedIn(
                        ZoneTag(work.Zone),
                        result ?? (cancellationToken.IsCancellationRequested ? LogInResult.Ended : LogInResult.Failed),
                        time.GetElapsedTime(turn));
                    // The paths that answer released it before their reply; this covers the ones that close instead.
                    ReleaseMiniGameLogIn(work);
                }

            case LogOutRequest:
                // [2, zone]: the socket stays open — the client often logs in again on it right away (GPM:284-287) — for
                // LoginDeadline, when no zone of it is logged in any more (SetSession).
                SetSession(work.Zone, null, null);
                return _connection.Reply(work.Codec, _dialect.LoggedOut());

            case KickRequest:
                return Kicked(work.KickedLogin, work.KickReason);

            case BalancePush:
                return ShowOfferedBalances(work.Member!);

            case TickerPush:
                return SendTicker();

            case WatchPush:
                return await SendWatchedAsync(work.Watch!, cancellationToken);

            case FollowTurn:
                FollowUnasked(work.KickedLogin);
                return null;

            case TableWire.JoinRoomRequest:
                return OfHouse(work) ? await HouseJoinAsync(work, cancellationToken) : await JoinRoomAsync(work, cancellationToken);

            case TableWire.LeaveRoomRequest:
                return OfHouse(work) ? await HouseLeaveAsync(work, cancellationToken) : await LeaveRoomAsync(work, cancellationToken);

            case TableWire.RoomPluginRequest:
                return OfHouse(work) ? await HouseCommandInTurnAsync(work, cancellationToken) : RoomCommandInTurn(work);

            case SeatTurn:
                return SendSeatFrames(work.Seat!);

            case HouseTurn:
                return await SendHouseFramesAsync(work.Watch!, cancellationToken);

            default:
                return await ZonePluginAsync(work, cancellationToken);
        }
    }

    /// <summary>
    /// [1, zone, …] with the credential the socket's dialect reads (Sunwin: [1, zone, "", "", {info, signature, …}], GNH:91-104,
    /// MGNH:72-84). Only the credential is checked: the rest is the client's, and the server trusts nothing it says. With how
    /// to close, how it ended (<see cref="LogInResult"/>).
    /// </summary>
    private async Task<(Closing? Closing, string Result)> LogInAsync(Work work, CancellationToken cancellationToken)
    {
        var (zone, items, codec) = (work.Zone, work.Items, work.Codec);
        if (!_dialect.ServesZone(zone))
        {
            return (_connection.Reply(codec, RefusedLogIn(zone, LoginEnd.None, IdentityMessages.Unsupported)), LogInResult.Refused);
        }

        var signature = _dialect.CredentialOf(items);
        if (signature is null)
        {
            SetSession(zone, null, null);
            return (_connection.Reply(codec, RefusedLogIn(zone, LoginEnd.None, IdentityMessages.SessionEnded)), LogInResult.Refused);
        }

        if (zone == MiniGameZone && _miniGame is not null && signature == _miniGameSignature)
        {
            // Sent again without a LogOut at every lobby (re)login and tab return (MGNC:831, MGR:57-60) with the signature
            // this socket is logged in with: answered from memory.
            ReleaseMiniGameLogIn(work);
            return (_connection.Reply(codec, _dialect.LogInSucceeded()), LogInResult.Remembered);
        }

        if (zone == DualZone && _dual is not null && signature == _dualSignature)
        {
            // As the minigame's: the signature this socket is logged in with, answered from memory. Unlike the minigame's, a
            // Dual LogIn is NOT folded on the read loop (OnFrame, _miniGameLogInQueued), on purpose: DualSocket never logs in
            // again on the same socket — init() on a socket already open only re-announces the login locally (DualSocket.ts:59),
            // and a reconnect opens a new socket — so there is no pile of LogIns to fold, and _logins still caps a flood.
            return (_connection.Reply(codec, _dialect.LogInSucceeded()), LogInResult.Remembered);
        }

        if (!_logins.TryTake())
        {
            Log.OverBudget(logger, "logins");
            return (Closing.TooManyRequests, LogInResult.OverBudget);
        }

        // A socket on a table server's path is met at that slot's door, before any read of the database for it.
        if (zone == LobbyZone && await AtTheDoorAsync(cancellationToken) is { } shut)
        {
            return shut;
        }

        var started = time.GetTimestamp();
        // The lobby's place in the directory, taken before its balances are read: handed to the lobby if this LogIn logs it
        // in, given up otherwise — however the LogIn ends.
        LobbyMember? joined = null;

        // On the lobby's path: this LogIn asked where its player stands with the card tables, once, and was not told.
        var standingGivenUp = false;
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                Session? session;
                var end = LoginEnd.None;
                PlayerBalances balances = default;
                Standing standing = default;
                long? seatElsewhere = null;
                Exception? failure = null;
                try
                {
                    session = await _database.BoundedAsync(token => identity.AuthenticateSocketAsync(signature, token), cancellationToken);
                    if (session is null)
                    {
                        // Refused: why, for the answer (docs/THIET-KE-P4.md §4.5.2) — one more query, on the rare path only.
                        end = await _database.BoundedAsync(token => identity.WhyLoginEndedAsync(signature, token), cancellationToken);
                    }
                    else if (zone == LobbyZone)
                    {
                        // Joined BEFORE the read (LobbyDirectory): a change the ledger commits after the read is pushed to
                        // this lobby, queued behind this LogIn; one committed before is in the read.
                        if (joined?.PlayerId != session.PlayerId)
                        {
                            joined?.Dispose();
                            joined = _lobbies.Join(session.PlayerId, this);
                        }

                        // Read BEFORE answering: a lobby must never say "logged in" without a balance. With those of every
                        // lobby logging in at this moment (BalanceReader): after a colour switch they all do. On a host
                        // that holds card tables the balances come with where the player stands with them, in one
                        // read of its own — which the lobby's path asks once and does not wait on: without it, the
                        // balances are read as on any host. A table server's path waits for it, as for any read.
                        Standing? read = null;
                        if (Standings is { } tables && !standingGivenUp)
                        {
                            read = slot is null
                                ? await LobbyStandingAsync(tables, session.PlayerId, cancellationToken)
                                : await StandingAsync(tables, session.PlayerId, cancellationToken);
                            standingGivenUp = read is null;
                        }

                        if (read is { } stands)
                        {
                            standing = stands;
                            balances = stands.Balances;

                            // A client that plays every seat on this one socket, with a seat at ANOTHER slot's table: its cmd 100
                            // cannot send it there, and without lr its page gives the table up (docs/cong/go88/THIET-KE-BAN-CHOI.md
                            // §2, D1). The socket is closed instead — from the one read of where the player stands, no other —
                            // and it reconnects until the door of that slot answers it.
                            if (slot is { } own && !_dialect.FollowsServerId && stands.LastRoom is { } room && room.ServerId != own)
                            {
                                seatElsewhere = room.ServerId;
                            }
                        }
                        else
                        {
                            balances = await _balances.AskAsync(session.PlayerId, cancellationToken);
                        }

                        // No card seat to send the page back to: a house room its socket ended at without a leave, kept by its
                        // game (IHouseRoomGame.AwayRoom) — the classic Xóc Đĩa's page reconnects whenever it is shown again.
                        if (slot is null && standing.LastRoom is null && _houses?.AwayRoom(session.PlayerId) is { } away)
                        {
                            standing = standing with { LastRoom = new TableLastRoom(away.RoomId, ServerId, away.GameId) };
                        }
                    }
                    else if (_speaksLivestream)
                    {
                        // A Sunwin live page's cmd 100 carries the balances, and the page takes them as the player's: it sets
                        // GameConfigManager.gold and safe from them and paints its balance (TaiXiuLiveStreamNetwordHandler.ts:162-177,
                        // XocDiaLiveStreamNetworkHandler.ts:189-203) — with nothing read it showed 0 and refused every bet and tip as
                        // "not enough" until the next round's refresh-money (the owner, 2026-11-17). Read as a lobby reads them; no
                        // directory, no standing: the live page is told nothing more.
                        balances = await _balances.AskAsync(session.PlayerId, cancellationToken);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    session = null;
                    failure = ex;
                }

                if (failure is null)
                {
                    ReleaseMiniGameLogIn(work);
                    if (session is null)
                    {
                        SetSession(zone, null, null);
                        return (_connection.Reply(codec, RefusedLogIn(zone, end, IdentityMessages.WhyLoginEnded(end))), LogInResult.Refused);
                    }

                    if (seatElsewhere is { } seatSlot)
                    {
                        Log.SeatElsewhere(logger, seatSlot, slot!.Value);
                        return (Closing.SeatElsewhere, LogInResult.SeatElsewhere);
                    }

                    var loggedIn = LoggedIn(zone, session, signature, balances, joined, codec, standing);
                    if (loggedIn.Result == LogInResult.Succeeded)
                    {
                        if (zone == LobbyZone && loggedIn.Closing is null)
                        {
                            // Its bell and news mark, read AFTER this reply — the LogIn's way stays as it was measured — on the
                            // door's background lane: a second cmd 104 when they show something (docs/HOP-DONG-TAI-KHOAN-SANH.md §3.4).
                            _badgeAsks.Ask(joined!);
                        }

                        // The lobby holds it now.
                        joined = null;
                        if (loggedIn.Closing is null && _dialect.TellsNotices && standing.Notices is { IsDefaultOrEmpty: false } shown)
                        {
                            // Their frames are in the send queue, behind cmd 100 and 104.
                            await MarkShownAsync(_rooms!, shown, cancellationToken);
                        }
                    }

                    return loggedIn;
                }

                if (!DatabaseWork.IsTransient(failure))
                {
                    // A broken invariant or a bug, not a slow database: trying again would fail again (review round 3).
                    Log.LogInFailed(logger, failure);
                    return (Closing.ServerError, LogInResult.Failed);
                }

                if (PatienceExhausted(time.GetElapsedTime(started)))
                {
                    // Never "busy": see LoginPatience. The zone's session, if any, is left as it is.
                    Log.LogInGaveUp(logger, attempt, DatabaseWork.Describe(failure));
                    return (Closing.TryAgainLater, LogInResult.GaveUp);
                }

                // Spread: the LogIns an outage failed together must not all come back at the same instant (RetryJitter).
                var pause = _jitter.Spread(LoginBackoff[Math.Min(attempt, LoginBackoff.Length) - 1]);

                if (attempt == 1)
                {
                    // One line, no stack trace: during an outage every waiting LogIn writes one (review round 5).
                    Log.LogInWaiting(logger, DatabaseWork.Describe(failure));
                }
                else
                {
                    Log.LogInRetry(logger, attempt);
                }

                await Task.Delay(pause, time, cancellationToken);
            }
        }
        finally
        {
            // Nothing is pushed to a lobby that is not there.
            joined?.Dispose();
        }
    }

    /// <param name="member">The lobby's place in the directory (null for the minigame): its balances shown from now on.</param>
    /// <param name="standing">
    /// Where the lobby's player stands with the card tables, on a socket that reaches them: the room cmd 100 sends its
    /// page back to (<c>lr</c>), and the notices that follow cmd 104, each a toast (cmd 1). Nothing of it otherwise.
    /// </param>
    private (Closing? Closing, string Result) LoggedIn(
        string zone,
        Session session,
        string signature,
        PlayerBalances balances,
        LobbyMember? member,
        WebSocketMessageType codec,
        Standing standing)
    {
        // The ticker read AFTER the lobby joined the directory: a change since then is pushed to it, behind this reply. Which
        // frames answer which zone is the dialect's (Sunwin: cmd 100 and 104 to the lobby, cmd 100 to a live page, nothing more to
        // the minigame and the Dual zone).
        var reply = SocketConnection.Encode(
            codec, _dialect.LoggedIn(zone, _speaksLivestream, new LoggedInView(session, balances, standing.LastRoom, _ticker.Lines, standing.Notices)));

        // The login deadline fired first: the socket is closing with "no login", and a "logged in" now would contradict it.
        if (Interlocked.CompareExchange(ref _loginState, LoggedInOnce, NeverLoggedIn) == ClosingForNoLogin || !DisarmLoggedOutDeadline())
        {
            return (null, LogInResult.Late);
        }

        if (zone == LobbyZone)
        {
            _lobbyCodec = codec;
            member!.TryShow(balances);
        }
        else if (zone == DualZone)
        {
            _dualCodec = codec;
        }
        else
        {
            _miniGameCodec = codec;
        }

        SetSession(zone, session, signature, member);
        var closing = _connection.Enqueue(reply);
        if (closing is null && zone == MiniGameZone)
        {
            FollowUnasked(session.LoginId);
        }

        return (closing, LogInResult.Succeeded);
    }

    /// <summary>Work loop: the minigame zone, while <paramref name="loginId"/> has it, handed to the game it follows unasked.</summary>
    private void FollowUnasked(long loginId)
    {
        if (_commands.Follower is { } follower && _miniGame is { } session && session.LoginId == loginId)
        {
            follower.Reached(session, _miniGameWatches ??= new MiniGameWatches(this));
        }
    }

    /// <summary>
    /// A zone request in its turn: its fold released, its zone's login and its budget checked, then its handler. One no
    /// game host serves — MiniGame taixiuPlugin 1005 and lobbyPlugin 10001 after every minigame LogIn (MGNC:831) — needs no
    /// answer this phase: one debug line.
    /// </summary>
    private async Task<Closing?> ZonePluginAsync(Work work, CancellationToken cancellationToken)
    {
        var (zone, items, codec) = (work.Zone, work.Items, work.Codec);
        if (work.Command < 0)
        {
            var plugin = items.Count > 2 && FrameValues.TryText(items[2], out var name) ? name : "";
            var number = items.Count > 3 && items[3] is JsonObject body && _dialect.TryReadCommand(body["cmd"], out var cmd) ? cmd : -1;
            Log.IgnoredPlugin(logger, zone, plugin, number);
            return null;
        }

        var command = _commands[work.Command];
        if (command.Queue == QueueClass.Foldable)
        {
            Volatile.Write(ref Folded[work.Command], 0);
        }

        var session = zone == LobbyZone ? _lobby : zone == MiniGameZone ? _miniGame : zone == DualZone ? _dual : null;
        var lobby = zone == LobbyZone ? _lobbyMember : null;
        IZoneWatches? watches = zone == MiniGameZone
            ? _miniGameWatches ??= new MiniGameWatches(this)
            : zone == DualZone ? _dualZoneWatches ??= new DualWatches(this) : null;
        if (command.RequiresLogin && session is null)
        {
            // A zone not logged in has nothing to answer with (the lobby's label keeps its value, GPM:420-428) — unless the
            // client waits for an answer whatever happens: a bet's toast, an overlay with no deadline (THIET-KE-P5 §4.10).
            return command.Handler is IZoneCommandRefusal refusal
                ? refusal.Refuse(new ZoneRequest(null, (JsonObject)items[3]!, codec, _connection, logger, lobby, watches, ServerId: ServerId), Unserved.NotLoggedIn)
                : null;
        }

        if (command.Budget is { } budget && !Spend(budget, session))
        {
            Log.ZoneRequestOverBudget(logger, zone, command.Plugin, command.Command);
            return command.Handler is IZoneCommandRefusal refusal
                ? refusal.Refuse(new ZoneRequest(session, (JsonObject)items[3]!, codec, _connection, logger, lobby, watches, ServerId: ServerId), Unserved.OverBudget)
                : null;
        }

        // The admin's ban of this person from the game the command stakes on (part B2, gate G1): refused in the command's own frame.
        if (command.Stake is { } stake && session is not null && stake.GameOf((JsonObject)items[3]!) is { } game
            && _restrictions?.Refusal(session.PlayerId, game) is { } banned)
        {
            return _connection.Reply(codec, stake.Refusal(game, banned));
        }

        // The admin's chat ban of this person, everywhere or in the game the line is said in (part B3, gate C5): refused in the game's own
        // frame; the line is told to nobody.
        if (command.Chat is { } chat && session is not null && chat.GameOf((JsonObject)items[3]!) is { } chatted
            && _restrictions?.ChatRefusal(session.PlayerId, chatted) is { } muted)
        {
            return _connection.Reply(codec, chat.Refusal(chatted, muted));
        }

        return await command.Handler.HandleAsync(
            new ZoneRequest(session, (JsonObject)items[3]!, codec, _connection, logger, lobby, watches, work.ReadAt, ServerId), cancellationToken);
    }

    /// <summary>
    /// The server id of the socket's path (docs/HOP-DONG-PHONG-NHA.md §4): a path of house rooms only's own
    /// (<see cref="HouseSocketPath.ServerId"/>), its slot on a table server's, 0 on the lobby's.
    /// </summary>
    private long ServerId => _housePath?.ServerId ?? slot ?? 0;

    /// <summary>Made once, by whichever loop gets there first; the other uses the same array.</summary>
    private int[] CreateFolded()
    {
        Interlocked.CompareExchange(ref _folded, new int[_commands.Count], null);
        return _folded!;
    }

    /// <summary>
    /// One request of <paramref name="budget"/>: this socket's — or its player's over every socket it holds on the host,
    /// when the budget says so (the table refuses such a budget on a command without a login: <see cref="ZoneCommands"/>).
    /// </summary>
    private bool Spend(RequestBudget budget, Session? session) =>
        budget.PerPlayer ? _playerBudgets.TryTake(budget, session!.PlayerId) : BudgetOf(budget).TryTake();

    private TokenBucket BudgetOf(RequestBudget budget)
    {
        if (!_budgets.TryGetValue(budget, out var bucket))
        {
            _budgets[budget] = bucket = new TokenBucket(time, budget.Burst, budget.Interval);
        }

        return bucket;
    }

    /// <summary>
    /// The zone's session, and its registration under the LOGIN it authenticated as — not under the handle the socket was
    /// admitted with: the client reuses an open minigame socket for the next account (MGNH:41, 68), and a handle is no
    /// secret, so registering by it let anyone holding one evict the player's sockets (review round 3). The zone's old
    /// registration is given up before the new one is taken. The socket's place, which the per-login cap counts, is
    /// another book (<see cref="SocketRegistry.Hold"/>): the same login keeps it — a re-login at the cap, the minigame's
    /// after every tab return, evicts nobody (review round 4) — and a logout keeps it (review P4.6 round 2).
    /// The lobby's place in the <see cref="LobbyDirectory"/> goes with its session: a lobby logged out hears no more pushes.
    /// </summary>
    /// <param name="member">The lobby's place in the directory, set with its session; null otherwise.</param>
    private void SetSession(string zone, Session? session, string? signature, LobbyMember? member = null)
    {
        if (zone == LobbyZone)
        {
            _lobbyRegistration?.Dispose();
            if (!ReferenceEquals(_lobbyMember, member))
            {
                _lobbyMember?.Dispose();
            }

            if (session?.LoginId != _lobby?.LoginId)
            {
                // The binding to a seat — or to a house room — was the login's that the zone had: logged out, kicked, or
                // another login's now.
                EndRoom();
                EndHouse();
            }

            Count(zone, _lobby, session);
            _lobby = session;
            _lobbyMember = session is null
                ? null
                : member ?? throw new ArgumentNullException(nameof(member), "A lobby logs in with its place in the directory.");

            // What the LogIn's own answer already sent the lobby to the inbox's count for: news published AFTER this moment is news this
            // socket must still be nudged about, even when the nudge would be its very first push (SendMailBell).
            Volatile.Write(ref _newsAtJoin, _lobbyMember?.NewsPublishes ?? 0);
            _lobbyRegistration = session is null ? null : registry.Register(session.LoginId, this);
        }
        else if (zone == MiniGameZone)
        {
            // What the zone watched was for the session it had: a new one sends its cmd 1005 again (MGNC:839).
            ForgetWatches();
            _miniGameRegistration?.Dispose();
            Count(zone, _miniGame, session);
            _miniGame = session;
            _miniGameSignature = session is null ? null : signature;
            _miniGameRegistration = session is null ? null : registry.Register(session.LoginId, this);
        }
        else if (zone == DualZone)
        {
            // As the minigame's: what the zone watched was for the session it had — a new one sends its 1950 again.
            ForgetDualWatches();
            _dualRegistration?.Dispose();
            Count(zone, _dual, session);
            _dual = session;
            _dualSignature = session is null ? null : signature;
            _dualRegistration = session is null ? null : registry.Register(session.LoginId, this);
        }

        // The socket's place moves only to another login, given up first: the same login keeps it (a re-login at the cap
        // evicts nobody), and a logout keeps it — logging in and out over and over held a place only between the two, and
        // one account kept any number of sockets open (review P4.6 round 2).
        if (session is not null && (_place is null || _placeLogin != session.LoginId))
        {
            _place?.Dispose();
            _place = registry.Hold(session.LoginId, this);
            _placeLogin = session.LoginId;
        }

        // Left with no zone logged in — a LogOut, a LogIn refused, a kick: it must log in again within LoginDeadline.
        if (_lobby is null && _miniGame is null && _dual is null)
        {
            ArmLoggedOutDeadline();
        }
    }

    /// <summary>
    /// A kick in its turn (docs/THIET-KE-P4.md §4.5.2): each zone still logged in with that login is logged out — told as the
    /// dialect says, in the frame type it logged in with, or silently (Sunwin: the lobby and the Dual zone with [2,true,R], the
    /// minigame silently, C4) — each remembered signature forgotten with its session. A socket left with no zone logged in must log in again within
    /// <see cref="LoginDeadline"/>, unless the dialect closes it for that reason (the generation-B wire, for a login ended by time). A zone
    /// already logged out, or logged in since with another login, is left alone.
    /// </summary>
    private Closing? Kicked(long loginId, LoginEnd reason)
    {
        Closing? closing = null;
        var kicked = false;
        if (_lobby?.LoginId == loginId)
        {
            kicked = true;
            closing = Tell(_lobbyCodec, _dialect.Kicked(LobbyZone, reason));
            SetSession(LobbyZone, null, null);
        }

        if (_miniGame?.LoginId == loginId)
        {
            kicked = true;
            var told = Tell(_miniGameCodec, _dialect.Kicked(MiniGameZone, reason));
            closing ??= told;
            SetSession(MiniGameZone, null, null);
        }

        if (_dual?.LoginId == loginId)
        {
            kicked = true;
            var told = Tell(_dualCodec, _dialect.Kicked(DualZone, reason));
            closing ??= told;
            SetSession(DualZone, null, null);
        }

        if (kicked)
        {
            _metrics.Kicked(reason);
            Log.Kicked(logger, loginId, reason);

            // Closed, if the dialect says so, once no zone is logged in: what the kick told goes out first (CloseAsync sends the
            // queued frames before its close). A zone still logged in with another login keeps the socket.
            if (closing is null && _lobby is null && _miniGame is null && _dual is null && _dialect.ClosesWhenKicked(reason))
            {
                closing = Closing.KickedOut;
            }
        }

        return closing;
    }

    /// <summary>A frame to a zone, or nothing when the dialect tells it nothing.</summary>
    private Closing? Tell(WebSocketMessageType codec, JsonArray? frame) => frame is null ? null : _connection.Reply(codec, frame);

    /// <summary>
    /// Balances offered to a lobby, in their turn (docs/THIET-KE-P4.md §4.6): pushed as the dialect words them (Sunwin: cmd 310), in
    /// the frame type the lobby logged in with (C11), if they are newer than those it shows — an event late or delivered twice moves
    /// nothing back. A lobby logged out, or logged in again, since the offer is left alone: the offer was for the login it had. A
    /// dialect with no such push yet sends nothing: the lobby's shown balances still move.
    /// </summary>
    private Closing? ShowOfferedBalances(LobbyMember member)
    {
        if (member.Take() is not { } balances)
        {
            // An earlier turn took them.
            return null;
        }

        if (!ReferenceEquals(member, _lobbyMember))
        {
            _metrics.Pushed(PushKind.Balance, PushOutcome.Gone);
            return null;
        }

        if (!member.TryShow(balances))
        {
            _metrics.Pushed(PushKind.Balance, PushOutcome.Stale);
            return null;
        }

        if (_dialect.RefreshMoney(balances.Gold, balances.Safe) is not { } frame)
        {
            _metrics.Pushed(PushKind.Balance, PushOutcome.Unspoken);
            return null;
        }

        // Counted once the send queue took it: a close already decided (a drain, an eviction, a client too slow) refuses it,
        // and it was counted sent anyway (review P4.6 round 4).
        var closing = _connection.Reply(_lobbyCodec, frame);
        _metrics.Pushed(PushKind.Balance, closing is null ? PushOutcome.Sent : PushOutcome.Dropped);
        return closing;
    }

    /// <summary>
    /// The ticker lines as they are now, to the lobby if it is logged in (cmd 104; docs/THIET-KE-P4.md §4.6, C16), with the
    /// lobby's own bell and news mark as they are now (docs/HOP-DONG-TAI-KHOAN-SANH.md §3.4) — what the ticker changing, a mail
    /// event, the news and the read after a LogIn all send.
    /// </summary>
    private Closing? SendTicker()
    {
        // Cleared before the lines are read: a change after this read queues another turn.
        Volatile.Write(ref _tickerQueued, 0);
        if (_lobby is null)
        {
            _metrics.Pushed(PushKind.Ticker, PushOutcome.Gone);
            return null;
        }

        // Encoded once per frame type and badge for every lobby (TickerBoard.Push), not here for each. Counted as the balances are.
        var member = _lobbyMember;
        var badge = member?.Badge ?? default;
        var newsPublished = member?.NewsPublishes ?? 0;
        var lines = _ticker.Current;
        var push = lines.Push(_lobbyCodec, badge);
        if (push.Length == 0)
        {
            _metrics.Pushed(PushKind.Ticker, PushOutcome.Unspoken);
            return SendMailBell(badge.UnreadMail, newsPublished) ?? ShowTickerLines(lines);
        }

        var closing = _connection.Enqueue(push);
        _metrics.Pushed(PushKind.Ticker, closing is null ? PushOutcome.Sent : PushOutcome.Dropped);
        return closing ?? SendMailBell(badge.UnreadMail, newsPublished) ?? ShowTickerLines(lines);
    }

    /// <summary>
    /// The marquee, on a wire whose cmd 104 the client only stores (generation B: cmd 10, <see cref="ISocketDialect.TickerShown"/>):
    /// the lines are put on the screen of a lobby already logged in, once per change of them. A bell or news event takes the same push
    /// path and must not run the marquee again, so what was shown is held per lobby, as the bell's count is. A LogIn starts from the
    /// lines on the board — its own answer carried them — so the first change after it is what shows.
    /// </summary>
    private Closing? ShowTickerLines(TickerBoard.Snapshot lines)
    {
        if (!ReferenceEquals(_bellMember, _lobbyMember))
        {
            // A new lobby: SendMailBell above has already moved _bellMember on, so this is its very first push.
            _linesShown = lines;
            return null;
        }

        if (ReferenceEquals(_linesShown, lines))
        {
            return null;
        }

        _linesShown = lines;
        var frames = lines.Shown(_lobbyCodec);
        if (frames.Length == 0)
        {
            _metrics.Pushed(PushKind.Marquee, PushOutcome.Unspoken);
            return null;
        }

        var closing = _connection.Enqueue(frames);
        _metrics.Pushed(PushKind.Marquee, closing is null ? PushOutcome.Sent : PushOutcome.Dropped);
        return closing;
    }

    /// <summary>
    /// A wire whose bell is a call of its own (generation B: the inbox's REST count, which SERVER_MESSAGE <c>t=3</c> asks again; ticket C)
    /// is told a mail arrived when the lobby's unread mails rise above what it was last told, and again whenever news was published since
    /// (the same count holds the admin's news, ticket 01 of batch 4, item 5: the nudge makes the client ask, and the answer is the truth).
    /// A fall — mail read or deleted, news read, here or in another tab — is the client's own doing, and its counter falls by itself
    /// (T621/PopupMail.ts:117, :130).
    /// </summary>
    private Closing? SendMailBell(int unread, long newsPublished)
    {
        if (!ReferenceEquals(_bellMember, _lobbyMember))
        {
            _bellMember = _lobbyMember;
            _unreadTold = 0;

            // The LogIn's own answer sent the lobby to the inbox's count: what was published before THE LOGIN is in that answer already —
            // not what was published since, which may be the very reason this push is running.
            _newsTold = Volatile.Read(ref _newsAtJoin);
        }

        var rose = unread > _unreadTold || newsPublished > _newsTold;
        _unreadTold = unread;
        _newsTold = newsPublished;
        return rose && _dialect.MailArrived() is { } frame ? _connection.Reply(_lobbyCodec, frame) : null;
    }

    /// <summary>
    /// What a game narrated to the minigame zone, in its turn (docs/THIET-KE-P5.md §4.9): sent whole, in the zone's push
    /// codec. A watch replaced (a new cmd 1005) or gone with its session was disposed, and takes nothing. A client too slow
    /// to take it is closed as for any reply.
    /// </summary>
    private async Task<Closing?> SendWatchedAsync(IZoneWatch watch, CancellationToken cancellationToken)
    {
        var frames = await watch.TakeAsync(cancellationToken);
        if (frames.Length == 0)
        {
            return null;
        }

        var closing = _connection.Enqueue(frames);
        if (closing is null)
        {
            watch.Queued();
        }

        return closing;
    }

    /// <summary>Work loop, or the release: every game the minigame zone watched stops narrating to it.</summary>
    private void ForgetWatches()
    {
        foreach (var watch in _watches.Values)
        {
            watch.Dispose();
        }

        _watches.Clear();
    }

    /// <summary>Work loop, or the release: every game the Dual zone watched stops narrating to it.</summary>
    private void ForgetDualWatches()
    {
        foreach (var watch in _dualWatches.Values)
        {
            watch.Dispose();
        }

        _dualWatches.Clear();
    }

    /// <summary>A refused LogIn as its zone's client reads one (the dialect's; Sunwin's live page is told as a kick is told).</summary>
    private JsonArray RefusedLogIn(string zone, LoginEnd end, string words) => _dialect.LogInRefused(zone, _speaksLivestream, end, words);

    /// <summary>The deadline after a logout, unless one already runs (work loop).</summary>
    private void ArmLoggedOutDeadline()
    {
        if (_loggedOutDeadlineArmed)
        {
            return;
        }

        _loggedOutDeadlineArmed = true;
        var epoch = Interlocked.Increment(ref _loggedOutEpoch);
        _ = CloseUnlessLoggedInAsync(epoch);
    }

    /// <summary>
    /// False if the deadline after a logout already closed the socket; otherwise no armed deadline will fire (work loop:
    /// a LogIn succeeding).
    /// </summary>
    private bool DisarmLoggedOutDeadline()
    {
        _loggedOutDeadlineArmed = false;
        while (true)
        {
            var epoch = Volatile.Read(ref _loggedOutEpoch);
            if (epoch == ClosedForNoLogin)
            {
                return false;
            }

            if (Interlocked.CompareExchange(ref _loggedOutEpoch, epoch + 1, epoch) == epoch)
            {
                return true;
            }
        }
    }

    /// <summary>
    /// The deadline after a logout: <see cref="LoginDeadline"/> to log in again, a LogIn queued or waiting on the database
    /// holding it off until it ends (review round 3), then closed with "no login" unless a LogIn succeeded meanwhile.
    /// </summary>
    private async Task CloseUnlessLoggedInAsync(int epoch)
    {
        try
        {
            await Task.Delay(LoginDeadline, time, _stopping);
            while (Volatile.Read(ref _loginsInProgress) > 0 && Volatile.Read(ref _loggedOutEpoch) == epoch)
            {
                await Task.Delay(LoginInProgressPoll, time, _stopping);
            }

            // A close the LogIn decided is requested before it stops counting (WorkLoopAsync): that close is the one sent.
            if (!_closeRequest.Task.IsCompleted && Interlocked.CompareExchange(ref _loggedOutEpoch, ClosedForNoLogin, epoch) == epoch)
            {
                // Only asked for: the line is the supervisor's, after its close (review P4.6 rounds 7 and 8).
                _closeRequest.TrySetResult(Closing.NoLogin);
            }
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            // The session ended first.
        }
    }

    /// <summary>The meters' zones logged in: one more when a zone logs in, one fewer when it logs out or its socket ends.</summary>
    private void Count(string zone, Session? before, Session? after)
    {
        if (before is null && after is not null)
        {
            _metrics.SessionStarted(zone);
        }
        else if (before is not null && after is null)
        {
            _metrics.SessionEnded(zone);
        }
    }

    /// <summary>A zone as a meter's tag: the three a host serves, or "other" — a client writes the zone, and tags are bounded.</summary>
    private static string ZoneTag(string zone) => zone is LobbyZone or MiniGameZone or DualZone ? zone : "other";

    /// <summary>
    /// Closes the socket when it never logged in within <see cref="LoginDeadline"/> — pings or not: pings alone never
    /// keep it open — or when the work loop or the registry asks for it. The cut-off of a client that does not answer
    /// is the connection's, as for every close.
    /// </summary>
    private async Task SuperviseAsync(CancellationTokenSource stop)
    {
        try
        {
            var deadline = Task.Delay(LoginDeadline, time, stop.Token);
            Closing closing;
            if (await Task.WhenAny(deadline, _closeRequest.Task) == deadline)
            {
                await deadline;
                while (Volatile.Read(ref _loginsInProgress) > 0 && !_closeRequest.Task.IsCompleted)
                {
                    await Task.Delay(LoginInProgressPoll, time, stop.Token);
                }

                if (!_closeRequest.Task.IsCompleted
                    && Interlocked.CompareExchange(ref _loginState, ClosingForNoLogin, NeverLoggedIn) == NeverLoggedIn)
                {
                    closing = Closing.NoLogin;
                }
                else
                {
                    closing = await _closeRequest.Task.WaitAsync(stop.Token);
                }
            }
            else
            {
                closing = await _closeRequest.Task;
            }

            if (await _connection.CloseAsync(closing))
            {
                LogClosed(closing);
            }
        }
        catch (OperationCanceledException)
        {
            // The session ended first.
        }
    }

    /// <summary>
    /// Why this socket closed, told by itself once its close went out — the close this socket decided, not one another path
    /// was already sending. A line that threw before the close left the socket open: pings answered, nothing else, its place
    /// held (review P4.6 round 7); written on another thread — the newer socket's LogIn for an eviction, the sweep's for a
    /// kick — it failed that caller as well (round 8).
    /// </summary>
    private void LogClosed(Closing closing)
    {
        if (closing == Closing.NoLogin)
        {
            Log.NoLogin(logger);
        }
        else if (closing == Closing.Replaced)
        {
            Log.Evicted(logger);
        }
        else if (closing == Closing.LoginEnded)
        {
            Log.KickClosed(logger);
        }
    }

    /// <summary>
    /// A minigame LogIn is no longer marked queued (the fold in OnFrame). Called BEFORE its answer is queued: the client
    /// may send the next LogIn as soon as it has that answer, and that one must be answered — released after the reply, a
    /// quick re-login raced the release and was folded into a LogIn already answered (review round 6, the CI caught it).
    /// Compares the very string the read loop marked.
    /// </summary>
    private void ReleaseMiniGameLogIn(Work work)
    {
        if (work.MiniGameSignature is { } marked)
        {
            Interlocked.CompareExchange(ref _miniGameLogInQueued, null, marked);
        }
    }

    /// <summary>The socket's minigame zone, as the games it watches see it (<see cref="IZoneWatches"/>).</summary>
    private sealed class MiniGameWatches(SocketSession session) : IZoneWatches
    {
        public WebSocketMessageType PushCodec => session._miniGameCodec;

        public void Watch(IZoneWatch watch)
        {
            ArgumentNullException.ThrowIfNull(watch);
            if (session._watches.Remove(watch.Plugin, out var replaced) && !ReferenceEquals(replaced, watch))
            {
                replaced.Dispose();
            }

            session._watches[watch.Plugin] = watch;
        }

        public void Unwatch(string plugin)
        {
            if (session._watches.Remove(plugin, out var watch))
            {
                watch.Dispose();
            }
        }

        public bool IsWatching(string plugin) => session._watches.ContainsKey(plugin);

        public IZoneWatch? Watching(string plugin) => session._watches.GetValueOrDefault(plugin);

        public bool Waiting(IZoneWatch watch) =>
            session._work.Writer.TryWrite(new Work(WatchPush, "", NoFrame, default, null, -1, Watch: watch));
    }

    /// <summary>
    /// The socket's Dual zone, as the games it watches see it (<see cref="IZoneWatches"/>; docs/HOP-DONG-DUAL.md): the
    /// minigame zone's twin, over the Dual zone's watches and push codec. A watch replaced by one of the same plugin is
    /// disposed — a 1950 sent again leaves one watch.
    /// </summary>
    private sealed class DualWatches(SocketSession session) : IZoneWatches
    {
        public WebSocketMessageType PushCodec => session._dualCodec;

        public void Watch(IZoneWatch watch)
        {
            ArgumentNullException.ThrowIfNull(watch);
            if (session._dualWatches.Remove(watch.Plugin, out var replaced) && !ReferenceEquals(replaced, watch))
            {
                replaced.Dispose();
            }

            session._dualWatches[watch.Plugin] = watch;
        }

        public void Unwatch(string plugin)
        {
            if (session._dualWatches.Remove(plugin, out var watch))
            {
                watch.Dispose();
            }
        }

        public bool IsWatching(string plugin) => session._dualWatches.ContainsKey(plugin);

        public IZoneWatch? Watching(string plugin) => session._dualWatches.GetValueOrDefault(plugin);

        public bool Waiting(IZoneWatch watch) =>
            session._work.Writer.TryWrite(new Work(WatchPush, "", NoFrame, default, null, -1, Watch: watch));
    }

    /// <param name="MiniGameSignature">A minigame LogIn's signature, as the read loop marked it queued.</param>
    /// <param name="Command">A zone request's declared command (<see cref="ZoneCommands"/>), or -1.</param>
    /// <param name="KickedLogin">A kick's login (<see cref="KickRequest"/>), or a <see cref="FollowTurn"/>'s.</param>
    /// <param name="KickReason">Why that login ended.</param>
    /// <param name="Member">The lobby whose offered balances a <see cref="BalancePush"/> shows.</param>
    /// <param name="Watch">What a <see cref="WatchPush"/> takes and sends.</param>
    /// <param name="ReadAt">When a frame was read off the socket (a timestamp of the session's clock); 0 for work no frame brought.</param>
    /// <param name="Room">A room command's: the socket's binding as the read loop found the command listed under it; null when it could not class it.</param>
    /// <param name="RoomCommand">A room command as its game's table lists it; null with <paramref name="Room"/>.</param>
    /// <param name="Seat">The watch whose turn a <see cref="SeatTurn"/> is.</param>
    /// <param name="House">
    /// A house room's frame as the read loop found the socket: a room command's binding when it could class the command
    /// under it; a LeaveRoom's binding when the socket was bound to a house room as it read it. Null otherwise.
    /// </param>
    /// <param name="HouseCommand">A house room command as its game declares it; null with <paramref name="House"/>.</param>
    private readonly record struct Work(
        long Type,
        string Zone,
        JsonArray Items,
        WebSocketMessageType Codec,
        string? MiniGameSignature,
        int Command,
        long KickedLogin = 0,
        LoginEnd KickReason = LoginEnd.None,
        LobbyMember? Member = null,
        IZoneWatch? Watch = null,
        long ReadAt = 0,
        Room? Room = null,
        RoomCommand? RoomCommand = null,
        SeatWatch? Seat = null,
        HouseRoom? House = null,
        HouseRoomCommand? HouseCommand = null);
}
