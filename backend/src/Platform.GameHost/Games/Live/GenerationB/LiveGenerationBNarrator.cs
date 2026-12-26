using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.Slots;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live.Chat;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Protocol.Live;
using Platform.Protocol.Slots;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.Live.GenerationB;

/// <summary>
/// Tells the zones watching one gen-B Live game (<typeparamref name="TGame"/>) what happens at its table, on a host of the gen-B wire
/// (docs/cong/go88/HOP-DONG-LIVE.md §2.2, §3.2): it follows the table as this host's core reads it (<see cref="ILiveBetDesk.WaitForChangeAsync"/>)
/// and offers each moment to the watchers of this host's sockets (<see cref="LiveGenerationBWatcher"/>) — a new round, the totals, the result
/// (<c>wm</c> each player's own, read after the COMMIT that paid it), a refund (cmd 1 to its bettors), the room's count where the game tells
/// it — and the room's chat. The live narrators of Sunwin, for this wire. The totals, the count and the player list are
/// the players' and the guests' of its virtual table (<see cref="LiveGenerationBGuests{TGame}"/>), one table to every page. One per game: a type
/// of its own, so that the host starts each (two hosted services of one type, registered by a factory, would be one).
/// </summary>
/// <remarks>
/// <para>
/// The jackpot (<see cref="LiveGenerationBJackpot{TGame}"/>) is told with the results and in the snapshots: the pool is read as the table is
/// first told and at each result, never between — a pop is decided just before its round is settled, and the pool it left would tell it
/// before the result does.
/// </para>
/// <para>
/// 🔴 Registered only where the gen-B wire is served (<see cref="LiveGenerationBHosting"/>), never through <see cref="LiveGameCatalog"/> as an
/// <c>IDualGame</c> (<see cref="ILiveGenerationBGame"/>: the lead of the portals' decision, 2026-12-14).
/// </para>
/// <para>
/// The game's switch, as this host last read it (<see cref="GameSwitchCache"/>, every 2 s): closed — never read, or unread for more than
/// <see cref="GameSwitchCache.StaleAfter"/> — the frames say <c>errC</c> 10005 and the table is the maintenance snapshot; a bet is refused at
/// its command (the only gate of the switch on a bet: the core's batch does not read it, its round driver only opens no new round). Each
/// change of it is told to every zone with the totals, the frame the page ends or starts its maintenance on — a read that answers again
/// ends the maintenance an outage began.
/// </para>
/// <para>
/// What a snapshot shows is what was TOLD (<see cref="Told"/>: a version and the table it told, swapped whole): a moment told at version V
/// and a table shown at V never both reach a zone. A round's result is told once ours on it has ended (settled or refunded), or
/// <see cref="FinishGrace"/> after the Dealer's, whichever is first.
/// </para>
/// <para>
/// The game's icon in the lobby of the MINIGAME socket follows it too (<see cref="ILobbyFollower"/>, 10003 / 10004): its watches are told
/// only that something changed — the switch, a new round, a result — and each builds its one frame from the table as told when its turn
/// comes (<see cref="LiveGenerationBLobbyWatch"/>, <see cref="LobbyFrame"/>).
/// </para>
/// </remarks>
internal sealed class LiveGenerationBNarrator<TGame> : BackgroundService, ILivestreamChatListener, ILiveGenerationBNarrator, ILobbyFollower, ILiveGenerationBLobbyRow
    where TGame : class, ILiveGenerationBGame
{
    /// <summary>The longest the narrator sleeps when the table does not change: what is due by the clock (a start, a result) is told by then.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);

    /// <summary>How long a new Dealer round waits for ours before its start is told without it (ours opened late, or the switch is closed).</summary>
    public static readonly TimeSpan StartGrace = TimeSpan.FromSeconds(3);

    /// <summary>How long a Dealer's result waits for ours to end before it is told without our money.</summary>
    public static readonly TimeSpan FinishGrace = TimeSpan.FromSeconds(10);

    /// <summary>How often the totals may be told again while bets come.</summary>
    public static readonly TimeSpan TotalsEvery = TimeSpan.FromMilliseconds(500);

    /// <summary>How often the room's count may be told alone: at most once a second, never at each join or leave (the lead of the portals, 2026-12-14).</summary>
    public static readonly TimeSpan RoomCountEvery = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);
    private static readonly IReadOnlyDictionary<short, long> NoStakes = new Dictionary<short, long>();

    private readonly TGame _game;
    private readonly ILiveBetDesk _desk;
    private readonly DatabaseWork _database;
    private readonly RetryJitter _jitter;
    private readonly TimeProvider _time;
    private readonly ILivestreamChat _chat;
    private readonly GameSwitchCache _switch;
    private readonly LiveGenerationBGuests<TGame> _guests;
    private readonly LiveGenerationBJackpot<TGame> _jackpot;
    private readonly ILogger<LiveGenerationBNarrator<TGame>> _logger;
    private readonly ConcurrentDictionary<LiveGenerationBWatcher, byte> _watchers = new();
    private readonly ConcurrentDictionary<LiveGenerationBLobbyWatch, byte> _lobby = new();
    private readonly ConcurrentQueue<(LiveGenerationBWatcher Watcher, long RoundId)> _owed = new();
    private readonly LogThrottle _failures;
    private readonly LogThrottle _tableFailures;
    private readonly LogThrottle _chatFailures;

    // What tables show: swapped whole, its version first.
    private Told? _told;
    private long _version;

    // The chat pump's own: the last stamp told, so that no two lines in a row share one.
    private long _stamp;

    // The narration loop's own.
    private long _viewVersion;
    private long _session;
    private bool _started;
    private bool _startedBare;
    private bool _finished;
    private long _sessionSeenAt;
    private long _resultSeenAt;
    private long _refundTold;
    private long _totalsToldAt;
    private bool _lobbyDue;
    private IReadOnlyList<LiveGenerationBGate>? _totalsTold;
    private bool _closedTold;
    private long _usersTold;
    private long _usersToldAt;
    private long _pool;

    public LiveGenerationBNarrator(
        TGame game,
        ILiveBetDesk desk,
        DatabaseWork database,
        RetryJitter jitter,
        TimeProvider time,
        ILivestreamChat chat,
        IGameSwitches switches,
        LiveGenerationBGuests<TGame> guests,
        LiveGenerationBJackpot<TGame> jackpot,
        ILogger<LiveGenerationBNarrator<TGame>> logger)
    {
        _game = game;
        _desk = desk;
        _database = database;
        _jitter = jitter;
        _time = time;
        _chat = chat;
        _guests = guests;
        _jackpot = jackpot;
        _logger = logger;
        _switch = new GameSwitchCache(switches, [game.GameId], time, logger);
        _failures = new LogThrottle(time, LogWindow);
        _tableFailures = new LogThrottle(time, LogWindow);
        _chatFailures = new LogThrottle(time, LogWindow);
    }

    /// <summary>The game.</summary>
    public TGame Game => _game;

    public string Plugin => _game.Wire.Plugin;

    /// <summary>Whether the game's switch is open as this host last read it: never read, or unread too long, it is closed.</summary>
    public bool Open => _switch.IsOpen(_game.GameId);

    /// <summary>The table as last told, or null before the first telling.</summary>
    public Told? LastTold => Volatile.Read(ref _told);

    /// <summary>The Dealer round whose result is not told yet; 0 when the newest one's is, or before the first telling.</summary>
    public long UntoldSession => LastTold is { ResultTold: false, View.Table.Dealer: { } dealer } ? dealer.SessionId : 0;

    public LobbyJackpotShown? LobbyRow
    {
        get
        {
            if (!Open || LastTold is not { } told || (_jackpot.Runs && told.Jackpot == 0))
            {
                return null;
            }

            var road = LiveGenerationBNarration.History(_game, told.View.Results, UntoldSession);
            return new LobbyJackpotShown(
                checked((short)_game.Wire.LobbyGame), 0, told.Jackpot, [.. road.TakeLast(SimmsJsonLobbyJackpotRows.ResultsShown).Select(result => result.Faces.Sum())]);
        }
    }

    /// <summary>The players watching the game on this host, each once, and the guests at its virtual table (<c>tTU</c>).</summary>
    public long Users() => _watchers.Keys.Select(watcher => watcher.PlayerId).Distinct().LongCount() + _guests.Now().Count;

    /// <summary>The same, by id: the room's player list.</summary>
    public IReadOnlyList<LiveGenerationBPlayer> Players() =>
        [.. _watchers.Keys.Select(watcher => new LiveGenerationBPlayer(watcher.PlayerId, watcher.DisplayName)).Concat(_guests.Now()).DistinctBy(player => player.PlayerId).OrderBy(player => player.PlayerId)];

    /// <summary>A table as the pages are shown it: the players' bets and the guests' chips. The one every frame's totals come from.</summary>
    public LiveTableRead Shown(LiveTableRead table) => _guests.Shown(table);

    /// <summary>Whether a page of this host watches the game now.</summary>
    public bool Watched => !_watchers.IsEmpty;

    /// <summary>Work loop: a watcher for the zone from now on, in place of the one it had.</summary>
    public LiveGenerationBWatcher Watch(long playerId, string displayName, IZoneWatches zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var watcher = new LiveGenerationBWatcher(this, zone, playerId, displayName);
        _watchers[watcher] = 0;
        zone.Watch(watcher);
        return watcher;
    }

    /// <summary>Work loop: the zone's watcher, made now if it has none.</summary>
    public LiveGenerationBWatcher WatcherOf(long playerId, string displayName, IZoneWatches zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return zone.Watching(Plugin) as LiveGenerationBWatcher ?? Watch(playerId, displayName, zone);
    }

    public void Leave(LiveGenerationBWatcher watcher) => _watchers.TryRemove(watcher, out _);

    /// <summary>The lobby icons following the game on this host, one per zone.</summary>
    public int LobbyIcons => _lobby.Count;

    /// <summary>
    /// Work loop, the lobby's 10001: the zone's icon follows the game from now on, and its next turn tells it where the game stands — afresh
    /// for a zone that follows already: the client sends 10001 after every minigame LogIn.
    /// </summary>
    public void Follow(IZoneWatches zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (zone.Watching(LiveGenerationBLobbyWatch.KeyOf(Plugin)) is not LiveGenerationBLobbyWatch watch)
        {
            watch = new LiveGenerationBLobbyWatch(this, zone);
            _lobby[watch] = 0;
            zone.Watch(watch);
        }

        watch.TellAfresh();
    }

    /// <summary>Work loop, the lobby's 10002: the zone's icon is told nothing more (its watch disposed: <see cref="LeaveLobby"/>).</summary>
    public void Leave(IZoneWatches zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        zone.Unwatch(LiveGenerationBLobbyWatch.KeyOf(Plugin));
    }

    /// <summary>A lobby watch disposed — the zone's 10002, its LogOut, its socket's end: it is told nothing more.</summary>
    public void LeaveLobby(LiveGenerationBLobbyWatch watch) => _lobby.TryRemove(watch, out _);

    /// <summary>
    /// The lobby icon's frame, read now: from the table as told, the switch as last read and the clock (<see cref="LiveGenerationBNarration.LobbyOf"/>);
    /// the maintenance alone while the switch is closed; null before the first telling of an open game — that telling marks every icon again.
    /// </summary>
    public Outgoing[]? LobbyFrame(WebSocketMessageType codec)
    {
        var closed = !Open;
        if (Volatile.Read(ref _told) is not { } told)
        {
            return closed ? Encode(codec, _game.Wire.Lobby(new LiveGenerationBLobby(null, null, Closed: true))) : null;
        }

        return Encode(codec, _game.Wire.Lobby(LiveGenerationBNarration.LobbyOf(_game, told.View, told.ResultTold, closed, _time.GetUtcNow())));
    }

    /// <summary>
    /// A bet of this zone whose outcome nobody knows (the core's <c>MayBeTaken</c>): at the narrator's next turn, what the database holds of
    /// the player on that round goes to the zone as a bet's answer — the truth, never a guess, never a resend. Its gold comes with the lobby's push.
    /// </summary>
    public void Owe(IZoneWatches? zone, long roundId)
    {
        if (zone?.Watching(Plugin) is LiveGenerationBWatcher watcher)
        {
            _owed.Enqueue((watcher, roundId));
        }
    }

    /// <summary>
    /// The table as told, for one zone (its snapshot), with what the zone's player holds and got back on our round, read now, and the room's
    /// newest lines; the maintenance snapshot while the switch is closed; null before the first telling: the first one brings the zone its turn.
    /// </summary>
    public async Task<Outgoing[]?> TableAsync(LiveGenerationBWatcher watcher, WebSocketMessageType codec, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        if (!Open)
        {
            watcher.Shown(ToldVersion());
            return Encode(codec, _game.Wire.Maintenance());
        }

        if (Volatile.Read(ref _told) is not { } told)
        {
            return null;
        }

        var round = LiveGenerationBNarration.RoundOf(told.View.Table);
        var standing = round is null
            ? null
            : await _database.BoundedAsync(token => _desk.StandingAsync(round.Id, watcher.PlayerId, token), cancellationToken);
        var chat = await _chat.RecentAsync(_game.GameId, cancellationToken);
        var table = LiveGenerationBNarration.TableOf(_game, told.View with { Table = Shown(told.View.Table) }, told.ResultTold, standing, chat, Users(), told.Jackpot, _time.GetUtcNow());
        watcher.Shown(told.Version);
        return Encode(codec, _game.Wire.Table(table));
    }

    /// <summary>
    /// The room's chat: a line it kept, told to every zone watching here, its writer's too — the page shows a line only when it comes back;
    /// a tip's, to its tipper too (the tip's only answer). On the chat's pump: never blocks, never throws.
    /// </summary>
    public void Heard(LivestreamChatLine line)
    {
        try
        {
            // The pages drop a line whose stamp is the last one's (G T099/TXLiveController.ts:996-999; T774/XDLiveController.ts:630-635):
            // two lines in one millisecond both go.
            var stamp = Math.Max(line.At.ToUnixTimeMilliseconds(), _stamp + 1);
            if (LiveGenerationBNarration.ChatLineOf(_game, line, stamp) is not { } shown)
            {
                return;
            }

            _stamp = stamp;
            var encoded = new Encoded([_game.Wire.Chat(shown)]);
            foreach (var watcher in _watchers.Keys)
            {
                watcher.OfferAside(encoded.For(watcher.Codec));
            }
        }
        catch (Exception ex)
        {
            if (_chatFailures.TryWrite(out var heldBack))
            {
                LiveGenerationBLog.ChatNotTold(_logger, ex, _game.Name, heldBack);
            }
        }
    }

    /// <summary>A zone that watches already and asks for the table again over its budget: its next turn is a table, of what was told.</summary>
    public void Refresh(IZoneWatches? zone)
    {
        if (zone?.Watching(Plugin) is LiveGenerationBWatcher watcher)
        {
            watcher.Stale(ToldVersion());
        }
    }

    public void FellBehind() => LiveGenerationBLog.FellBehind(_logger, _game.Name);

    public void TableFailed(Exception exception)
    {
        if (_tableFailures.TryWrite(out var heldBack))
        {
            LiveGenerationBLog.TableFailed(_logger, exception, _game.Name, heldBack);
        }
    }

    public void RetryTable(LiveGenerationBWatcher watcher)
    {
        if (watcher.TryBeginRetry())
        {
            _ = RetryLaterAsync(watcher);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // The switch, read now and every 2 s while the narrator runs; the room's lines, told to the zones here (Heard).
        var switching = _switch.RunAsync(stoppingToken);
        using var listening = _chat.Listen(_game.GameId, this);
        try
        {
            await NarrateUntilAsync(stoppingToken);
        }
        finally
        {
            await switching;
        }
    }

    private async Task NarrateUntilAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            LiveTableView? view = null;
            try
            {
                view = _desk.TableOf(_game.GameId);
                if (view is not null)
                {
                    await NarrateAsync(view, stoppingToken);
                    _viewVersion = view.Version;
                }

                await TellOwedAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Told nothing more this turn: the next one tries again from where this one stood.
                if (_failures.TryWrite(out var heldBack))
                {
                    LiveGenerationBLog.NarrationFailed(_logger, ex, _game.Name, heldBack);
                }
            }

            await WaitForChangeOrTickAsync(view is not null, stoppingToken);
        }
    }

    /// <summary>
    /// The table's next change, or a tick; whichever still waits is ended before the next turn. One left behind stays on the table until it
    /// changes — a table with no feed never does: four more a second, some 10 MB an hour, and the host's stop then cancelled them all in the
    /// square of their number, past Docker's patience (production, 2026-12-26).
    /// </summary>
    private async Task WaitForChangeOrTickAsync(bool tableRead, CancellationToken stop)
    {
        using var turn = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var tick = Task.Delay(Tick, _time, turn.Token);
        var changed = tableRead ? _desk.WaitForChangeAsync(_game.GameId, _viewVersion, turn.Token) : tick;
        await Task.WhenAny(changed, tick);
        await turn.CancelAsync();
        await Task.WhenAll(changed, tick).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    /// <summary>
    /// One look at the table, then the lobby icons: told last, once the table as told is swapped in (<see cref="PublishIfNew"/>, the look's
    /// last step) — their frame is read from it, and a round's start told before would show the last round's dice. A look that failed tells
    /// them at the next.
    /// </summary>
    internal async Task NarrateAsync(LiveTableView view, CancellationToken stop)
    {
        await LookAsync(view, stop);
        if (_lobbyDue)
        {
            _lobbyDue = false;
            foreach (var watch in _lobby.Keys)
            {
                watch.Tell();
            }
        }
    }

    /// <summary>One look at the table: what is due since the last is told, in order.</summary>
    private async Task LookAsync(LiveTableView view, CancellationToken stop)
    {
        var table = view.Table;
        var now = _time.GetUtcNow();
        var closed = !Open;
        if (closed != _closedTold)
        {
            // The switch moved: every zone is told, with the totals, whether the game is now under maintenance.
            _closedTold = closed;
            TellAll(view, [_game.Wire.Totals(LiveGenerationBNarration.GatesOf(_game, Shown(table), NoStakes), Users(), DealerNameOf(view), closed)]);
            TellLobby();
        }

        TellRoomCount(view, closed);
        if (table.Dealer is not { } dealer)
        {
            PublishIfNew(view);
            return;
        }

        var round = LiveGenerationBNarration.RoundOf(table);
        if (dealer.SessionId != _session)
        {
            if (_session == 0)
            {
                // The first Dealer round this host sees: every zone gets a table of it. Under way, nothing of it is told again as news; ours
                // not open yet, its start is told as any round's once ours opens.
                _session = dealer.SessionId;
                _started = dealer.ResultIn || LiveGenerationBNarration.TakesBets(table, now);
                _finished = dealer.ResultIn;
                _sessionSeenAt = _time.GetTimestamp();
                _pool = await _jackpot.PoolAsync(stop) ?? _pool;
                StaleAll(Publish(view));
                TellLobby();
                if (_started)
                {
                    return;
                }
            }
            else
            {
                if (!_finished)
                {
                    // The last round's result was not told — the Dealer moved on first: it goes now, from the results, before the new round.
                    await TellPreviousResultAsync(view, closed, stop);
                }

                _session = dealer.SessionId;
                _started = false;
                _startedBare = false;
                _finished = false;
                _sessionSeenAt = _time.GetTimestamp();
                _resultSeenAt = 0;
                _totalsTold = null;
            }
        }

        var takesBets = LiveGenerationBNarration.TakesBets(table, now);
        if (!dealer.ResultIn && (!_started ? takesBets || _time.GetElapsedTime(_sessionSeenAt) >= StartGrace : _startedBare && takesBets))
        {
            _started = true;
            _startedBare = !takesBets;
            var left = takesBets ? LiveGenerationBNarration.MillisecondsUntil(round!.DealerClosesAt, now) : 0;
            TellAll(view, [_game.Wire.Start(dealer.SessionId, LiveGenerationBNarration.WindowOf(table), left, DealerNameOf(view), closed)]);
            TellLobby();
        }
        else if (dealer.ResultIn)
        {
            _started = true;
            _startedBare = false;
        }

        // While ours takes bets, and once more after its close: the last bets caught up.
        if (_started && !_finished && !dealer.ResultIn && round is { Status: LiveBetRoundStatus.Open or LiveBetRoundStatus.Closed })
        {
            TellTotals(view, closed);
        }

        if (!_finished && dealer.ResultIn)
        {
            _resultSeenAt = _resultSeenAt == 0 ? _time.GetTimestamp() : _resultSeenAt;
            if (round is null or { Status: LiveBetRoundStatus.Settled or LiveBetRoundStatus.Voided } || _time.GetElapsedTime(_resultSeenAt) >= FinishGrace)
            {
                _finished = true;
                await TellFinishAsync(view, dealer.SessionId, dealer.ResultRaw, round, closed, stop);
            }
        }

        // A refund of our newest round, whatever Dealer round is newest: told to its bettors once.
        if (table.Round is { Status: LiveBetRoundStatus.Voided } voided && voided.Id != _refundTold)
        {
            _refundTold = voided.Id;
            await TellRefundAsync(view, voided, stop);
        }

        PublishIfNew(view);
    }

    /// <summary>The result of the round the Dealer left before its result was told: from the table's results, ours if it is still the newest.</summary>
    private async Task TellPreviousResultAsync(LiveTableView view, bool closed, CancellationToken stop)
    {
        _finished = true;
        if (view.Results.FirstOrDefault(result => result.SessionId == _session) is not { } result)
        {
            return;
        }

        var ours = view.Table.Round is { } round && round.SessionId == _session ? round : null;
        await TellFinishAsync(view, _session, result.ResultRaw, ours, closed, stop);
    }

    /// <summary>
    /// END_GAME: the result to every zone, <c>wm</c> 0 — but to each player paid by our settled round, what came back to it, read after the
    /// COMMIT. 🔴 A player's <c>wm</c> goes to that player's zones alone: it says what it bet. A result the rules cannot read is not told: its
    /// round is refunded, and the page would draw nothing from it. With it the jackpot: the pop of our settled round, each player's share to
    /// that player alone, and the pool — as last told while ours is not ended: what a pop left is not told without the pop.
    /// </summary>
    private async Task TellFinishAsync(LiveTableView view, long sessionId, string? resultRaw, LiveBetRoundRecord? ours, bool closed, CancellationToken stop)
    {
        if (_game.ResultOf(resultRaw, sessionId) is not { } result)
        {
            Publish(view);
            TellLobby();
            return;
        }

        var wins = ours is { Status: LiveBetRoundStatus.Settled } settled ? await WinsAsync(settled, stop) : [];
        var popped = ours is { Status: LiveBetRoundStatus.Settled } ? await _jackpot.PoppedAsync(ours.Id, stop) : null;
        if (ours is null or { Status: LiveBetRoundStatus.Settled or LiveBetRoundStatus.Voided })
        {
            _pool = await _jackpot.PoolAsync(stop) ?? _pool;
        }

        var jackpot = new LiveGenerationBJackpot(_pool, popped?.Eid);
        var dealer = DealerNameOf(view);
        var version = Publish(view);
        var plain = new Encoded([_game.Wire.Finish(result, 0, jackpot, dealer, closed)]);
        foreach (var watcher in _watchers.Keys)
        {
            // Not kept: a table told from now on shows the round's result and, to this player alone, the same wm (where the page reads it).
            var won = wins.GetValueOrDefault(watcher.PlayerId);
            var share = popped?.Shares.GetValueOrDefault(watcher.PlayerId) ?? 0;
            watcher.Offer(version, won > 0 || share > 0
                ? Encode(watcher.Codec, _game.Wire.Finish(result, won, jackpot with { Share = share }, dealer, closed))
                : plain.For(watcher.Codec));
        }

        TellLobby();
    }

    /// <summary>What our settled round paid each player watching here; none when a read fails — their wallet is right, the label catches up.</summary>
    private async Task<Dictionary<long, long>> WinsAsync(LiveBetRoundRecord settled, CancellationToken stop)
    {
        try
        {
            var paid = new Dictionary<long, long>();
            foreach (var player in _watchers.Keys.Select(watcher => watcher.PlayerId).Distinct())
            {
                var standing = await _database.BackgroundAsync(token => _desk.StandingAsync(settled.Id, player, token), stop);
                if (standing.Returned is > 0 and var returned)
                {
                    paid[player] = returned;
                }
            }

            return paid;
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            LiveGenerationBLog.WinsUnread(_logger, _game.Name, settled.Id, DatabaseWork.Describe(ex));
            return [];
        }
    }

    /// <summary>cmd 1 to each player watching here who had a stake in the refunded round: the notice, kept through any table. Its gold comes with the lobby's push.</summary>
    private async Task TellRefundAsync(LiveTableView view, LiveBetRoundRecord voided, CancellationToken stop)
    {
        var version = Publish(view);
        try
        {
            var bettors = new HashSet<long>();
            foreach (var player in _watchers.Keys.Select(watcher => watcher.PlayerId).Distinct())
            {
                if ((await _database.BackgroundAsync(token => _desk.StandingAsync(voided.Id, player, token), stop)).Stake > 0)
                {
                    bettors.Add(player);
                }
            }

            var notice = _game.Wire.Refusal(LiveGenerationBWire.Refused, LiveGenerationBWords.Voided(voided.SessionId));
            foreach (var watcher in _watchers.Keys.Where(watcher => bettors.Contains(watcher.PlayerId)))
            {
                watcher.Offer(version, Encode(watcher.Codec, notice), kept: true);
            }
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            LiveGenerationBLog.RefundUnread(_logger, _game.Name, voided.Id, DatabaseWork.Describe(ex));
        }
    }

    /// <summary>The totals when those of our round changed — a bet, or a guest's chip going down —, at most every <see cref="TotalsEvery"/>.</summary>
    private void TellTotals(LiveTableView view, bool closed)
    {
        var totals = LiveGenerationBNarration.GatesOf(_game, Shown(view.Table), NoStakes);
        if ((_totalsTold is { } told && told.SequenceEqual(totals)) || (_totalsToldAt != 0 && _time.GetElapsedTime(_totalsToldAt) < TotalsEvery))
        {
            return;
        }

        _totalsTold = totals;
        _totalsToldAt = _time.GetTimestamp();
        TellAll(view, [_game.Wire.Totals(totals, Users(), DealerNameOf(view), closed)]);
    }

    /// <summary>
    /// The room's count alone, when it changed, at most every <see cref="RoomCountEvery"/>, while the game is open — a page under maintenance
    /// shows none —, for a wire that tells it (Xóc Đĩa Live's 606). Every snapshot and totals carry it as well.
    /// </summary>
    private void TellRoomCount(LiveTableView view, bool closed)
    {
        if (closed || (_usersToldAt != 0 && _time.GetElapsedTime(_usersToldAt) < RoomCountEvery))
        {
            return;
        }

        var users = Users();
        if (users == _usersTold || _game.Wire.RoomCount(users) is not { } frame)
        {
            return;
        }

        _usersTold = users;
        _usersToldAt = _time.GetTimestamp();
        TellAll(view, [frame]);
    }

    /// <summary>The bets nobody knew the fate of: what the database holds, told to their zones as a bet's answer.</summary>
    private async Task TellOwedAsync(CancellationToken stop)
    {
        while (_owed.TryDequeue(out var owed))
        {
            try
            {
                var standing = await _database.BackgroundAsync(token => _desk.StandingAsync(owed.RoundId, owed.Watcher.PlayerId, token), stop);
                var held = LiveGenerationBNarration.HeldOf(_game, standing.Stakes, LastTold is { } told ? Shown(told.View.Table) : null);
                // Kept, at the version told: no table shows it, and a version ahead of what was told would leave the zone's next table waiting.
                owed.Watcher.Offer(ToldVersion(), Encode(owed.Watcher.Codec, _game.Wire.Bet(held)), kept: true);
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                // The zone's next snapshot shows what it holds: never a guess in the meantime.
                LiveGenerationBLog.TruthUnread(_logger, _game.Name, owed.RoundId, DatabaseWork.Describe(ex));
            }
        }
    }

    private static string DealerNameOf(LiveTableView view) => view.Table.Dealer?.DealerName ?? "";

    private void TellAll(LiveTableView view, JsonArray[] frames)
    {
        var version = Publish(view);
        var encoded = new Encoded(frames);
        foreach (var watcher in _watchers.Keys)
        {
            watcher.Offer(version, encoded.For(watcher.Codec));
        }
    }

    /// <summary>Every lobby icon is told where the game now stands, at the end of this look (<see cref="NarrateAsync"/>). The loop's only.</summary>
    private void TellLobby() => _lobbyDue = true;

    /// <summary>Every zone's next turn is a table told at <paramref name="version"/>.</summary>
    private void StaleAll(long version)
    {
        foreach (var watcher in _watchers.Keys)
        {
            watcher.Stale(version);
        }
    }

    private void PublishIfNew(LiveTableView view)
    {
        if (Volatile.Read(ref _told) is not { } told || told.View.Version != view.Version || told.ResultTold != ResultToldOf(view))
        {
            Publish(view);
        }
    }

    /// <summary>
    /// A new version, and the table as it now stands told, swapped together. The first one brings every zone that came before it its table —
    /// they asked when there was none to show (<see cref="TableAsync"/>). The loop's only.
    /// </summary>
    private long Publish(LiveTableView view)
    {
        var version = Interlocked.Increment(ref _version);
        var first = Volatile.Read(ref _told) is null;
        Volatile.Write(ref _told, new Told(version, view, ResultToldOf(view), _pool));
        if (first)
        {
            StaleAll(version);
            TellLobby();
        }

        return version;
    }

    /// <summary>The version of the table as told: what a zone shown a table now has seen.</summary>
    private long ToldVersion() => Volatile.Read(ref _told)?.Version ?? 0;

    /// <summary>Whether the view's newest Dealer round is the one narrated and its result told — never another round's flag.</summary>
    private bool ResultToldOf(LiveTableView view) => _finished && view.Table.Dealer?.SessionId == _session;

    private async Task RetryLaterAsync(LiveGenerationBWatcher watcher)
    {
        try
        {
            await Task.Delay(_jitter.Spread(RetryPause), _time);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        watcher.Retry();
    }

    /// <summary>The table as told: its version, the core's view it told, whether the newest Dealer round's result was told, and the jackpot's pool.</summary>
    internal sealed record Told(long Version, LiveTableView View, bool ResultTold, long Jackpot);

    /// <summary>Frames, encoded once per frame type, for every zone of that type.</summary>
    private sealed class Encoded(JsonArray[] frames)
    {
        private Outgoing[]? _binary;
        private Outgoing[]? _text;

        public Outgoing[] For(WebSocketMessageType codec) => codec == WebSocketMessageType.Binary
            ? _binary ??= Encode(WebSocketMessageType.Binary, frames)
            : _text ??= Encode(WebSocketMessageType.Text, frames);
    }
}

/// <summary>The gen-B Live narrators' log lines, each naming its game.</summary>
internal static partial class LiveGenerationBLog
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}: a zone fell behind and gets a table in place of what waited")]
    public static partial void FellBehind(ILogger logger, string game);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}: the narration failed; the next turn tries again ({HeldBack} more held back)")]
    public static partial void NarrationFailed(ILogger logger, Exception exception, string game, long heldBack);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}: a zone's table could not be read; it is tried again ({HeldBack} more held back)")]
    public static partial void TableFailed(ILogger logger, Exception exception, string game, long heldBack);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}: what round {RoundId} paid could not be read ({Reason}); its result goes without the players' wm")]
    public static partial void WinsUnread(ILogger logger, string game, long roundId, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}: round {RoundId}'s bettors could not be read ({Reason}); its refund is not told")]
    public static partial void RefundUnread(ILogger logger, string game, long roundId, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}: a bet of round {RoundId} whose fate was not known could not be read back ({Reason})")]
    public static partial void TruthUnread(ILogger logger, string game, long roundId, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}'s jackpot is ON — LAB ONLY: grown by every round's stakes, popped only by an operator's ask, shared to the players and the names on the gate, the players' shares paid by the house (docs/THIET-KE-HU.md model A, version 2); public sign-up is closed")]
    public static partial void JackpotOn(ILogger logger, string game);

    [LoggerMessage(Level = LogLevel.Error, Message = "{Game}'s jackpot is OFF although its switch is on: {Why}")]
    public static partial void JackpotRefused(ILogger logger, string game, string why);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}: the jackpot's {What} was not read, the round told without it: {Reason} ({HeldBack} more held back)")]
    public static partial void JackpotUnread(ILogger logger, Exception? exception, string game, string what, string reason, long heldBack);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}: a chat line was not told; the room goes on ({HeldBack} more held back)")]
    public static partial void ChatNotTold(ILogger logger, Exception exception, string game, long heldBack);
}
