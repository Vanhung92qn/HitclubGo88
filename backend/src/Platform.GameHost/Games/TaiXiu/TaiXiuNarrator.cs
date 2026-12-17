using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Md5;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.TaiXiu;
using Platform.Protocol.TaiXiu.Md5;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>
/// Tài Xỉu's narrator (docs/THIET-KE-P5.md §4.9), one per game host: it follows the round this host reads
/// (<see cref="TaiXiuRoundView"/>), read by read, and tells every minigame zone that sent 1005 (<see cref="TaiXiuWatcher"/>)
/// what changed — 1002 a new round, 1004 the money then 1003 the dice at the close, 1008 the totals while betting, the
/// void notice (E8-i) to those who bet in a round refunded, 1011 the chat lines written. It keeps what a 1005 snapshot
/// shows: the round, the last <see cref="HistoryLength"/> results, the totals, the last <see cref="ChatLength"/> lines.
/// Everything it tells, it read from the database: never from another host, never from the bus.
/// </summary>
/// <remarks>
/// A change it did not see happen — a database out for longer than a phase — is never told late: every zone gets a fresh
/// snapshot instead, which the client always rebuilds from (contract §4). Such a retell costs one read of the round's
/// positions for every zone together, and one encoded snapshot per codec for the zones without a bet (review P5.6, N-6).
/// It narrates while the host drains, for the sockets still open, and stops when the host is disposed. Its loop runs under
/// the supervision of every background service of the host (<see cref="BackgroundLoops"/>): one that ends while the
/// narrator runs fails the service, and the host stops — never sockets served with nobody narrating (review P5.6, N-10).
/// </remarks>
/// <param name="gameId">The game narrated: the switch that closes its window, the pool its frames may show.</param>
/// <param name="commitments">
/// Where a round's commitment is read, for a wire that shows one (<see cref="ITaiXiuWire.ShowsCommitment"/>: Tài Xỉu MD5) — required
/// then, and not read for any other wire.
/// </param>
/// <param name="winners">
/// Where a settled round's winners are read, for a wire whose lobby ticker tells them (<see cref="ITaiXiuWire.BigWinLine"/>): none given,
/// the ticker tells nothing.
/// </param>
/// <param name="guests">
/// A virtual table's chips, told with the round's own positions wherever the sides' totals are (<see cref="ITaiXiuShownGuests"/>: Tài Xỉu MD5's,
/// Phiếu B M2) — display only; none for a version whose crowd is in its positions already (Tài Xỉu 100). Its guests who won a settled round
/// join that round's <paramref name="winners"/> on the lobby's ticker.
/// </param>
internal sealed partial class TaiXiuNarrator(
    short gameId,
    TaiXiuRoundView view,
    ITaiXiuRoundStore store,
    IGameSwitches switches,
    ITaiXiuChat chat,
    ITaiXiuWire wire,
    DatabaseWork database,
    RetryJitter jitter,
    WakePump pump,
    TimeProvider time,
    TaiXiuMetrics metrics,
    ILogger<TaiXiuNarrator> logger,
    ITaiXiuMd5Commitments? commitments = null,
    ITaiXiuRoundWinners? winners = null,
    ITaiXiuShownGuests? guests = null) : BackgroundService, IAsyncDisposable
{
    /// <summary>Results a snapshot carries (<c>htr</c>): the client's grid has 100 cells (TaiXiuGameView.ts:626-642).</summary>
    public const int HistoryLength = 100;

    /// <summary>Chat lines a snapshot carries (<c>cH</c>): what the client's chat shows.</summary>
    public const int ChatLength = 15;

    /// <summary>
    /// Chat lines told live (1011) in any one second, for the whole game. A line is one frame for every zone watching, and
    /// the client takes one line per frame (TaiXiuMessageHandler.ts:142-145): 15 lines per read were 60 a second, 600,000
    /// frames a second to 10,000 zones, from a dozen accounts writing within their budgets (review P5.6, N-1). Nobody
    /// reads more than a few lines a second in a box of 15. A line over it waits its turn — while it is young, and its
    /// writer's turn among the writers who wait (<see cref="LiveChat"/>) — and joins the history (<c>cH</c>) a snapshot
    /// carries when it is told, not before: a line in both was shown twice (the narrator's second batch, N2R-3).
    /// </summary>
    public const int ChatLinesPerSecond = 4;

    /// <summary>
    /// Players whose own chat this host keeps apart from the room's: those with a line handed back to them alone among
    /// the fifteen their zones show. Each is gone once fifteen lines were told after it; over this many, the oldest is
    /// dropped — that player's next snapshot shows the room's lines, without its own that nobody else was told.
    /// </summary>
    public const int OwnChatsKept = 256;

    /// <summary>
    /// How long after a close or an opening a ZONE may still be sent its frames (1004 + 1003, 1002): its deadline. The
    /// client counts from the moment the frame ARRIVES: 6 s of shaking from a 1003 before it shows the dice
    /// (TaiXiuGameView.ts:572-623), the whole betting time from a 1002 (:438-480). A close told late shows the dice as
    /// much later — and the settlement's balance push, which waits <see cref="RoundDriver.RevealMargin"/> past those 6 s
    /// and no longer, gives the result away to a client still shaking; a round told late counts down past its close. A
    /// zone whose turn comes past this gets a snapshot instead: it carries the time really left (<c>rmT</c>), and the
    /// client shows the dice at once (review P5.6, N-3). How long ago the transition was is told on the database's clock,
    /// which stamped it (<see cref="TaiXiuRoundView.Since"/>), and the deadline is an instant of this host's monotonic
    /// clock: never this host's wall clock against the database's stamps (round 2, NC-4).
    /// </summary>
    public static readonly TimeSpan ToldLateAfter = TimeSpan.FromSeconds(1);

    /// <summary>
    /// From how much lateness the NARRATOR no longer tells a close or an opening, but retells it: earlier than the zones'
    /// deadline (<see cref="ToldLateAfter"/>) by what handing the frames to a full room may take. With one number for
    /// both, a narrator 0.9 s late told frames that had 0.1 s to live: the zones served in that tenth played the round,
    /// every other zone took a snapshot of its own — where 0.1 s later the narrator would have retold, with ONE read for
    /// them all (review P5.6 round 2, NC-2). Frames told at the latest still have three tenths of a second.
    /// </summary>
    public static readonly TimeSpan RetoldAfter = TimeSpan.FromMilliseconds(700);

    /// <summary>How often the totals are read while betting; 1008 goes out only when they changed (§4.9).</summary>
    public static readonly TimeSpan TotalsInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long the snapshot of the zones without a bet is served once it is encoded: its time left (<c>rmT</c>) is that much
    /// behind at worst — less than the frame's way to the client adds — and a retell of every zone encodes it a few times,
    /// not once per zone.
    /// </summary>
    public static readonly TimeSpan SharedSnapshotLife = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// How long a zone whose snapshot could not be read waits before its next try, spread by the host's
    /// <see cref="RetryJitter"/> (half to one and a half of it): the zones a slow database failed together do not come back
    /// together, and none waits for the next narration — up to a whole betting phase away in a quiet round.
    /// </summary>
    public static readonly TimeSpan SnapshotRetryPause = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long after a round was refunded its notice (E8-i) is owed to each of its bettors: until it went out with the
    /// answer to a 1005 of the player's own (<see cref="NoticesAnswered"/>), a snapshot of the player's zones is followed
    /// by it — once a zone. A host that dies across a round's close is the main cause of a refund, and its players come
    /// back seconds later, to a new round — the notice used to be told once, to the zones watching at that instant, and
    /// by a narrator that had not seen the refund, to nobody (review P5.6, C-6). Ten minutes is a bound on what the host
    /// remembers, far beyond any reconnection.
    /// </summary>
    public static readonly TimeSpan RefundNoticeOwed = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);

    /// <summary>The two frame types a zone may speak (<see cref="TaiXiuWatcher.Codec"/>).</summary>
    private static readonly WebSocketMessageType[] Codecs = [WebSocketMessageType.Binary, WebSocketMessageType.Text];

    private readonly Lock _gate = new();
    private readonly HashSet<TaiXiuWatcher> _watchers = [];

    // What the narrator reads of a round's commitment, for a wire that shows one; null for any other. A host whose wire shows a
    // commitment and that has none to read is built wrong: it stops here, before it serves.
    private readonly ITaiXiuMd5Commitments? _commitments = wire.ShowsCommitment
        ? commitments ?? throw new ArgumentException("This wire shows a round's commitment, and the narrator was given none to read.", nameof(commitments))
        : null;

    // Under _gate: the zones as the array a narration is told from, made when one is first told after a zone joined or
    // left and kept until the next one does — not copied for every narration (160 KB each at 20,000 zones; review P5.6,
    // N-11). Never written once made.
    private TaiXiuWatcher[]? _telling;
    private readonly CancellationTokenSource _stop = new();
    private readonly LogThrottle _failures = new(time, LogWindow);
    private readonly LogThrottle _snapshotFailures = new(time, LogWindow);

    // What a snapshot shows, and the version of the last narration: written by the loop under _gate, read by snapshots
    // under it. The loop alone writes them, so it reads them without the lock.
    private Told? _told;
    private long _version;

    // Under _gate: the rounds refunded within RefundNoticeOwed, by session, each with the bettors still owed its notice:
    // those none of whose own 1005s this host has answered since. In memory, and this host's alone: a player who comes
    // back — here, or through another host — may be told again: twice at the worst, never by nobody.
    private readonly List<Refund> _refunds = [];

    // How many refunds that is: read without the lock by a snapshot that has none to tell.
    private int _refundsOwed;

    // By socket (its minigame zone, which lives as long as the socket): the notices that went out on it. Held weakly: a
    // socket that ended takes its memory with it.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<IZoneWatches, SocketNotices> _sockets = new();

    // Under _gate: what this host knows of the players' positions in one round, and the snapshot of a zone without a bet
    // as last encoded.
    private RoundPositions? _positions;
    private SharedSnapshot? _shared;

    // The narrator's loop only.
    private DateTimeOffset _totalsDue;

    // The narrator's loop only: which chat lines are told live, and when.
    private readonly LiveChat _liveChat = new(time);
    private readonly LogThrottle _chatSkips = new(time, LogWindow);

    // Under _gate, written by the loop alone: the chat as the zones of a player with a line handed back to it show it —
    // the room's lines and its own, in the order its zones were sent them. Replaced whole at a chat turn, never written
    // in place; in the order the players came into it.
    private Dictionary<long, IReadOnlyList<ChatLineRecord>> _ownChat = [];

    // The narrator's loop only: whether the chat was read once. Until it was, what its first read finds is history.
    private bool _chatRead;

    private int _disposed;

    // The game closed from the operator switch and its last round settled: the window is told once, and a new 1005 is
    // answered the maintenance notice (TaiXiuSubscribeCommand reads Closed). _closedToldFor is the loop's; _closed any thread.
    private long _closedToldFor;
    private int _closed;

    // The game's switch as this host last read it, refreshed every couple of seconds OFF the narrator loop (never a
    // database read in StepAsync): MaybeClose reads it synchronously. Open until the first read, so a host that just
    // started never tells maintenance on a stale snapshot; a failed read keeps the last answer.
    private readonly Platform.GameHost.Tables.GameSwitchCache _switch = new(switches, [gameId], time, logger);

    // _stop's token, taken once: a zone's retry may ask for it after the narrator was disposed.
    private CancellationToken _stopping;

    // The narrator's loop, its wake pump's, the switch cache's, and their supervision: what the host awaits.
    private Task? _narrating;
    private Task? _waking;
    private Task? _switching;
    private Task? _supervised;

    /// <summary>
    /// Narrating and supervised from HERE, before the host serves: since .NET 10 ExecuteAsync starts later, on the thread
    /// pool. Until the narrator's own stop — not the host's, which is asked when the host begins to stop: the sockets are
    /// served until they close.
    /// </summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var stop = _stopping = _stop.Token;
        _narrating = NarrateAsync(stop);
        _waking = pump.RunAsync(stop);
        _switching = _switch.RunAsync(stop);
        _supervised = BackgroundLoops.SuperviseAsync("Tài Xỉu's narrator", stop, _narrating, _waking, _switching);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Nothing: the narrator serves the sockets through the drain, and ends with the host (<see cref="DisposeAsync"/>).</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Once: the container disposes it under both its registrations.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        await _stop.CancelAsync();
        if (_narrating is { } narrating && _waking is { } waking && _switching is { } switching)
        {
            // Only their end is waited for: a fault a loop ended with is its supervision's to tell the host (ExecuteAsync),
            // not the disposal's to throw — it would stop the container disposing the services after this one.
            await Task.WhenAll(narrating, waking, switching).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        _stop.Dispose();
        Dispose();
    }

    /// <summary>What the host awaits, and stops on when it fails: the two loops, supervised since <see cref="StartAsync"/>.</summary>
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => _supervised ?? Task.CompletedTask;

    /// <summary>
    /// Work loop, a 1005: the zone watches the game from now on — in the zone first, then here, and both before its
    /// snapshot is read (§4.9): whatever is narrated after that snapshot reaches it, and nothing before it does.
    /// </summary>
    public TaiXiuWatcher Watch(long playerId, IZoneWatches zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        // What this socket was sent of the refunds' notices outlives the watcher: its next 1005 makes another, and a
        // notice that went out on the SAME connection before a request of its client's own was read by that client —
        // it is not sent again, and its debt ends with that request's answer. A zone logged in as another player has
        // been sent nothing of this player's.
        if (!_sockets.TryGetValue(zone, out var went) || went.PlayerId != playerId)
        {
            went = new SocketNotices(playerId);
            _sockets.AddOrUpdate(zone, went);
        }

        var watcher = new TaiXiuWatcher(this, zone, playerId, went);
        zone.Watch(watcher);
        if (wire.ShowsLobby)
        {
            // The window tells the zone everything from now on: its lobby icon reads the window's frames (TXN:219-240). Only this game's
            // icon, under this narrator's key: Tài Xỉu 100's icon follows its round while MD5's window is open, and MD5's while 100's is.
            (zone.Watching(LobbyKey) as TaiXiuLobbyWatch)?.Suspend();
        }
        lock (_gate)
        {
            _watchers.Add(watcher);
            _telling = null;
        }

        metrics.Watching(1);
        return watcher;
    }

    /// <summary>
    /// Work loop, a bet learnt after its round (<see cref="TaiXiuBetCommand"/>, M3-2): the zone is answered with the game
    /// as it stands, read by key, through the watcher it HAS (<see cref="TaiXiuWatcher.AnswerByKeyAsync"/>) — it watches
    /// from now on when it did not. The answer is empty when there is nothing to show yet, or the read failed: the
    /// snapshot then comes as the zone's turn. The caller hands it to the socket (<see cref="TaiXiuSubscribeCommand.Hand"/>).
    /// </summary>
    public ValueTask<ZoneAnswer> AnswerAsItStandsAsync(long playerId, IZoneWatches zone, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var watcher = zone.Watching(Plugin) as TaiXiuWatcher ?? Watch(playerId, zone);
        return watcher.AnswerByKeyAsync(cancellationToken);
    }

    public void Leave(TaiXiuWatcher watcher)
    {
        bool left;
        lock (_gate)
        {
            left = _watchers.Remove(watcher);
            // Not held any longer by the array either: with it would stay its zone, and the session of its socket.
            _telling = null;
        }

        if (left)
        {
            metrics.Watching(-1);
        }
    }

    /// <summary>
    /// A zone whose frames can wait: its turn is queued when the wake pump reaches it (<see cref="WakePump"/>), paced with
    /// the other zones of the narration told at <paramref name="version"/>.
    /// </summary>
    public void WakeLater(TaiXiuWatcher watcher, long version) => pump.Add(watcher, version);

    /// <summary>
    /// A watcher fell behind (<paramref name="reason"/>: "overflow", "queue-full", or "late" — a close or a new round that
    /// waited too long for its turn): its next turn is a snapshot.
    /// </summary>
    public void FellBehind(string reason) => metrics.FellBehind(reason);

    /// <summary>The plugin its zones' watches are kept under (<see cref="ITaiXiuWire.Plugin"/>): one zone may watch two games of the family.</summary>
    public string Plugin => wire.Plugin;

    /// <summary>The key its zones' lobby icon watches are kept under (<see cref="TaiXiuLobbyWatch.KeyOf"/>): each game's icon its own.</summary>
    public string LobbyKey => TaiXiuLobbyWatch.KeyOf(wire.Plugin);

    /// <summary>The narrator's monotonic clock, for a zone that asks whether its frames waited past their deadline.</summary>
    public long Timestamp => time.GetTimestamp();

    /// <summary>The instant of the monotonic clock <paramref name="wait"/> from now: a deadline no wall clock can move.</summary>
    private long StampAfter(TimeSpan wait) => time.GetTimestamp() + (long)(wait.TotalSeconds * time.TimestampFrequency);

    /// <summary>
    /// The game is closed from the operator switch and its last round settled: a 1005 is answered the maintenance notice
    /// (<see cref="TaiXiuSubscribeCommand"/>) with no database read per subscribe. Cleared when a round is taking bets again.
    /// </summary>
    public bool Closed => Volatile.Read(ref _closed) == 1;

    /// <summary>The zones watching now: one per minigame zone that sent 1005, for as long as its session lasts.</summary>
    public int Watching
    {
        get
        {
            lock (_gate)
            {
                return _watchers.Count;
            }
        }
    }

    /// <summary>The players whose chat is kept apart from the room's now (<see cref="OwnChatsKept"/>).</summary>
    public int OwnChats
    {
        get
        {
            lock (_gate)
            {
                return _ownChat.Count;
            }
        }
    }

    /// <summary>
    /// The snapshot (1005) for <paramref name="watcher"/>, encoded in <paramref name="codec"/>; null before the narrator has
    /// anything to show. Its player's own bet is read from the database (one query by key, on the request lane) when the
    /// zone <paramref name="asked"/> for it — its own 1005, or a turn while that 1005 is still unanswered
    /// (<see cref="TaiXiuWatcher.OwnUnanswered"/>) — when the server owes it the game as it stands
    /// (<paramref name="byKey"/>: a bet learnt after its round, which this host was never told and no book of it holds;
    /// not asked for, so a bettor's own 1004 goes first as with any snapshot it is pushed) — or when the round's
    /// positions are not known here. A snapshot
    /// the zone is pushed in place of frames is served from the positions the round's retell or close read once for every
    /// zone, with the bets this host took since (<see cref="BetTaken"/>). A zone without a bet gets the snapshot encoded
    /// once for all of them. Marks the watcher shown up to the snapshot's version: what was narrated before it is dropped,
    /// what came after is sent after it.
    /// </summary>
    public async Task<Outgoing[]?> SnapshotAsync(
        TaiXiuWatcher watcher, WebSocketMessageType codec, bool asked, CancellationToken cancellationToken, bool byKey = false)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        Told? told;
        long version;
        PositionRecord? own = null;
        IReadOnlyList<ChatLineRecord>? ownChat;
        var read = false;
        lock (_gate)
        {
            told = _told;
            version = _version;
            ownChat = _ownChat.Count == 0 ? null : _ownChat.GetValueOrDefault(watcher.PlayerId);
            if (told is { Round.Status: RoundStatus.Open or RoundStatus.Closed or RoundStatus.Settled })
            {
                // The positions of the round TOLD are known since it was told (Know): only a newer round's book — a bet
                // taken in a round the narrator has yet to tell — is not this round's.
                if (!asked && !byKey && _positions is { } known && known.RoundId == told.Round.Id)
                {
                    own = known.ByPlayer.GetValueOrDefault(watcher.PlayerId);
                }
                else
                {
                    read = true;
                }
            }
        }

        if (told is null)
        {
            metrics.Snapshot("none");
            return null;
        }

        if (read)
        {
            var round = told.Round;
            own = await database.BoundedAsync(token => store.ReadPositionAsync(round.Id, watcher.PlayerId, token), cancellationToken);
        }

        var now = time.GetUtcNow();
        // A zone without a bet — and without a chat line of its own that nobody else was told — gets the one every such
        // zone gets.
        var frames = own is null && ownChat is null
            ? SnapshotWithoutBet(told, version, now).In(codec)
            : Encode(codec, wire.Snapshot(Describe(told, own, now, ownChat)));
        if (told.Round is { Status: RoundStatus.Closed, Matched: { } matched } closed)
        {
            // A bettor whose zone is told the close of a round closed and not settled by THIS snapshot — it never took the
            // close's frames: its own 1004 first. The client takes what it won from a 1004 alone (TaiXiuGameView.ts:674)
            // and shows "+N" when it reveals the dice, which the 1005 makes it do at once (:414, :604-606) — without it
            // the winner learnt of its win from its balance, 9 s after the close (review P5.6 round 2, NC-2; the lead's
            // decision). Never twice in a round: a second 1004 is a second "Trả Tiền Cân Cửa." (:672). Not once the
            // round is settled: the balance has told. And not with a snapshot the zone ASKED for through a watcher that
            // did not watch the close — a page that has just loaded: nobody here knows what the watcher before it sent.
            // What decides is what the zone was told, not who asks: a zone that WATCHED the close and is answered "as
            // asked" — its own 1005 was still unanswered when the round closed — is owed its 1004 like any other
            // (the narrator's second batch, N2C-1: the close's frames waited in it, and that snapshot dropped them).
            // Never on a wire that shows a commitment: its snapshot of a closed round carries what the player gets back (wm).
            if (!wire.ShowsCommitment
                && (!asked || watcher.OfferedClose(closed.Id)) && own is { Refund: { } refund, Payout: { } payout } && !watcher.ToldClose(closed.Id))
            {
                frames = [.. Encode(codec, wire.SettlementForBettor(refund + payout, refund, own.Stake, matched)), .. frames];
            }

            watcher.CloseShown(closed.Id);
        }

        watcher.Shown(version);
        if (asked || byKey)
        {
            watcher.OwnAnswered();
        }

        metrics.Snapshot("sent");
        // Asked NOW, after the read: a refund this narrator came to owe while the snapshot was read is in this answer.
        return Volatile.Read(ref _refundsOwed) > 0 ? WithNoticesOwed(frames, watcher, codec, now) : frames;
    }

    /// <summary>
    /// The snapshot, followed by the notice of every refunded round its player had bet in and is still owed — a toast no
    /// snapshot shows (E8-i) — unless this zone was handed that notice already: a zone is told a refund once, however
    /// many snapshots it is pushed. The player stays owed it: handed to a zone is not read by a player.
    /// </summary>
    private Outgoing[] WithNoticesOwed(Outgoing[] snapshot, TaiXiuWatcher watcher, WebSocketMessageType codec, DateTimeOffset now)
    {
        List<Outgoing>? notices = null;
        lock (_gate)
        {
            Forget(now);
            foreach (var refund in _refunds)
            {
                if (refund.Owed.Contains(watcher.PlayerId) && watcher.TryNotice(refund.Sid))
                {
                    (notices ??= []).AddRange(refund.Notice.In(codec));
                }
            }
        }

        return notices is null ? snapshot : [.. snapshot, .. notices];
    }

    /// <summary>
    /// An answer to a request of the player's own — its zone's 1005, or what the server owed that zone in a 1000's place —
    /// was taken by its socket's send queue: the notices of refunded rounds <paramref name="sids"/>, which had gone out
    /// to that zone with the answer or before it, are owed to <paramref name="playerId"/> no longer. One rule, whoever
    /// asked and whoever queued the answer — the command (<see cref="TaiXiuSubscribeCommand.Hand"/>) or a turn of the
    /// zone (<see cref="TaiXiuWatcher"/> says so at the zone's next turn: the socket queues a turn itself) — and for
    /// THOSE notices alone (<see cref="ZoneAnswer.Notices"/>): one handed to the zone and still waiting in its watcher has
    /// gone out with nothing (the narrator's second batch, N2R-2). Nothing else ends that debt but
    /// <see cref="RefundNoticeOwed"/>. A notice told as the refund happened was "told" when it was handed to a zone — a
    /// socket the client had left without a close frame, which this host serves for seconds more, or a watcher that a
    /// 1005 waiting in the work queue then replaced: the player came back to its bet gone, its balance back, and not a
    /// word (review P5.6 round 2, NC-6).
    /// </summary>
    public void NoticesAnswered(long playerId, long[] sids)
    {
        ArgumentNullException.ThrowIfNull(sids);
        if (sids.Length == 0)
        {
            return;
        }

        lock (_gate)
        {
            foreach (var refund in _refunds)
            {
                if (Array.IndexOf(sids, refund.Sid) >= 0)
                {
                    refund.Owed.Remove(playerId);
                }
            }
        }
    }

    /// <summary>Under _gate: a refund older than <see cref="RefundNoticeOwed"/> is forgotten, told or not.</summary>
    private void Forget(DateTimeOffset now)
    {
        _refunds.RemoveAll(refund => now - refund.VoidedAt > RefundNoticeOwed);
        Volatile.Write(ref _refundsOwed, _refunds.Count);
    }

    /// <summary>Under _gate: the refund's notice is owed to its bettors from now on; the refunds stay in the order of their sessions.</summary>
    private void Owe(Refund refund)
    {
        Forget(time.GetUtcNow());
        _refunds.Add(refund);
        _refunds.Sort((one, other) => one.Sid.CompareTo(other.Sid));
        Volatile.Write(ref _refundsOwed, _refunds.Count);
    }

    /// <summary>
    /// A bet this host took, once its batch committed: the player's stake on its side of the round, as its 1000 says it.
    /// Kept with the positions a retell read, so that a snapshot served from them still shows the bet — on a 1005 of a round
    /// taking bets the client hides its "my bet" label (TaiXiuGameView.ts:409, 464-465) and shows it again only from the
    /// frame's own <c>b</c> (:548-549). A bet another host took after that read — or, in a round told from its 1002, at
    /// all — is not known here: it shows at the zone's next own 1005.
    /// </summary>
    public void BetTaken(RoundRecord round, long playerId, Side side, long stake)
    {
        ArgumentNullException.ThrowIfNull(round);
        lock (_gate)
        {
            if (_positions is not { } positions || round.Sid > positions.Sid)
            {
                // The first bet seen of a newer round: nothing was read of it yet.
                _positions = positions = new RoundPositions(round.Id, round.Sid);
            }

            // An older round is no longer shown. A book that holds its round's close takes nothing more: the close read
            // every bet of the round, with what it made of each — a stake written into it now would be a position
            // without an outcome, which no snapshot of a closed round can show (review P5.6 round 3, M3-2). A stake
            // already known as large changes nothing either: answers come in any order.
            if (positions.RoundId == round.Id && !positions.Sealed
                && (!positions.ByPlayer.TryGetValue(playerId, out var known) || known.Stake < stake))
            {
                positions.ByPlayer[playerId] = new PositionRecord(playerId, side, stake, null, null, null);
            }
        }
    }

    /// <summary>
    /// A bet this host took, as its writer tells it where the batch's outcome is handed out (<see cref="BetWriter.Taken"/>):
    /// before the bet's own answer, and whether or not a socket still waits for it. Told by the socket's handler after
    /// its await, a bet whose socket ended while its batch was in flight was taken and never learnt (review P5.6 round 2,
    /// NC-7). The ONE place the narrator learns a bet — and only a bet answered while its round took bets: the writer
    /// tells none it learnt from a batch's fate, after its round (round 3, M3-2). The round is the one this host's view
    /// shows — the bet was taken in it — or one over since, whose close read every bet of it: nothing to learn. Nor
    /// from an answer that comes once the close was read here: that round's book takes no more.
    /// </summary>
    public void BetTaken(long roundId, BetRequest bet, BetReceipt receipt)
    {
        if (view.Current is { } round && round.Id == roundId)
        {
            BetTaken(round, bet.PlayerId, bet.Side, receipt.PlayerSideStake);
        }
    }

    /// <summary>
    /// What the crowd adds to a side's players of round <paramref name="roundId"/> as last read here (P7c §7): its names
    /// shown, less its pool's position. A bet's own answer (1000) adds it to the count its batch read from the positions,
    /// so the answer shows the room as 1005 and 1008 do. 0 for a round not read here yet.
    /// </summary>
    public int CrowdPlayers(long roundId, Side side)
    {
        lock (_gate)
        {
            return _told is { } told && told.Round.Id == roundId ? (side == Side.Tai ? told.Totals.TaiCrowd : told.Totals.XiuCrowd) : 0;
        }
    }

    /// <summary>
    /// A zone whose snapshot could not be read gets another turn after <see cref="SnapshotRetryPause"/>, spread — one retry
    /// waiting per zone at most.
    /// </summary>
    public void RetrySnapshot(TaiXiuWatcher watcher)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        if (watcher.TryBeginRetry())
        {
            _ = RetryAsync(watcher);
        }
    }

    private async Task RetryAsync(TaiXiuWatcher watcher)
    {
        try
        {
            await Task.Delay(jitter.Spread(SnapshotRetryPause), time, _stopping);
        }
        catch (OperationCanceledException)
        {
            // The host ended.
            return;
        }

        watcher.Retry();
    }

    /// <summary>
    /// The snapshot of a zone without a bet in the round, the same for all of them: built once per version and served for
    /// <see cref="SharedSnapshotLife"/>, encoded once per codec.
    /// </summary>
    private Shared SnapshotWithoutBet(Told told, long version, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_shared is { } shared && shared.Version == version && now >= shared.At && now - shared.At < SharedSnapshotLife)
            {
                return shared.Frames;
            }

            var frames = Shared.Of(wire.Snapshot(Describe(told, null, now)));
            _shared = new SharedSnapshot(version, now, frames);
            return frames;
        }
    }

    /// <summary>A snapshot a watcher's turn could not read: one line per window for every socket's.</summary>
    public void SnapshotFailed(Exception exception)
    {
        metrics.Snapshot("failed");
        if (_snapshotFailures.TryWrite(out var heldBack))
        {
            if (DatabaseWork.IsTransient(exception))
            {
                Log.SnapshotUnavailable(logger, DatabaseWork.Describe(exception), heldBack);
            }
            else
            {
                Log.SnapshotFailed(logger, exception, heldBack);
            }
        }
    }

    /// <summary>
    /// What a 1005 shows of <paramref name="told"/> at <paramref name="now"/> (§4.9). After the close, both sides show the
    /// matched total and the player's bet what remained of it after balancing — as the client shows them once it has the
    /// 1004 (TaiXiuGameView.ts:666-690). A round refunded shows nothing: the client waits for the next 1002. The time left is
    /// never more than the phase lasts: a host clock a little behind the database's would count down from more. A committed round
    /// (<see cref="Told.Commitment"/>) is the house's whole — nothing balanced (docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §0) —: after
    /// its close each side shows what was staked on it, and the snapshot carries its md5 and, once closed, its result string.
    /// </summary>
    /// <param name="chat">The chat as this player's zones show it, when that is not the room's (<see cref="_ownChat"/>).</param>
    internal static TaiXiuSnapshot Describe(Told told, PositionRecord? own, DateTimeOffset now, IReadOnlyList<ChatLineRecord>? chat = null)
    {
        var round = told.Round;
        var parameters = round.Parameters;
        var (phase, remaining) = round switch
        {
            { Status: RoundStatus.Open } when now < round.ClosesAt => (TaiXiuPhase.Betting, Min(round.ClosesAt - now, parameters.Betting)),
            { Status: RoundStatus.Closed or RoundStatus.Settled, ClosedAt: { } closedAt } =>
                (TaiXiuPhase.Result, Min(Max(closedAt + parameters.Paying - now, TimeSpan.Zero), parameters.Paying)),
            _ => (TaiXiuPhase.Waiting, TimeSpan.Zero),
        };

        var totals = told.Totals;
        TaiXiuSideTotals tai, xiu;
        TaiXiuOwnBet? bet = null;
        switch (round.Status)
        {
            case RoundStatus.Open:
                tai = new TaiXiuSideTotals(totals.TaiStake, totals.TaiPlayers);
                xiu = new TaiXiuSideTotals(totals.XiuStake, totals.XiuPlayers);
                if (own is not null)
                {
                    bet = new TaiXiuOwnBet((int)own.Side, own.Stake);
                }

                break;

            case RoundStatus.Closed or RoundStatus.Settled:
                var matched = round.Matched ?? throw new InvalidOperationException($"Round {round.Id} is closed without a matched total.");
                tai = new TaiXiuSideTotals(told.Commitment is null ? matched : totals.TaiStake, totals.TaiPlayers);
                xiu = new TaiXiuSideTotals(told.Commitment is null ? matched : totals.XiuStake, totals.XiuPlayers);
                if (own is not null)
                {
                    var refund = own.Refund ?? throw new InvalidOperationException($"Round {round.Id} is closed without player {own.PlayerId}'s refund.");
                    bet = new TaiXiuOwnBet((int)own.Side, own.Stake - refund, own.Payout is { } payout ? refund + payout : null);
                }

                break;

            default:
                tai = default;
                xiu = default;
                break;
        }

        return new TaiXiuSnapshot(
            round.Sid,
            phase,
            (long)remaining.TotalMilliseconds,
            (long)parameters.Betting.TotalMilliseconds,
            (long)parameters.Paying.TotalMilliseconds,
            told.History,
            tai,
            xiu,
            bet,
            [.. (chat ?? told.Chat).Select(line => new TaiXiuChatLine(line.DisplayName, line.Body))],
            told.JackpotShown,
            told.Commitment?.Md5,
            told.Commitment?.ResultString);
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    private async Task NarrateAsync(CancellationToken stop)
    {
        while (true)
        {
            try
            {
                await view.NextReadAsync(stop);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            try
            {
                // Again, at once, while the round the view shows is no longer the one just stepped on: it changed while the
                // step was in the database, and waiting for the read after it told the change a whole read late — or, the
                // view's next read hanging, not at all (review P5.6, N-3).
                RoundRecord? stepped;
                do
                {
                    stepped = view.Current;
                    await StepAsync(stepped, stop);
                }
                while (view.Current != stepped);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Nothing told: every read comes before what it changes, so the next read tries the same step again.
                Report(ex);
            }
        }
    }

    /// <summary>A read of a step failed: one line per window, a Warning when the database is slow or away.</summary>
    private void Report(Exception exception)
    {
        if (_failures.TryWrite(out var heldBack))
        {
            if (DatabaseWork.IsTransient(exception))
            {
                Log.StepUnavailable(logger, DatabaseWork.Describe(exception), heldBack);
            }
            else
            {
                Log.StepFailed(logger, exception, heldBack);
            }
        }
    }

    private async Task StepAsync(RoundRecord? current, CancellationToken stop)
    {
        if (current is null)
        {
            return;
        }

        if (_told is not { } told)
        {
            await BeginAsync(current, stop);
            return;
        }

        var round = told.Round;
        if (current.Id != round.Id)
        {
            await NextRoundAsync(round, current, stop);
        }
        else if (current.Status != round.Status)
        {
            await AdvanceAsync(round, current, stop);
        }
        else if (current.Status == RoundStatus.Open)
        {
            await TotalsAsync(current, stop);
        }

        await ChatAsync(stop);
        MaybeClose(current);
    }

    /// <summary>
    /// The game closed from the operator switch: once the last round is done (settled with its result and balance out, or
    /// refunded) and no next round opens, the zones watching are told the maintenance notice once — reusing the error toast
    /// the client already shows (<see cref="ITaiXiuWire.Error"/>, cmd 1), no kick, for the window is a panel inside the
    /// lobby. From then a 1005 is answered the same notice (<see cref="Closed"/>). The switch is read at most once a second
    /// while a round is done but a next one could still open, only with a zone watching, and not at all once told; a read
    /// that throws is tried at the next step. A round taking bets again clears it.
    /// </summary>
    private void MaybeClose(RoundRecord current)
    {
        if (current.Status == RoundStatus.Open)
        {
            Volatile.Write(ref _closed, 0);
            return;
        }

        if (current.Status is not (RoundStatus.Settled or RoundStatus.Voided) || _closedToldFor == current.Sid)
        {
            return;
        }

        bool watched;
        lock (_gate)
        {
            watched = _watchers.Count > 0;
        }

        // The switch is read synchronously from the cache (refreshed OFF this loop). Until the cache has read once
        // (ReadClosed), the game is taken as open — never tell maintenance on a stale snapshot right after the host started;
        // a failed read keeps the last answer. Only once the cache knows the game is closed is the window told.
        if (!watched || !_switch.ReadClosed(gameId))
        {
            return;
        }

        _closedToldFor = current.Sid;
        Volatile.Write(ref _closed, 1);
        var notice = Shared.Of(wire.Error(TaiXiuMessages.Maintenance));
        notice.EncodeBoth();
        TellMaintenance(notice);
    }

    /// <summary>The maintenance notice to every zone watching now, kept through a snapshot — like a void notice, to all of them.</summary>
    private void TellMaintenance(Shared notice)
    {
        long version;
        TaiXiuWatcher[] watching;
        lock (_gate)
        {
            version = ++_version;
            watching = _telling ??= [.. _watchers];
        }

        foreach (var watcher in watching)
        {
            watcher.Offer(version, notice.In(watcher.Codec), kept: true);
        }
    }

    /// <summary>
    /// The first round read: what a snapshot shows from now on. The zones that sent 1005 meanwhile get one — with the chat
    /// when it can be read, without it otherwise: what it holds joins the history once it can, and the lines written
    /// after that are told (<see cref="ChatAsync"/>). A chat that could not be read kept every zone without a snapshot
    /// (review P5.6, N-11).
    /// </summary>
    private async Task BeginAsync(RoundRecord current, CancellationToken stop)
    {
        var history = await database.BackgroundAsync(token => store.ReadHistoryAsync(HistoryLength, token), stop);
        var totals = Shown(current, await database.BackgroundAsync(token => store.ReadSideTotalsAsync(current.Id, token), stop));
        var positions = await database.BackgroundAsync(token => store.ReadPositionsAsync(current.Id, token), stop);
        IReadOnlyList<ChatLineRecord> lines;
        try
        {
            var newest = await database.BackgroundAsync(token => chat.ReadNewestAsync(ChatLength, token), stop);
            lines = newest.Lines;
            _liveChat.Begin(newest);
            _chatRead = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            lines = [];
            Report(ex);
        }

        var refunds = await RefundsAsync(history, current, positions, stop);
        var jackpot = await JackpotShownAsync(stop);
        var commitment = await CommitmentAsync(current, stop);
        Retell(new Told(current, History(history), totals, lines, jackpot, commitment), positions, refunds);
        _totalsDue = time.GetUtcNow() + TotalsInterval;
    }

    /// <summary>
    /// The jackpot a wire that shows one is told (<see cref="ITaiXiuWire.ShowsJackpot"/>), read now; null for a wire that shows none,
    /// which reads nothing. A database without the game's pool fails the step (V576 writes it on every database): never a frame
    /// that runs the client's label to NaN.
    /// </summary>
    private async Task<long?> JackpotShownAsync(CancellationToken stop) =>
        wire.ShowsJackpot
            ? await database.BackgroundAsync(token => store.ReadJackpotShownAsync(token), stop)
                ?? throw new InvalidOperationException($"No jackpot pool for game {gameId}: its frames on this wire show one.")
            : null;

    /// <summary>
    /// The jackpot as a round's close left it (<see cref="ITaiXiuRoundStore.ReadJackpotAtCloseAsync"/>), for a wire that shows one: as
    /// <see cref="JackpotShownAsync"/>, a database without the game's pool fails the step.
    /// </summary>
    private async Task<TaiXiuJackpotAtClose> JackpotAtCloseAsync(long roundId, CancellationToken stop) =>
        await database.BackgroundAsync(token => store.ReadJackpotAtCloseAsync(roundId, token), stop)
            ?? throw new InvalidOperationException($"No jackpot pool for game {gameId}: its frames on this wire show one.");

    /// <summary>
    /// The commitment of <paramref name="round"/> as a wire that shows one tells it (<see cref="ITaiXiuWire.ShowsCommitment"/>), read now:
    /// its md5, and its result string once it has closed. Null for any other wire, which reads nothing. A round without a commitment fails
    /// the step (V581 writes it in the transaction that opens the round): never an opening told without its md5.
    /// </summary>
    private async ValueTask<RoundCommitment?> CommitmentAsync(RoundRecord round, CancellationToken stop)
    {
        if (_commitments is not { } commitments)
        {
            return null;
        }

        var md5 = await database.BackgroundAsync(token => commitments.ReadMd5Async(round.Id, token), stop)
            ?? throw new InvalidOperationException($"Round {round.Id} of game {gameId} has no commitment: its frames on this wire show one.");
        return new RoundCommitment(md5, round.Status is RoundStatus.Closed or RoundStatus.Settled ? await ResultStringAsync(round, stop) : null);
    }

    /// <summary>
    /// The result string of <paramref name="round"/>, read closed (the store reads what a round reveals only once it has closed, in the
    /// statement that checks it): made of the dice it shows, those the round was read with — one row, read twice.
    /// </summary>
    private async Task<string> ResultStringAsync(RoundRecord round, CancellationToken stop)
    {
        var reveal = await database.BackgroundAsync(token => _commitments!.ReadRevealAsync(round.Id, token), stop)
            ?? throw new InvalidOperationException($"Round {round.Id} of game {gameId} is closed and reveals nothing.");
        return reveal.Shown == round.Dice
            ? reveal.ResultString
            : throw new InvalidOperationException($"Round {round.Id} of game {gameId} shows other dice than those it reveals.");
    }

    /// <summary>A change of the same round.</summary>
    private async Task AdvanceAsync(RoundRecord told, RoundRecord current, CancellationToken stop)
    {
        switch (told.Status, current.Status)
        {
            case (RoundStatus.Open, RoundStatus.Closed or RoundStatus.Settled):
                await CloseAsync(current, stop);
                break;

            case (RoundStatus.Open or RoundStatus.Voiding, RoundStatus.Voided):
                await VoidAsync(current, stop);
                break;

            case (RoundStatus.Open, RoundStatus.Voiding):
                // Nothing to tell: betting stopped (the client stops at 00 on its own).
                Tell(_told! with { Round = current });
                break;

            case (RoundStatus.Closed, RoundStatus.Settled):
                // Nothing to tell the window: the money moved — the client asks for its balance when it reveals the dice (contract
                // §4). The lobby's ticker, on a wire that has one: the settlement comes after every reveal (RoundDriver.SettleDelay).
                Tell(_told! with { Round = current });
                await TellBigWinsAsync(current, stop);
                break;

            default:
                await CatchUpAsync(current, stop);
                break;
        }
    }

    /// <summary>Another round: 1002 when it follows the one told; otherwise the end of the one told comes first.</summary>
    private async Task NextRoundAsync(RoundRecord told, RoundRecord current, CancellationToken stop)
    {
        if (told.Status is RoundStatus.Open or RoundStatus.Voiding)
        {
            // Its end was not seen: refunded, its bettors are told so; closed, its result was missed.
            var end = await database.BackgroundAsync(token => store.ReadRoundAsync(told.Id, token), stop);
            if (end is not { Status: RoundStatus.Voided })
            {
                await CatchUpAsync(current, stop);
                return;
            }

            await VoidAsync(end, stop);
        }

        if (current is not { Status: RoundStatus.Open } || current.Sid != told.Sid + 1)
        {
            await CatchUpAsync(current, stop);
            return;
        }

        // Read before the lateness is: what it takes counts.
        var commitment = await CommitmentAsync(current, stop);
        var lag = view.Since(current.OpensAt);
        if (lag > RetoldAfter)
        {
            // Seen late: a 1002 now would count the whole betting time from here. Bets may be in already — its positions
            // are read once, for every zone's snapshot and for the totals.
            var positions = await database.BackgroundAsync(token => store.ReadPositionsAsync(current.Id, token), stop);
            Log.ToldLate(logger, "new round", current.Sid, (long)lag.TotalMilliseconds);
            metrics.Narrated("retell");
            Retell(_told! with { Round = current, Totals = Shown(current, TotalsOf(positions)), Commitment = commitment }, positions);
            metrics.Lag("open", view.Since(current.OpensAt));
            _totalsDue = time.GetUtcNow() + TotalsInterval;
            return;
        }

        // With its totals, 0: the client keeps both sides' totals apart from its labels and replaces them only from a 1005 or
        // a 1008 — 1002 zeroes the labels alone. Until a 1008, the first bet's answer redrew the other side from the last
        // round's balanced total (TaiXiuGameView.updateThisPlayerBetting; seen by the e2e harness on staging, 2026-10-09).
        // A committed round opens with its md5 alone (MD5's 2005): its client zeroes its labels itself.
        var newRound = commitment is { } committed
            ? Shared.Of(wire.Committed(current.Sid, committed.Md5))
            : Shared.Of(wire.NewRound(current.Sid), wire.Totals(default, default));
        // Its positions are known as of its opening — none, and then the bets this host takes (BetTaken): a zone whose turn
        // comes too late for the 1002 is served from them. Left unknown, each such zone read its own by key: after one
        // pause of the process at an opening, a read and a snapshot for every zone of the room (review P5.6 round 2, NC-2).
        Tell(
            _told! with { Round = current, Totals = default, Commitment = commitment },
            newRound,
            positions: [],
            staleAfter: StampAfter(ToldLateAfter - lag),
            lobby: Lobby(() => wire.LobbyNewRound()));
        metrics.Narrated("new-round");
        // The meter reads the clock once every zone was offered the frames: what telling takes is lateness too, and the
        // load verdict judges this number — read before the tell, it said how late the narrator DECIDED (round 2, NC-5).
        metrics.Lag("open", view.Since(current.OpensAt));
        _totalsDue = time.GetUtcNow() + TotalsInterval;
    }

    /// <summary>
    /// The close (§4.6): every player's outcome is stored with the dice, so 1004 tells it — always before the 1003 that
    /// shows the dice: the client stops counting on the first, and shows "+N" from it when it reveals the second. A committed
    /// round's close is one frame per zone instead (MD5's 2006, <see cref="ITaiXiuWire.Revealed"/>): its result string, and what the
    /// zone's player gets back — the payout the close stored, which the settlement pays (docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §3.3).
    /// </summary>
    private async Task CloseAsync(RoundRecord round, CancellationToken stop)
    {
        var dice = round.Dice ?? throw new InvalidOperationException($"Round {round.Id} is closed without dice.");
        var matched = round.Matched ?? throw new InvalidOperationException($"Round {round.Id} is closed without a matched total.");
        var closedAt = round.ClosedAt ?? throw new InvalidOperationException($"Round {round.Id} is closed without the time it closed.");
        // The zones watching now: a bettor's own 1004 is built for these, and for no other position of the round.
        TaiXiuWatcher[] watching;
        lock (_gate)
        {
            watching = _telling ??= [.. _watchers];
        }

        // One read: the positions are every player's outcome, and each side's players (the totals need no read of theirs).
        var positions = await database.BackgroundAsync(token => store.ReadPositionsAsync(round.Id, token), stop);
        // What the close did to the jackpot shows with its dice — what it added, or what it popped and the seed it left: read after the close
        // committed, in one statement, for a wire that shows it.
        var jackpot = wire.ShowsJackpot ? await JackpotAtCloseAsync(round.Id, stop) : null;
        var told = _told!;
        // The round told is this one (AdvanceAsync): its md5 was read with its opening; what it reveals, only now that it closed.
        var commitment = told.Commitment is { } committed ? committed with { ResultString = await ResultStringAsync(round, stop) } : null;
        var closed = told with
        {
            Round = round,
            History = Appended(told.History, round),
            Totals = Shown(round, TotalsOf(positions)),
            JackpotShown = jackpot?.Pool ?? told.JackpotShown,
            Commitment = commitment,
        };
        var lag = view.Since(closedAt);
        if (round.Status == RoundStatus.Settled || lag > RetoldAfter)
        {
            // Seen late — or settled already, whatever this host's clock says: a 1003 now would shake the dice for 6 s
            // while the balance has told, or is about to tell, the result.
            Log.ToldLate(logger, "close", round.Sid, (long)lag.TotalMilliseconds);
            metrics.Narrated("retell");
            Retell(closed, positions, closeOf: round.Id);
            metrics.Lag("close", view.Since(closedAt));
            return;
        }

        Shared forWatcher;
        Dictionary<(long PlayerId, WebSocketMessageType Codec), Outgoing[]> forBettors;
        if (commitment is { ResultString: { } resultString })
        {
            var revealed = new TaiXiuMd5Result(dice.First, dice.Second, dice.Third, resultString, closed.Totals.TaiPlayers, closed.Totals.XiuPlayers);
            var nothingBack = Shared.Of(wire.Revealed(revealed, 0));
            forWatcher = nothingBack;
            // A refund is never part of this game's outcome (the house takes every side): one stored is a bug upstream, and the close is
            // told to nobody rather than told without it — the step fails, and is tried again at the next read (the lead's M3b, 2026-12-14).
            foreach (var position in positions)
            {
                if (position.Refund is not 0)
                {
                    throw new InvalidOperationException(
                        $"Round {round.Id}, of a game whose close refunds nothing, stored a refund of {position.Refund?.ToString(CultureInfo.InvariantCulture) ?? "null"} for player {position.PlayerId}.");
                }
            }

            // A bettor who gets nothing back is told what a zone without a bet is: encoded once for all of them.
            forBettors = ForBettors(
                round, positions, watching,
                (_, _, payout, codec) => payout == 0 ? nothingBack.In(codec) : Encode(codec, wire.Revealed(revealed, payout)));
        }
        else
        {
            var result = wire.Result(dice.First, dice.Second, dice.Third, closed.JackpotShown, jackpot?.Popped);
            forWatcher = Shared.Of(wire.SettlementForWatcher(matched), result);
            var dice1003 = Shared.Of(result);
            forBettors = ForBettors(
                round, positions, watching,
                (position, refund, payout, codec) =>
                    [.. Encode(codec, wire.SettlementForBettor(refund + payout, refund, position.Stake, matched)), .. dice1003.In(codec)]);
        }

        // The lobby's icon is told the close with the window's 1003, never before: these frames are built from a round read closed.
        Tell(
            closed,
            forWatcher,
            positions,
            forBettors,
            watching,
            staleAfter: StampAfter(ToldLateAfter - lag),
            closeOf: round.Id,
            lobby: Lobby(() => wire.LobbyClose(dice.First, dice.Second, dice.Third, matched)));
        metrics.Narrated("close");
        // Read once every zone was offered its frames, as an opening's is.
        metrics.Lag("close", view.Since(closedAt));
    }

    /// <summary>
    /// Each bettor's own frames of the close (<paramref name="framesOf"/>: its 1004, then the 1003; a committed round's 2006 with what
    /// it gets back) — for the zones in <paramref name="watching"/>, in the codec each speaks,
    /// built and encoded before the close is shown: all of them or none (a position that cannot be told leaves the close
    /// untold, for the next read to try again, and past <see cref="RetoldAfter"/> for a retell). Not for every position of
    /// the round in both codecs: with 46,000 bettors that was 92,000 frames, some 100 MB, built on the narrator's loop in
    /// front of the tell — for the few thousand zones that take one (review P5.6 round 2, NC-5).
    /// </summary>
    /// <param name="framesOf">A position's frames from it, its refund and its payout as the close stored them, in a codec.</param>
    private static Dictionary<(long PlayerId, WebSocketMessageType Codec), Outgoing[]> ForBettors(
        RoundRecord round, IReadOnlyList<PositionRecord> positions, TaiXiuWatcher[] watching,
        Func<PositionRecord, long, long, WebSocketMessageType, Outgoing[]> framesOf)
    {
        var spoken = new HashSet<(long PlayerId, WebSocketMessageType Codec)>(watching.Length);
        foreach (var watcher in watching)
        {
            spoken.Add((watcher.PlayerId, watcher.Codec));
        }

        var frames = new Dictionary<(long PlayerId, WebSocketMessageType Codec), Outgoing[]>();
        foreach (var position in positions)
        {
            foreach (var codec in Codecs)
            {
                if (!spoken.Contains((position.PlayerId, codec)))
                {
                    continue;
                }

                var refund = position.Refund ?? throw new InvalidOperationException($"Round {round.Id} is closed without player {position.PlayerId}'s refund.");
                var payout = position.Payout ?? throw new InvalidOperationException($"Round {round.Id} is closed without player {position.PlayerId}'s payout.");
                frames.Add((position.PlayerId, codec), framesOf(position, refund, payout, codec));
            }
        }

        return frames;
    }

    /// <summary>
    /// What <paramref name="round"/> shows of its sides: <paramref name="positions"/>, with its virtual table's chips when this version has one
    /// (<see cref="ITaiXiuShownGuests"/>) — those down by now, on the clock that stamped its opening.
    /// </summary>
    private SideTotals Shown(RoundRecord round, SideTotals positions) =>
        guests is null ? positions : guests.Shown(round, positions, view.Since(round.OpensAt));

    /// <summary>Each side's stake and players as a round's positions add up to: what game.round_side holds for it.</summary>
    private static SideTotals TotalsOf(IReadOnlyList<PositionRecord> positions)
    {
        var totals = default(SideTotals);
        foreach (var position in positions)
        {
            totals = position.Side == Side.Tai
                ? totals with { TaiStake = totals.TaiStake + position.Stake, TaiPlayers = totals.TaiPlayers + 1 }
                : totals with { XiuStake = totals.XiuStake + position.Stake, XiuPlayers = totals.XiuPlayers + 1 };
        }

        return totals;
    }

    /// <summary>
    /// A round refunded whole: what is shown becomes it, and its bettors are told (E8-i) — once: a refunded round never
    /// changes again, so what is shown never comes back to it. A committed round's end is told to every zone too (MD5's 2006
    /// without dice, <see cref="ITaiXiuWire.RoundVoided"/>): as any narration — NEVER kept through a snapshot, as the notice is.
    /// Every 2006 stops the round its client shows (TXM:784): one taken after a snapshot of the next round, which takes bets,
    /// stopped that round (the lead's Q2, 2026-12-14).
    /// </summary>
    private async Task VoidAsync(RoundRecord round, CancellationToken stop)
    {
        var bettors = await BettorsAsync(round, stop);
        var notice = VoidNotice(round.Sid);
        var ended = wire.ShowsCommitment ? Shared.Of(wire.RoundVoided()) : null;
        Tell(_told! with { Round = round }, ended);
        TellVoid(round, bettors, notice);
    }

    /// <summary>The notice of a refunded round (E8-i), encoded before the round is shown as refunded — like every frame told.</summary>
    private Shared VoidNotice(long sid)
    {
        var notice = Shared.Of(wire.Error(TaiXiuMessages.Voided(sid)));
        notice.EncodeBoth();
        return notice;
    }

    /// <summary>
    /// The refunded rounds a retell owes a notice for: the current one when it is refunded, and those refunded within
    /// <see cref="RefundNoticeOwed"/> that this narrator did not see end — it started after them, or looked away. Those
    /// are looked for only when a session it passed over has no dice: every session after the newest round that opened
    /// before that time is a round read with its dice, the current one, or a refund. Their bettors are then read once.
    /// </summary>
    private async Task<List<Refund>> RefundsAsync(
        IReadOnlyList<RoundRecord> history, RoundRecord current, IReadOnlyList<PositionRecord> positions, CancellationToken stop)
    {
        var refunds = new List<Refund>();
        var since = time.GetUtcNow() - RefundNoticeOwed;
        // A refund told as it happened is found again among the sessions a later catch-up passed over: told once.
        HashSet<long> known;
        lock (_gate)
        {
            known = [.. _refunds.Select(refund => refund.Sid)];
        }

        // Rounds follow one another: nothing refunded since then comes before a round that opened before then. With no
        // such round among those read, they are every round the game has had with dice — or a hundred within ten minutes.
        var from = history.Count < HistoryLength ? 1 : history[0].Sid;
        for (var i = history.Count - 1; i >= 0; i--)
        {
            if (history[i].OpensAt < since)
            {
                from = history[i].Sid + 1;
                break;
            }
        }

        if (current.Sid - from > history.Count(round => round.Sid >= from && round.Sid < current.Sid))
        {
            var bettors = await database.BackgroundAsync(token => store.ReadRefundedBettorsAsync(from, current.Sid - 1, since, token), stop);
            foreach (var round in bettors.GroupBy(bettor => (bettor.Sid, bettor.VoidedAt)).Where(round => !known.Contains(round.Key.Sid)))
            {
                refunds.Add(new Refund(round.Key.Sid, round.Key.VoidedAt, [.. round.Select(bettor => bettor.PlayerId)], VoidNotice(round.Key.Sid)));
            }
        }

        if (current is { Status: RoundStatus.Voided, VoidedAt: { } voidedAt })
        {
            refunds.Add(new Refund(current.Sid, voidedAt, [.. positions.Select(position => position.PlayerId)], VoidNotice(current.Sid)));
        }

        foreach (var refund in refunds)
        {
            Log.VoidTold(logger, refund.Sid, refund.Owed.Count);
            metrics.Narrated("void");
        }

        return refunds;
    }

    private async Task<HashSet<long>> BettorsAsync(RoundRecord round, CancellationToken stop)
    {
        var positions = await database.BackgroundAsync(token => store.ReadPositionsAsync(round.Id, token), stop);
        return [.. positions.Select(position => position.PlayerId)];
    }

    /// <summary>
    /// The notice of a round refunded under the narrator's eyes, to the zones of its bettors: a toast no snapshot shows, so
    /// it is kept through one — sent after it (<see cref="TaiXiuWatcher.Offer"/>). Every bettor stays owed it, those
    /// whose zones are told here too (<see cref="NoticesAnswered"/>).
    /// </summary>
    private void TellVoid(RoundRecord round, HashSet<long> bettors, Shared notice)
    {
        long version;
        var watching = new List<TaiXiuWatcher>();
        var count = bettors.Count;
        lock (_gate)
        {
            version = ++_version;
            foreach (var watcher in _telling ??= [.. _watchers])
            {
                if (bettors.Contains(watcher.PlayerId))
                {
                    watching.Add(watcher);
                }
            }

            // From here the set is the refund's: every bettor is owed the notice.
            Owe(new Refund(round.Sid, round.VoidedAt ?? time.GetUtcNow(), bettors, notice));
        }

        foreach (var watcher in watching)
        {
            // Unless a snapshot of the zone took the notice along in between: once a zone.
            watcher.OfferNotice(version, round.Sid, notice.In(watcher.Codec));
        }

        Log.VoidTold(logger, round.Sid, count);
        metrics.Narrated("void");
        if (round.VoidedAt is { } voidedAt)
        {
            metrics.Lag("void", time.GetUtcNow() - voidedAt);
        }
    }

    /// <summary>
    /// Something happened that was not seen: what is shown is read again, and every zone gets a fresh snapshot — never a
    /// result told late. A round refunded meanwhile — the current one, or one passed over — still has its notice told: after
    /// the snapshot, to each of its bettors.
    /// </summary>
    private async Task CatchUpAsync(RoundRecord current, CancellationToken stop)
    {
        var history = await database.BackgroundAsync(token => store.ReadHistoryAsync(HistoryLength, token), stop);
        var totals = Shown(current, await database.BackgroundAsync(token => store.ReadSideTotalsAsync(current.Id, token), stop));
        // Once, for every zone's snapshot — and for the notice of a round refunded.
        var positions = await database.BackgroundAsync(token => store.ReadPositionsAsync(current.Id, token), stop);
        var refunds = await RefundsAsync(history, current, positions, stop);
        var commitment = await CommitmentAsync(current, stop);
        Log.CaughtUp(logger, _told!.Round.Sid, current.Sid);
        metrics.Narrated("retell");
        if (current is { Status: RoundStatus.Voided, VoidedAt: { } voidedAt })
        {
            metrics.Lag("void", time.GetUtcNow() - voidedAt);
        }

        // The zones watching are told a close they did not see by this retelling, when the round it shows is closed.
        Retell(
            _told with { Round = current, History = History(history), Totals = totals, Commitment = commitment },
            positions,
            refunds,
            closeOf: current.Status is RoundStatus.Closed or RoundStatus.Settled ? current.Id : 0);
        _totalsDue = time.GetUtcNow() + TotalsInterval;
    }

    /// <summary>1008, at most once per <see cref="TotalsInterval"/>, only while betting and only when they changed.</summary>
    private async Task TotalsAsync(RoundRecord round, CancellationToken stop)
    {
        var now = time.GetUtcNow();
        if (now < _totalsDue)
        {
            return;
        }

        _totalsDue = now + TotalsInterval;
        // With a virtual table's chips: they go down while nobody bets, and are told as a bet is.
        var totals = Shown(round, await database.BackgroundAsync(token => store.ReadSideTotalsAsync(round.Id, token), stop));
        var told = _told!;
        if (totals == told.Totals)
        {
            return;
        }

        var frame = Shared.Of(wire.Totals(
            new TaiXiuSideTotals(totals.TaiStake, totals.TaiPlayers),
            new TaiXiuSideTotals(totals.XiuStake, totals.XiuPlayers)));
        Tell(told with { Totals = totals }, frame, canWait: true, lobby: Lobby(() => wire.LobbyTotals(totals.TaiStake, totals.XiuStake)));
        metrics.Narrated("totals");
    }

    /// <summary>
    /// 1011 for the lines written since the last read: every read of the round reads the chat too — the lines it has not
    /// seen (<see cref="LiveChat.Reading"/>); chat never travels on the bus. Which of them are told now is
    /// <see cref="LiveChat"/>'s to say: no more than <see cref="ChatLinesPerSecond"/> in any second, the writer told
    /// longest ago first. A line joins the history a snapshot carries when it is TOLD; one that will not be — too old,
    /// or over a bound — is counted (<c>taixiu.chat.held</c>) and told to its writer's own zones, nobody else's
    /// (<see cref="ToWriters"/>), where it stays in the history (<see cref="OwnChatsAfter"/>).
    /// </summary>
    private async Task ChatAsync(CancellationToken stop)
    {
        var told = _told!;
        if (!_chatRead)
        {
            // The chat's first read that answers, after a start whose own could not: what it finds was written before this
            // narrator could tell anything. History, as when that first read answers — a snapshot's from now on. Told
            // as lines just written, four of them came "live" and the others behind them, a second at a time, to zones
            // that had been shown an empty box (review P5.6 round 2, NR-6). Those zones have it at their next snapshot.
            var newest = await database.BackgroundAsync(token => chat.ReadNewestAsync(ChatLength, token), stop);
            _liveChat.Begin(newest);
            _chatRead = true;
            if (newest.Lines.Count > 0)
            {
                Tell(told with { Chat = newest.Lines });
            }

            return;
        }

        var reading = _liveChat.Reading;
        var read = await database.BackgroundAsync(
            token => chat.ReadUnseenAsync(reading.After, reading.Seen, LiveChat.ReadBound, reading.Newest, token), stop);
        var turn = _liveChat.Next(told.Chat, read);
        if (turn.Live.Length > 0 || turn.Held.Length > 0)
        {
            // Everything is built and encoded before the turn counts: a fault here leaves it for the next read, whole.
            var frames = turn.Live.Length == 0 ? null : Shared.Of([.. turn.Live.Select(line => wire.Chat(line.DisplayName, line.Body))]);
            frames?.EncodeBoth();
            var own = ToWriters(turn);
            var ownChat = OwnChatsAfter(told.Chat, turn);
            // And it counts BEFORE it is shown: from here the lines are told, whatever becomes of an offer to a zone —
            // counted after, a fault among the offers had the same lines told a second time at the next read.
            _liveChat.Told(turn);
            Tell(told with { Chat = turn.History }, frames, own: own, canWait: true, ownChat: ownChat);
            metrics.Narrated("chat");
        }
        else
        {
            // Nothing to tell; where the next read goes on from moves all the same.
            _liveChat.Told(turn);
        }

        if (turn.Held.Length > 0)
        {
            metrics.ChatHeld(turn.Held.Length);
        }

        if (turn.Skipped > 0)
        {
            metrics.ChatUnread(turn.Skipped);
            if (_chatSkips.TryWrite(out var heldBack))
            {
                Log.ChatSkipped(logger, turn.Skipped, LiveChat.ReadBound, heldBack);
            }
        }
    }

    /// <summary>
    /// The lines that will not be told live, for their writers' zones alone: each writer's, then the lines everyone is
    /// told in the same turn. Encoded here, before the turn is told. The client shows a player nothing of its own line
    /// until the server sends it back (TaiXiuChatView.ts:155-165, TaiXiuMessageHandler.ts:142-145): told to nobody, a
    /// line left its writer an emptied box and no word why — and a second try, a third, answered "too fast" (review P5.6
    /// round 2, NR-2). Nobody else's frames change.
    /// </summary>
    private Dictionary<(long PlayerId, WebSocketMessageType Codec), Outgoing[]>? ToWriters(LiveChat.Turn turn)
    {
        if (turn.Held.Length == 0)
        {
            return null;
        }

        var own = new Dictionary<(long PlayerId, WebSocketMessageType Codec), Outgoing[]>();
        foreach (var writer in turn.Held.GroupBy(line => line.PlayerId))
        {
            JsonArray[] frames = [.. writer.Concat(turn.Live).Select(line => wire.Chat(line.DisplayName, line.Body))];
            foreach (var codec in Codecs)
            {
                own.Add((writer.Key, codec), Encode(codec, frames));
            }
        }

        return own;
    }

    /// <summary>
    /// The chat as each player with a line handed back to it shows it, after <paramref name="turn"/>: what its zones were
    /// sent, in that order — its own lines, then the lines everyone is told. A snapshot of such a zone carries THAT
    /// (<see cref="Describe"/>): the room's history holds only what the room was told, and the client's box is replaced
    /// by <c>cH</c> — without this, a player's own line vanished from its box at its next snapshot. Null when nothing
    /// changes. A player's is dropped once it holds the room's lines alone.
    /// </summary>
    private Dictionary<long, IReadOnlyList<ChatLineRecord>>? OwnChatsAfter(IReadOnlyList<ChatLineRecord> shown, LiveChat.Turn turn)
    {
        var kept = _ownChat;
        if (kept.Count == 0 && turn.Held.Length == 0)
        {
            return null;
        }

        var next = new Dictionary<long, IReadOnlyList<ChatLineRecord>>();
        var handedBack = turn.Held.ToLookup(line => line.PlayerId);
        foreach (var (player, lines) in kept)
        {
            IReadOnlyList<ChatLineRecord> theirs = [.. lines.Concat(handedBack[player]).Concat(turn.Live).TakeLast(ChatLength)];
            if (!theirs.SequenceEqual(turn.History))
            {
                next.Add(player, theirs);
            }
        }

        foreach (var writer in handedBack)
        {
            if (!kept.ContainsKey(writer.Key))
            {
                next.Add(writer.Key, [.. shown.Concat(writer).Concat(turn.Live).TakeLast(ChatLength)]);
            }
        }

        // The oldest come first in a dictionary nothing was removed from: those leave.
        foreach (var player in next.Keys.Take(Math.Max(0, next.Count - OwnChatsKept)).ToArray())
        {
            next.Remove(player);
        }

        return next;
    }

    /// <summary>
    /// What is shown becomes <paramref name="told"/>, and each zone is offered its frames for it — in the order told: the
    /// loop alone tells, one change after the other. Every zone's frames are built and encoded BEFORE the change is shown: a
    /// fault there leaves it untold, for the next read to try again — never told to some zones and, shown already, to the
    /// others never (review P5.6, N-10). A zone for which no frames were built is told by a snapshot: every zone is told.
    /// </summary>
    /// <param name="everyone">The frames of every zone whose player has none of its own; null when the change has no frame.</param>
    /// <param name="positions">
    /// The round's positions, when the change knows them whole — the close read them; a round that opens has none: known
    /// from now on.
    /// </param>
    /// <param name="own">
    /// By player and codec, the frames a zone gets in place of <paramref name="everyone"/>'s, encoded already (a bettor's
    /// 1004 at the close; a chat line told to its writer alone).
    /// </param>
    /// <param name="ownBuiltFor">
    /// The zones <paramref name="own"/> was built for, when it holds frames for those zones only. A zone that joined since,
    /// whose player has a position in the round and no frames here, gets a snapshot in their place — it shows the round
    /// as it is now, the player's own 1004 first (<see cref="SnapshotAsync"/>).
    /// </param>
    /// <param name="canWait">
    /// The totals, a chat line: in a room of more than <see cref="WakePump.Floor"/> zones each zone's turn is queued at the
    /// wake pump's pace, not all at once (P-1). Everything else — a new round, a close — wakes every zone now.
    /// </param>
    /// <param name="staleAfter">
    /// A close, a new round: the instant of the monotonic clock (<see cref="Timestamp"/>) past which a zone that has not
    /// taken the frames yet gets a snapshot in their place — <see cref="ToldLateAfter"/> after the transition. Null for
    /// what is as true later as now.
    /// </param>
    /// <param name="closeOf">The round whose close these frames tell (its id): a zone that takes them was told it. 0 otherwise.</param>
    /// <param name="ownChat">The chat of the players who show another than the room's, from this telling on; null when it does not change.</param>
    private void Tell(
        Told told,
        Shared? everyone = null,
        IReadOnlyList<PositionRecord>? positions = null,
        Dictionary<(long PlayerId, WebSocketMessageType Codec), Outgoing[]>? own = null,
        TaiXiuWatcher[]? ownBuiltFor = null,
        bool canWait = false,
        long? staleAfter = null,
        long closeOf = 0,
        Dictionary<long, IReadOnlyList<ChatLineRecord>>? ownChat = null,
        Shared? lobby = null)
    {
        everyone?.EncodeBoth();
        lobby?.EncodeBoth();
        long version;
        TaiXiuWatcher[] watchers;
        TaiXiuLobbyWatch[] lobbyWatching;
        HashSet<TaiXiuWatcher>? unbuilt = null;
        lock (_gate)
        {
            _told = told;
            if (ownChat is not null)
            {
                _ownChat = ownChat;
            }

            if (positions is not null)
            {
                Know(told.Round, positions);
            }

            version = ++_version;
            watchers = _telling ??= [.. _watchers];
            lobbyWatching = LobbyToTell(lobby);
            if (own is not null && ownBuiltFor is not null && !ReferenceEquals(watchers, ownBuiltFor) && _positions is { } book)
            {
                // A zone joined or left while the frames were built: the zones of a player in the round's book that
                // have none are told by a snapshot.
                foreach (var watcher in watchers)
                {
                    if (book.ByPlayer.ContainsKey(watcher.PlayerId) && !own.ContainsKey((watcher.PlayerId, watcher.Codec)))
                    {
                        (unbuilt ??= []).Add(watcher);
                    }
                }
            }
        }

        var paced = canWait && watchers.Length > WakePump.Floor;
        foreach (var watcher in watchers)
        {
            if (unbuilt is not null && unbuilt.Contains(watcher))
            {
                watcher.Stale(version, closeOf);
                continue;
            }

            var frames = own is not null && own.TryGetValue((watcher.PlayerId, watcher.Codec), out var theirs) ? theirs : everyone?.In(watcher.Codec);
            if (frames is not null)
            {
                watcher.Offer(version, frames, paced: paced, staleAfter: staleAfter, closeOf: closeOf);
            }
        }

        TellLobby(lobbyWatching, lobby, version, canWait, staleAfter);
    }

    /// <summary>
    /// What is shown becomes <paramref name="told"/>, and every zone gets a fresh snapshot in place of frames — served from
    /// <paramref name="positions"/>, the round's, read once for them all. The notices of <paramref name="refunds"/> are
    /// owed from the same instant: the snapshot each bettor's zone is pushed now is followed by them, and so is the answer
    /// to the player's own next 1005.
    /// </summary>
    /// <param name="closeOf">
    /// The round whose close this retelling tells the zones watching (its id): a close seen too late for its frames, or
    /// found by a catch-up. 0 for any other — and for the narrator's first telling: nobody watched before it.
    /// </param>
    private void Retell(Told told, IReadOnlyList<PositionRecord> positions, IReadOnlyList<Refund>? refunds = null, long closeOf = 0)
    {
        long version;
        TaiXiuWatcher[] watchers;
        TaiXiuLobbyWatch[] lobbyWatching;
        lock (_gate)
        {
            _told = told;
            Know(told.Round, positions);
            version = ++_version;
            watchers = _telling ??= [.. _watchers];
            lobbyWatching = _lobby.Count == 0 ? [] : _lobbyTelling ??= [.. _lobby];
            foreach (var refund in refunds ?? [])
            {
                Owe(refund);
            }
        }

        foreach (var watcher in watchers)
        {
            watcher.Stale(version, closeOf);
        }

        // The lobby's icons too: a fresh 1016 — with the dice once the round it shows is closed.
        foreach (var watch in lobbyWatching)
        {
            watch.Stale(version);
        }
    }

    /// <summary>
    /// Under _gate: <paramref name="read"/> are the positions of <paramref name="round"/>, whole. Once the round closed they
    /// are every player's outcome, for good. While it takes bets, a bet this host took after they were read
    /// (<see cref="BetTaken"/>) is the newer of the two: stakes only grow.
    /// </summary>
    private void Know(RoundRecord round, IReadOnlyList<PositionRecord> read)
    {
        if (_positions is not { } positions || positions.RoundId != round.Id)
        {
            _positions = positions = new RoundPositions(round.Id, round.Sid);
        }

        if (round.Status is RoundStatus.Closed or RoundStatus.Settled)
        {
            // The book BECOMES what the close read, and stays that: a stake this host was told of and the read does not
            // hold is not kept beside it — whatever the order in which the two came.
            positions.ByPlayer.Clear();
            positions.Sealed = true;
            foreach (var position in read)
            {
                positions.ByPlayer[position.PlayerId] = position;
            }

            return;
        }

        foreach (var position in read)
        {
            if (!positions.ByPlayer.TryGetValue(position.PlayerId, out var known) || known.Stake < position.Stake)
            {
                positions.ByPlayer[position.PlayerId] = position;
            }
        }
    }

    private static TaiXiuPastResult[] History(IReadOnlyList<RoundRecord> rounds) =>
        [.. rounds.Select(Past)];

    /// <summary>The history with <paramref name="round"/> last — once: read at the start, it may hold it already.</summary>
    private static IReadOnlyList<TaiXiuPastResult> Appended(IReadOnlyList<TaiXiuPastResult> history, RoundRecord round)
    {
        if (history.Count > 0 && history[^1].Sid >= round.Sid)
        {
            return history;
        }

        var skip = Math.Max(0, history.Count + 1 - HistoryLength);
        return [.. history.Skip(skip), Past(round)];
    }

    private static TaiXiuPastResult Past(RoundRecord round)
    {
        var dice = round.Dice ?? throw new InvalidOperationException($"Round {round.Id} has no dice to show.");
        return new TaiXiuPastResult(round.Sid, dice.First, dice.Second, dice.Third);
    }

    /// <summary>
    /// What the narrator shows: the round, the results before it (with it, once closed), its totals, the last chat lines
    /// (by id, oldest first).
    /// </summary>
    /// <param name="JackpotShown">The game's jackpot as last read — for a wire that shows it alone (<see cref="ITaiXiuWire.ShowsJackpot"/>):
    /// read when the narration begins and at every close, which is where a round adds to it.</param>
    /// <param name="Commitment">The round's commitment — for a wire that shows it alone (<see cref="ITaiXiuWire.ShowsCommitment"/>): read
    /// with every round told, and its result string with its close.</param>
    internal sealed record Told(
        RoundRecord Round,
        IReadOnlyList<TaiXiuPastResult> History,
        SideTotals Totals,
        IReadOnlyList<ChatLineRecord> Chat,
        long? JackpotShown = null,
        RoundCommitment? Commitment = null);

    /// <summary>
    /// A committed round as its frames show it: the md5 published with its opening, and its result string (<c>rs</c>) once it has closed
    /// — null before: of a round still taking bets it is its result.
    /// </summary>
    internal sealed record RoundCommitment(string Md5, string? ResultString);

    /// <summary>A refunded round, its notice, and the bettors still owed it (<see cref="NoticesAnswered"/>).</summary>
    private sealed record Refund(long Sid, DateTimeOffset VoidedAt, HashSet<long> Owed, Shared Notice);

    /// <summary>
    /// What this host knows of the players' positions in one round (under _gate): what was read of them whole — by a retell,
    /// by the close; nothing, for a round told as it opened — and the bets this host took in it since. The book of the
    /// round TOLD is always whole in that sense; a newer round's is the bets taken in it before the narrator tells it.
    /// </summary>
    private sealed class RoundPositions(long roundId, long sid)
    {
        public long RoundId { get; } = roundId;

        public long Sid { get; } = sid;

        public Dictionary<long, PositionRecord> ByPlayer { get; } = [];

        /// <summary>The book holds the round's close: every position with its outcome, and no bet is added to it.</summary>
        public bool Sealed { get; set; }
    }

    /// <summary>The snapshot of a zone without a bet as built for <see cref="Version"/>, with the time it shows.</summary>
    private sealed record SharedSnapshot(long Version, DateTimeOffset At, Shared Frames);

    /// <summary>Frames told to every zone the same: encoded once per codec, shared by every socket that sends them.</summary>
    private sealed class Shared(Func<WebSocketMessageType, Outgoing[]> encode)
    {
        private readonly Lazy<Outgoing[]> _binary = new(() => encode(WebSocketMessageType.Binary));
        private readonly Lazy<Outgoing[]> _text = new(() => encode(WebSocketMessageType.Text));

        public static Shared Of(params JsonArray[] frames) => new(codec => Encode(codec, frames));

        public Outgoing[] In(WebSocketMessageType codec) => codec == WebSocketMessageType.Binary ? _binary.Value : _text.Value;


        /// <summary>Encoded now, in both codecs: what cannot be encoded fails here, before any zone is told.</summary>
        public void EncodeBoth()
        {
            _ = _binary.Value;
            _ = _text.Value;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu's narrator could not read the round: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void StepUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Tài Xỉu's narrator failed; {HeldBack} more such failures since the last line")]
        public static partial void StepFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A Tài Xỉu snapshot could not be read: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void SnapshotUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "A Tài Xỉu snapshot failed; {HeldBack} more such failures since the last line")]
        public static partial void SnapshotFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu's narrator missed what happened between session {Told} and session {Current}: every zone gets a fresh snapshot")]
        public static partial void CaughtUp(ILogger logger, long told, long current);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu's narrator saw the {Change} of session {Sid} {Lag} ms after it happened: every zone gets a fresh snapshot instead of frames told late")]
        public static partial void ToldLate(ILogger logger, string change, long sid, long lag);

        [LoggerMessage(Level = LogLevel.Information, Message = "Tài Xỉu session {Sid} was refunded; its {Bettors} players are told")]
        public static partial void VoidTold(ILogger logger, long sid, int bettors);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu's chat is written faster than it can be read: {Skipped} lines were skipped unread to take the newest {Taken}; {HeldBack} more such skips since the last line")]
        public static partial void ChatSkipped(ILogger logger, int skipped, int taken, long heldBack);
    }
}
