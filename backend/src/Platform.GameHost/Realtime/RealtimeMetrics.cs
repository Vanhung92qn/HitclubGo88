using System.Diagnostics.Metrics;
using System.Globalization;
using Platform.Core.Identity;

namespace Platform.GameHost.Realtime;

/// <summary>
/// The gateway's numbers as .NET meters (System.Diagnostics.Metrics — no package): read in process by
/// <see cref="RealtimeMetricsLog"/>, a line in the log every interval, and by any collector later (OpenTelemetry, P7).
/// Tags are few and bounded (endpoint, zone, frame type, result, close status), never a player or a socket.
/// </summary>
internal sealed class RealtimeMetrics : IDisposable
{
    public const string MeterName = "Platform.Realtime";

    private readonly Meter _meter;
    private readonly UpDownCounter<long> _sockets;
    private readonly UpDownCounter<long> _sessions;
    private readonly Counter<long> _framesReceived;
    private readonly Counter<long> _framesSent;
    private readonly Counter<long> _bytesSent;
    private readonly Histogram<long> _sendDepth;
    private readonly Histogram<double> _pong;
    private readonly Counter<long> _closes;
    private readonly Histogram<double> _logIn;
    private readonly Histogram<double> _gateWait;
    private readonly Counter<long> _admissions;
    private readonly Counter<long> _kicks;
    private readonly Histogram<double> _sweep;
    private readonly Counter<long> _sweepEnded;
    private readonly Counter<long> _sweepBookFaults;
    private readonly Counter<long> _tombstonesForgotten;
    private readonly Counter<long> _busEvents;
    private readonly Counter<long> _busResyncs;
    private readonly Counter<long> _pushes;
    private readonly Histogram<double> _lobbyResync;
    private readonly Histogram<long> _balanceReadPlayers;
    private readonly Histogram<double> _balanceRead;
    private readonly Counter<long> _balanceReadsLeft;
    private readonly Counter<long> _balanceAsks;
    private readonly Histogram<double> _balanceAsk;
    private readonly Histogram<double> _refresh;
    private readonly Counter<long> _roomCommands;
    private readonly Counter<long> _misdirected;
    private readonly Counter<long> _standingReads;
    private readonly Counter<long> _badgeAsks;

    public RealtimeMetrics(IMeterFactory meters)
        : this(meters?.Create(MeterName) ?? throw new ArgumentNullException(nameof(meters)))
    {
    }

    private RealtimeMetrics(Meter meter)
    {
        _meter = meter;
        _sockets = meter.CreateUpDownCounter<long>("realtime.sockets", description: "Sockets open, by endpoint");
        _sessions = meter.CreateUpDownCounter<long>("realtime.sessions", description: "Zones logged in, by zone");
        _framesReceived = meter.CreateCounter<long>("realtime.frames.received", description: "Frames decoded, by request type");
        _framesSent = meter.CreateCounter<long>("realtime.frames.sent", description: "Frames written, by response type");
        _bytesSent = meter.CreateCounter<long>("realtime.bytes.sent", "By", "Bytes of the frames written");
        _sendDepth = meter.CreateHistogram<long>("realtime.send.depth", "{frame}", "Frames waiting in a socket's send queue once a reply joined it");
        _pong = meter.CreateHistogram<double>("realtime.pong.duration", "ms", "From a ping read to its pong written");
        _closes = meter.CreateCounter<long>("realtime.closes", description: "Closes decided by the server, by status and reason");
        _logIn = meter.CreateHistogram<double>("realtime.login.duration", "ms", "LogIns from their turn to their answer, by zone and result");
        _gateWait = meter.CreateHistogram<double>("realtime.db.gate.wait", "ms", "Waits for a permit of the database gate");
        _admissions = meter.CreateCounter<long>("realtime.admissions", description: "Socket openings, by outcome");
        _kicks = meter.CreateCounter<long>("realtime.kicks", description: "Zones logged out because their login ended, by reason");
        _sweep = meter.CreateHistogram<double>("realtime.sweep.duration", "ms", "Sweeps of the logged-in logins");
        _sweepEnded = meter.CreateCounter<long>("realtime.sweep.ended", description: "Ended logins a sweep found (every event of them was lost)");
        _sweepBookFaults = meter.CreateCounter<long>(
            "realtime.sweep.book_faults", description: "Books of sockets a sweep could not list or tell, by book and step: their sockets unswept that round");
        _tombstonesForgotten = meter.CreateCounter<long>(
            "realtime.tombstones.forgotten", description: "Tombstones of ended logins forgotten by the sweeps (kept two sweeps each)");
        _busEvents = meter.CreateCounter<long>("realtime.bus.events", description: "Events of the cluster bus received, by type");
        _busResyncs = meter.CreateCounter<long>(
            "realtime.bus.resyncs",
            description: "Resyncs the bus asked for: its listener (re)connected, a payload it could not read, payloads it dropped on arrival (cluster.bus.* tells which)");
        _pushes = meter.CreateCounter<long>(
            "realtime.pushes", description: "Lobby pushes (cmd 310 balances, cmd 104 ticker and badges) in their turn, by kind and outcome");
        _lobbyResync = meter.CreateHistogram<double>(
            "realtime.lobby.resync.duration", "ms", "Re-reads of every lobby's balances after the bus (re)connected");
        _balanceReadPlayers = meter.CreateHistogram<long>(
            "realtime.balance.read.players", "{player}", "Players per balance read: the asks (a LogIn, a cmd 310) that waited together go in one");
        _balanceRead = meter.CreateHistogram<double>(
            "realtime.balance.read.duration", "ms", "A balance read's command, from the read's start to the driver's return: its wait at the database door included");
        _balanceReadsLeft = meter.CreateCounter<long>(
            "realtime.balance.reads.left", description: "Balance reads left behind at a read's budget: their asks went in the next read");
        _balanceAsks = meter.CreateCounter<long>("realtime.balance.asks", description: "Asks for a player's balances, by outcome");
        _balanceAsk = meter.CreateHistogram<double>(
            "realtime.balance.ask.duration", "ms", "Inside the balances' reader: from an ask to its answer set, its failure or its giving up");
        _refresh = meter.CreateHistogram<double>(
            "realtime.refresh.duration", "ms", "From a balance refresh (cmd 310) read off its socket to its answer queued for sending");
        _roomCommands = meter.CreateCounter<long>(
            "realtime.room.commands", description: "Room commands (frame type 5) of the card tables and the house rooms, by outcome: passed to their table or game, or dropped (by why)");
        _misdirected = meter.CreateCounter<long>(
            "tables.private.misdirected",
            description: "Frames of a table NOT sent: their socket was not bound by the binding they named, or their player not logged in on it. Never normal");
        _standingReads = meter.CreateCounter<long>(
            "realtime.standing.reads",
            description: "A LogIn's reads of where its player stands with the card tables (one statement each), by outcome: read, or unread within its budget");
        _badgeAsks = meter.CreateCounter<long>(
            "realtime.badge.asks",
            description: "A lobby LogIn's asks for its bell and news mark (cmd 104 ur, na), read after its reply, by outcome: queued, or dropped on a full queue");
    }

    public Meter Meter => _meter;

    /// <summary>
    /// For sessions built without a host (SocketCloseTests): one set of numbers nobody reads, shared — a meter lives
    /// until disposed, and nobody would dispose one per session.
    /// </summary>
    public static RealtimeMetrics Unread { get; } = new(new Meter(MeterName));

    public void SocketOpened(string endpoint) => _sockets.Add(1, new KeyValuePair<string, object?>("endpoint", endpoint));

    public void SocketEnded(string endpoint) => _sockets.Add(-1, new KeyValuePair<string, object?>("endpoint", endpoint));

    public void SessionStarted(string zone) => _sessions.Add(1, new KeyValuePair<string, object?>("zone", zone));

    public void SessionEnded(string zone) => _sessions.Add(-1, new KeyValuePair<string, object?>("zone", zone));

    public void FrameReceived(long type) => _framesReceived.Add(1, new KeyValuePair<string, object?>("type", RequestTag(type)));

    public void FrameSent(long type, int bytes)
    {
        _framesSent.Add(1, new KeyValuePair<string, object?>("type", ResponseTag(type)));
        _bytesSent.Add(bytes);
    }

    /// <summary>A reply joined a socket's send queue, which now holds <paramref name="depth"/> frames.</summary>
    public void Queued(int depth) => _sendDepth.Record(depth);

    public void PongSent(TimeSpan sinceRead) => _pong.Record(sinceRead.TotalMilliseconds);

    /// <summary>By status and reason; a close with no reason (1000, the client's own) by its status alone.</summary>
    public void Closed(Closing closing)
    {
        var status = new KeyValuePair<string, object?>("status", ((int)closing.Status).ToString(CultureInfo.InvariantCulture));
        if (string.IsNullOrEmpty(closing.Reason))
        {
            _closes.Add(1, status);
        }
        else
        {
            _closes.Add(1, status, new KeyValuePair<string, object?>("reason", closing.Reason));
        }
    }

    public void LoggedIn(string zone, string result, TimeSpan duration) =>
        _logIn.Record(duration.TotalMilliseconds, new KeyValuePair<string, object?>("zone", zone), new KeyValuePair<string, object?>("result", result));

    public void GateWaited(TimeSpan waited) => _gateWait.Record(waited.TotalMilliseconds);

    public void Admission(string outcome) => _admissions.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void Kicked(LoginEnd reason) => _kicks.Add(1, new KeyValuePair<string, object?>("reason", EndTag(reason)));

    /// <param name="duration">The round's, when it checked every login; null when the database failed it part-way.</param>
    /// <param name="ended">Ended logins it found, part-way or not.</param>
    /// <param name="forgotten">Tombstones it forgot.</param>
    public void Swept(TimeSpan? duration, int ended, int forgotten)
    {
        if (duration is { } took)
        {
            _sweep.Record(took.TotalMilliseconds);
        }

        _sweepEnded.Add(ended);
        _tombstonesForgotten.Add(forgotten);
    }

    /// <param name="book">The book's type.</param>
    /// <param name="step">"list" (its logins) or "end" (its sockets of ended logins).</param>
    public void SweepBookFaulted(string book, string step) =>
        _sweepBookFaults.Add(1, new KeyValuePair<string, object?>("book", book), new KeyValuePair<string, object?>("step", step));

    public void BusEvent(string type) => _busEvents.Add(1, new KeyValuePair<string, object?>("type", type));

    public void BusResynced() => _busResyncs.Add(1);

    /// <param name="kind">A <see cref="PushKind"/>.</param>
    /// <param name="outcome">A <see cref="PushOutcome"/>.</param>
    public void Pushed(string kind, string outcome) =>
        _pushes.Add(1, new KeyValuePair<string, object?>("kind", kind), new KeyValuePair<string, object?>("outcome", outcome));

    public void LobbiesResynced(TimeSpan duration) => _lobbyResync.Record(duration.TotalMilliseconds);

    /// <param name="outcome">A <see cref="BadgeAskOutcome"/>.</param>
    public void BadgeAsked(string outcome) => _badgeAsks.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    /// <summary>A balance read begins, of this many players: 1 at every read is one read an ask, as before the reader.</summary>
    public void BalancesRead(int players) => _balanceReadPlayers.Record(players);

    /// <summary>
    /// A balance read's command came back, this long after the read began — to its lane, or after it was left behind at
    /// <see cref="CoalescedRead.Budget"/>: what that budget is held against, on the host as it runs.
    /// </summary>
    public void BalanceReadReturned(TimeSpan took) => _balanceRead.Record(took.TotalMilliseconds);

    /// <summary>A balance read was left behind at its budget.</summary>
    public void BalanceReadLeftBehind() => _balanceReadsLeft.Add(1);

    /// <param name="outcome">An <see cref="AskOutcome"/>.</param>
    /// <param name="waited">
    /// From the ask to its end INSIDE THE READER — its answer set, not yet its asker's: the reader's own share of a
    /// cmd 310, which leaves out the frame's wait for its socket's work loop before the ask and the asker's turn on the
    /// thread pool after it (<see cref="Refreshed"/> has both — and still not the socket's own two turns at its edges).
    /// </param>
    public void BalanceAsked(string outcome, TimeSpan waited)
    {
        _balanceAsks.Add(1, new KeyValuePair<string, object?>("outcome", outcome));
        _balanceAsk.Record(waited.TotalMilliseconds);
    }

    /// <summary>
    /// A cmd 310 has its answer queued for sending, this long after its frame was decoded off the socket: its turn on the
    /// socket's work loop, the balances' reader, the answer shown and encoded. NOT the host's whole share of what a client
    /// waits (review B2-5): it leaves out the read loop's own turn on the thread pool before the frame is decoded — while
    /// it sits in the transport — and the send loop's turn after the answer is queued; both go through the pool a herd
    /// fills (the pong's number carries its frame's read to the send: realtime.pong.duration). One left unanswered, or
    /// whose answer could not be queued, is not timed: it is counted (realtime.balance.asks) or closes its socket.
    /// </summary>
    public void Refreshed(TimeSpan sinceRead) => _refresh.Record(sinceRead.TotalMilliseconds);

    /// <param name="outcome">A <see cref="RoomCommandOutcome"/>.</param>
    public void RoomCommand(string outcome) => _roomCommands.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    /// <summary>Frames of a table that failed the recipient check on their way out (docs/THIET-KE-P6.md §5.4): an alert.</summary>
    public void Misdirected(int frames) => _misdirected.Add(frames);

    /// <param name="outcome">A <see cref="StandingReadOutcome"/>.</param>
    public void StandingRead(string outcome) => _standingReads.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void Dispose() => _meter.Dispose();

    private static string EndTag(LoginEnd reason) => reason switch
    {
        LoginEnd.SignedOut => "signed-out",
        LoginEnd.RefreshTokenReplayed => "token-replayed",
        LoginEnd.Replaced => "replaced",
        LoginEnd.Locked => "locked",
        LoginEnd.Expired => "expired",
        LoginEnd.Idle => "idle",
        LoginEnd.AdminEnded => "admin-ended",
        LoginEnd.Maintenance => "maintenance",
        LoginEnd.PasswordChanged => "password-changed",
        _ => "unknown",
    };

    // Request and response types differ (Define.ts:1139-1153): a zone request is 6, a zone response 5, a pong 6; a room
    // command is request 5, and what a table says comes as zone responses.
    private static string RequestTag(long type) => type switch
    {
        1 => "login",
        2 => "logout",
        3 => "join",
        4 => "leave",
        5 => "room",
        6 => "zone",
        7 => "ping",
        _ => "other",
    };

    private static string ResponseTag(long type) => type switch
    {
        1 => "login",
        2 => "logout",
        3 => "join",
        4 => "leave",
        5 => "zone",
        6 => "pong",
        _ => "other",
    };
}

/// <summary>What a lobby push carries: the kind tag of realtime.pushes.</summary>
internal static class PushKind
{
    /// <summary>cmd 310: the player's balances.</summary>
    public const string Balance = "balance";

    /// <summary>cmd 104: the ticker lines, with the lobby's own bell and news mark (ur, na).</summary>
    public const string Ticker = "ticker";

    /// <summary>cmd 10, one a line: the ticker lines put on the screen of a lobby already logged in, once per change of them.</summary>
    public const string Marquee = "marquee";
}

/// <summary>How a lobby LogIn's ask for its badges ended: the outcome tag of realtime.badge.asks.</summary>
internal static class BadgeAskOutcome
{
    /// <summary>Waits for the next batch read on the background lane.</summary>
    public const string Queued = "queued";

    /// <summary>The queue was full: the badges come with the player's next mail event, inbox read or LogIn.</summary>
    public const string Dropped = "dropped";
}

/// <summary>How a lobby push ended: the outcome tag of realtime.pushes.</summary>
internal static class PushOutcome
{
    /// <summary>Taken by the lobby's send queue, after the frames before it.</summary>
    public const string Sent = "sent";

    /// <summary>Not newer than the balances the lobby shows (an event late, or delivered twice): nothing sent.</summary>
    public const string Stale = "stale";

    /// <summary>The lobby logged out, or in again, before its turn: nothing sent.</summary>
    public const string Gone = "gone";

    /// <summary>
    /// Never sent: the socket's work queue was full, or its send queue (a client that stopped reading — the socket closes
    /// "too slow"), or the socket was closing.
    /// </summary>
    public const string Dropped = "dropped";

    /// <summary>The host's wire has no such push yet (<see cref="Dialects.ISocketDialect"/>): nothing sent.</summary>
    public const string Unspoken = "unspoken";
}

/// <summary>How a LogIn ended: the result tag of realtime.login.duration.</summary>
internal static class LogInResult
{
    /// <summary>Logged in, after reading the database.</summary>
    public const string Succeeded = "succeeded";

    /// <summary>A minigame re-login with the signature the socket holds, answered from memory.</summary>
    public const string Remembered = "remembered";

    /// <summary>Answered "failed": no signature, a session that ended, a zone no host serves.</summary>
    public const string Refused = "refused";

    /// <summary>The socket closed: over its budget of LogIns.</summary>
    public const string OverBudget = "over-budget";

    /// <summary>The socket closed with 1011: a failure that is not the database being slow.</summary>
    public const string Failed = "failed";

    /// <summary>The socket closed with 1013: the database failed it for <see cref="SocketSession.LoginPatience"/>.</summary>
    public const string GaveUp = "gave-up";

    /// <summary>Unanswered: the login deadline closed the socket first.</summary>
    public const string Late = "late";

    /// <summary>Unanswered: the socket ended while it waited.</summary>
    public const string Ended = "ended";

    /// <summary>The socket closed with 1012: its path is a table server's slot that another process holds.</summary>
    public const string SlotElsewhere = "slot-elsewhere";

    /// <summary>The socket closed with 1012: its player's seat is another slot's, and its client plays every seat on this one socket.</summary>
    public const string SeatElsewhere = "seat-elsewhere";

    /// <summary>The socket closed with 1012: the slot of its path was not swept within <see cref="SocketSession.SlotHold"/>.</summary>
    public const string SlotNotReady = "slot-not-ready";
}

/// <summary>How a LogIn's read of its player's standing with the card tables ended: the outcome tag of realtime.standing.reads.</summary>
internal static class StandingReadOutcome
{
    /// <summary>Read: the balances, the room to go back to, the notices.</summary>
    public const string Read = "read";

    /// <summary>
    /// Not read within its budget, or failed: a lobby's LogIn is then answered without it, a table server's waits and asks again.
    /// </summary>
    public const string Unread = "unread";
}

/// <summary>What became of a room command (frame type 5): the outcome tag of realtime.room.commands.</summary>
internal static class RoomCommandOutcome
{
    /// <summary>Handed to the table of the socket's binding — or to the house game of its house room's binding.</summary>
    public const string Passed = "passed";

    /// <summary>Not a room command as the client writes one: another zone, no room id, no body, no command number.</summary>
    public const string Malformed = "malformed";

    /// <summary>The socket's card-game zone is not logged in.</summary>
    public const string NotLoggedIn = "not-logged-in";

    /// <summary>The socket's path takes no seat: the lobby's, or a table server's whose slot nobody holds any more.</summary>
    public const string Unserved = "unserved";

    /// <summary>
    /// The socket is bound to no seat — or was, when the frame was read, and is no longer — and its player holds no seat
    /// at the room the frame names.
    /// </summary>
    public const string Unbound = "unbound";

    /// <summary>
    /// The socket is bound to no seat and its player HOLDS one at the room the frame names — another tab took it over:
    /// the socket was closed (1012), so that its page takes the seat back instead of losing its player's move in silence.
    /// </summary>
    public const string SeatNotBound = "seat-not-bound";

    /// <summary>The frame names another room than the one the socket is bound to.</summary>
    public const string AnotherRoom = "another-room";

    /// <summary>The game of the socket's table has no such command.</summary>
    public const string Unlisted = "unlisted";

    /// <summary>
    /// Sent ahead of the table's snapshot: read before the socket's own JoinRoom had bound it, or handled while that
    /// JoinRoom still waited its turn.
    /// </summary>
    public const string Early = "early";

    /// <summary>The work queue held enough frames that may be dropped, or the socket was closing.</summary>
    public const string Shed = "shed";

    /// <summary>Over its PLAYER's budget for that command, spent over every socket the player holds on the host: a flood, not a move.</summary>
    public const string OverBudget = "over-budget";

    /// <summary>
    /// Not a frame of type 5: the buy-in a JoinRoom carried, handed to the table of the binding that join made
    /// (<see cref="Tables.TableCommands.BuyInAtJoin"/>), within the player's budget of a 699.
    /// </summary>
    public const string BoughtAtJoin = "bought-at-join";
}
