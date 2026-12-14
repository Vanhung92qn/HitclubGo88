using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.TaiXiu.LiveBigSmall;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live.Chat;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Protocol.TaiXiu.LiveBigSmall;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.TaiXiu.LiveBigSmall;

/// <summary>
/// Tells the zones watching Tài Xỉu Live's gen-B version (gid 2305) what happens at its table, on a host of the gen-B wire
/// (docs/cong/go88/HOP-DONG-LIVE.md §2.2): it follows the table as this host's core reads it (<see cref="ILiveBetDesk.WaitForChangeAsync"/>)
/// and offers each moment to the watchers of this host's sockets (<see cref="TaiXiuLiveBigSmallWatcher"/>) — a new round (15005), the
/// totals (15007), the dice (15006, <c>wm</c> each player's own, read after the COMMIT that paid it), a refund (cmd 1 to its bettors) — and
/// the room's chat (15008). Tài Xỉu Live's narrator on Sunwin, for this wire: no guests, no jackpot (step L5), no tips, no room count.
/// </summary>
/// <remarks>
/// <para>
/// 🔴 Registered only where the gen-B wire is served (<see cref="TaiXiuLiveBigSmallHosting"/>, from the dialect's services), never through
/// <see cref="Platform.GameHost.Games.Live.LiveGameCatalog"/> as an <c>IDualGame</c> — unlike what HUONG-DAN-VIET-GAME-LIVE.md §2.2 says of a live game: the Dual
/// gateway is Sunwin's table of zone requests alone (ZoneCommands.ForSunwin), so a Dual game would be served to Sunwin's pages and never to
/// these. The lead of the portals' decision, 2026-12-14: a later lane must not "fix" it back.
/// </para>
/// <para>
/// The game's switch, as this host last read it (<see cref="GameSwitchCache"/>, every 2 s): closed — or never read — the frames say
/// <c>errC</c> 10005 and the table is the maintenance snapshot; a bet is refused at its command (the only gate of the switch on a bet: the
/// core's batch does not read it, its round driver only opens no new round). A read that fails after an open one keeps the last answer, as
/// every table of the host does. Each change of it is told to every zone with the totals (15007), the frame the page ends or starts its
/// maintenance on.
/// </para>
/// <para>
/// What a 15000 shows is what was TOLD (<see cref="Told"/>: a version and the table it told, swapped whole): a moment told at version V and a
/// table shown at V never both reach a zone. A round's result is told once ours on it has ended (settled or refunded), or
/// <see cref="FinishGrace"/> after the Dealer's, whichever is first.
/// </para>
/// </remarks>
internal sealed partial class TaiXiuLiveBigSmallNarrator : BackgroundService, ILivestreamChatListener
{
    /// <summary>The game id.</summary>
    internal const short GameId = TaiXiuLiveBigSmallRules.Gid;

    /// <summary>The longest the narrator sleeps when the table does not change: what is due by the clock (a start, a result) is told by then.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);

    /// <summary>How long a new Dealer round waits for ours before its start is told without it (ours opened late, or the switch is closed).</summary>
    public static readonly TimeSpan StartGrace = TimeSpan.FromSeconds(3);

    /// <summary>How long a Dealer's result waits for ours to end before it is told without our money.</summary>
    public static readonly TimeSpan FinishGrace = TimeSpan.FromSeconds(10);

    /// <summary>How often the totals may be told again while bets come.</summary>
    public static readonly TimeSpan TotalsEvery = TimeSpan.FromMilliseconds(500);

    private static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);
    private static readonly IReadOnlyDictionary<short, long> NoStakes = new Dictionary<short, long>();

    private readonly ILiveBetDesk _desk;
    private readonly DatabaseWork _database;
    private readonly RetryJitter _jitter;
    private readonly TimeProvider _time;
    private readonly ILivestreamChat _chat;
    private readonly GameSwitchCache _switch;
    private readonly ILogger<TaiXiuLiveBigSmallNarrator> _logger;
    private readonly ConcurrentDictionary<TaiXiuLiveBigSmallWatcher, byte> _watchers = new();
    private readonly ConcurrentQueue<(TaiXiuLiveBigSmallWatcher Watcher, long RoundId)> _owed = new();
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
    private IReadOnlyList<TaiXiuLiveBigSmallGate>? _totalsTold;
    private bool _closedTold;

    public TaiXiuLiveBigSmallNarrator(
        ILiveBetDesk desk,
        DatabaseWork database,
        RetryJitter jitter,
        TimeProvider time,
        ILivestreamChat chat,
        IGameSwitches switches,
        ILogger<TaiXiuLiveBigSmallNarrator> logger)
    {
        _desk = desk;
        _database = database;
        _jitter = jitter;
        _time = time;
        _chat = chat;
        _logger = logger;
        _switch = new GameSwitchCache(switches, [GameId], time, logger);
        _failures = new LogThrottle(time, LogWindow);
        _tableFailures = new LogThrottle(time, LogWindow);
        _chatFailures = new LogThrottle(time, LogWindow);
    }

    /// <summary>Whether the game's switch is open as this host last read it: never read, it is closed.</summary>
    public bool Open => _switch.IsOpen(GameId);

    /// <summary>The table as last told, or null before the first telling.</summary>
    public Told? LastTold => Volatile.Read(ref _told);

    /// <summary>Work loop: a watcher for the zone from now on, in place of the one it had.</summary>
    public TaiXiuLiveBigSmallWatcher Watch(long playerId, string displayName, IZoneWatches zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var watcher = new TaiXiuLiveBigSmallWatcher(this, zone, playerId, displayName);
        _watchers[watcher] = 0;
        zone.Watch(watcher);
        return watcher;
    }

    /// <summary>Work loop: the zone's watcher, made now if it has none.</summary>
    public TaiXiuLiveBigSmallWatcher WatcherOf(long playerId, string displayName, IZoneWatches zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return zone.Watching(TaiXiuLiveBigSmallWire.Plugin) as TaiXiuLiveBigSmallWatcher ?? Watch(playerId, displayName, zone);
    }

    /// <summary>A watcher disposed: the zone left, logged out, or watches through another.</summary>
    public void Leave(TaiXiuLiveBigSmallWatcher watcher) => _watchers.TryRemove(watcher, out _);

    /// <summary>
    /// A bet of this zone whose outcome nobody knows (the core's <c>MayBeTaken</c>): at the narrator's next turn, what the database holds of
    /// the player on that round goes to the zone as a 15002 — the truth, never a guess, never a resend. Its gold comes with the lobby's push.
    /// </summary>
    public void Owe(IZoneWatches? zone, long roundId)
    {
        if (zone?.Watching(TaiXiuLiveBigSmallWire.Plugin) is TaiXiuLiveBigSmallWatcher watcher)
        {
            _owed.Enqueue((watcher, roundId));
        }
    }

    /// <summary>
    /// The table as told, for one zone (15000), with what the zone's player holds and got back on our round, read now, and the room's newest
    /// lines; the maintenance snapshot while the switch is closed; null before the first telling: the first one brings the zone its turn.
    /// </summary>
    public async Task<Outgoing[]?> TableAsync(TaiXiuLiveBigSmallWatcher watcher, WebSocketMessageType codec, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        if (!Open)
        {
            watcher.Shown(ToldVersion());
            return Encode(codec, TaiXiuLiveBigSmallFrames.Maintenance());
        }

        if (Volatile.Read(ref _told) is not { } told)
        {
            return null;
        }

        var round = TaiXiuLiveBigSmallNarration.RoundOf(told.View.Table);
        var standing = round is null
            ? null
            : await _database.BoundedAsync(token => _desk.StandingAsync(round.Id, watcher.PlayerId, token), cancellationToken);
        var chat = await _chat.RecentAsync(GameId, cancellationToken);
        var table = TaiXiuLiveBigSmallNarration.TableOf(told.View, told.ResultTold, standing, chat, _time.GetUtcNow());
        watcher.Shown(told.Version);
        return Encode(codec, TaiXiuLiveBigSmallFrames.Table(table));
    }

    /// <summary>
    /// The room's chat: a line it kept, told to every zone watching here, its writer's too — the page shows a line only when it comes back.
    /// On the chat's pump: never blocks, never throws.
    /// </summary>
    public void Heard(LivestreamChatLine line)
    {
        try
        {
            // The page drops a line whose stamp is the last one's (G T099/TXLiveController.ts:996-999): two lines in one millisecond both go.
            var stamp = Math.Max(line.At.ToUnixTimeMilliseconds(), _stamp + 1);
            _stamp = stamp;
            var encoded = new Encoded([TaiXiuLiveBigSmallFrames.Chat(TaiXiuLiveBigSmallNarration.ChatLineOf(line, stamp))]);
            foreach (var watcher in _watchers.Keys)
            {
                watcher.OfferAside(encoded.For(watcher.Codec));
            }
        }
        catch (Exception ex)
        {
            if (_chatFailures.TryWrite(out var heldBack))
            {
                Log.ChatNotTold(_logger, ex, heldBack);
            }
        }
    }

    /// <summary>A zone that watches already and asks for the table again over its budget: its next turn is a table, of what was told.</summary>
    public void Refresh(IZoneWatches? zone)
    {
        if (zone?.Watching(TaiXiuLiveBigSmallWire.Plugin) is TaiXiuLiveBigSmallWatcher watcher)
        {
            watcher.Stale(ToldVersion());
        }
    }

    public void FellBehind() => Log.FellBehind(_logger);

    public void TableFailed(Exception exception)
    {
        if (_tableFailures.TryWrite(out var heldBack))
        {
            Log.TableFailed(_logger, exception, heldBack);
        }
    }

    /// <summary>A zone's table could not be read: its turn comes again after a pause, once at a time.</summary>
    public void RetryTable(TaiXiuLiveBigSmallWatcher watcher)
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
        using var listening = _chat.Listen(GameId, this);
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
                view = _desk.TableOf(GameId);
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
                    Log.NarrationFailed(_logger, ex, heldBack);
                }
            }

            try
            {
                var tick = Task.Delay(Tick, _time, stoppingToken);
                await (view is null ? tick : Task.WhenAny(_desk.WaitForChangeAsync(GameId, _viewVersion, stoppingToken), tick));
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>One look at the table: what is due since the last is told, in order.</summary>
    internal async Task NarrateAsync(LiveTableView view, CancellationToken stop)
    {
        var table = view.Table;
        var now = _time.GetUtcNow();
        var closed = !Open;
        if (closed != _closedTold)
        {
            // The switch moved: every zone is told, with the totals, whether the game is now under maintenance.
            _closedTold = closed;
            TellAll(view, [TaiXiuLiveBigSmallFrames.Totals(TaiXiuLiveBigSmallNarration.GatesOf(table, NoStakes), DealerNameOf(view), closed)]);
        }

        if (table.Dealer is not { } dealer)
        {
            PublishIfNew(view);
            return;
        }

        var round = TaiXiuLiveBigSmallNarration.RoundOf(table);
        if (dealer.SessionId != _session)
        {
            if (_session == 0)
            {
                // The first Dealer round this host sees: every zone gets a table of it. Under way, nothing of it is told again as news; ours
                // not open yet, its start is told as any round's once ours opens.
                _session = dealer.SessionId;
                _started = dealer.ResultIn || TaiXiuLiveBigSmallNarration.TakesBets(table, now);
                _finished = dealer.ResultIn;
                _sessionSeenAt = _time.GetTimestamp();
                StaleAll(Publish(view));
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

        var takesBets = TaiXiuLiveBigSmallNarration.TakesBets(table, now);
        if (!dealer.ResultIn && (!_started ? takesBets || _time.GetElapsedTime(_sessionSeenAt) >= StartGrace : _startedBare && takesBets))
        {
            _started = true;
            _startedBare = !takesBets;
            var left = takesBets ? TaiXiuLiveBigSmallNarration.MillisecondsUntil(round!.DealerClosesAt, now) : 0;
            TellAll(view, [TaiXiuLiveBigSmallFrames.Start(dealer.SessionId, TaiXiuLiveBigSmallNarration.WindowOf(table), left, DealerNameOf(view), closed)]);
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
    /// 15006: the dice to every zone, <c>wm</c> 0 — but to each player paid by our settled round, what came back to it, read after the COMMIT.
    /// 🔴 A player's <c>wm</c> goes to that player's zones alone: it says what it bet. A result the rules cannot read is not told: its round is
    /// refunded, and the page would draw no dice from it.
    /// </summary>
    private async Task TellFinishAsync(LiveTableView view, long sessionId, string? resultRaw, LiveBetRoundRecord? ours, bool closed, CancellationToken stop)
    {
        if (TaiXiuLiveBigSmallNarration.DiceOf(resultRaw, sessionId) is not { } dice)
        {
            Publish(view);
            return;
        }

        var wins = ours is { Status: LiveBetRoundStatus.Settled } settled ? await WinsAsync(settled, stop) : [];
        var dealer = DealerNameOf(view);
        var version = Publish(view);
        var plain = new Encoded([TaiXiuLiveBigSmallFrames.Finish(dice, 0, dealer, closed)]);
        foreach (var watcher in _watchers.Keys)
        {
            // Not kept: a table told from now on shows the round's dice and, to this player alone, the same wm (15000's).
            watcher.Offer(version, wins.TryGetValue(watcher.PlayerId, out var won)
                ? Encode(watcher.Codec, TaiXiuLiveBigSmallFrames.Finish(dice, won, dealer, closed))
                : plain.For(watcher.Codec));
        }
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
            Log.WinsUnread(_logger, settled.Id, DatabaseWork.Describe(ex));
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

            var notice = TaiXiuLiveBigSmallFrames.Error(TaiXiuLiveBigSmallWire.Refused, TaiXiuLiveBigSmallWords.Voided(voided.SessionId));
            foreach (var watcher in _watchers.Keys.Where(watcher => bettors.Contains(watcher.PlayerId)))
            {
                watcher.Offer(version, Encode(watcher.Codec, notice), kept: true);
            }
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            Log.RefundUnread(_logger, voided.Id, DatabaseWork.Describe(ex));
        }
    }

    /// <summary>15007 when the totals of our round changed, at most every <see cref="TotalsEvery"/>.</summary>
    private void TellTotals(LiveTableView view, bool closed)
    {
        var totals = TaiXiuLiveBigSmallNarration.GatesOf(view.Table, NoStakes);
        if ((_totalsTold is { } told && told.SequenceEqual(totals)) || (_totalsToldAt != 0 && _time.GetElapsedTime(_totalsToldAt) < TotalsEvery))
        {
            return;
        }

        _totalsTold = totals;
        _totalsToldAt = _time.GetTimestamp();
        TellAll(view, [TaiXiuLiveBigSmallFrames.Totals(totals, DealerNameOf(view), closed)]);
    }

    /// <summary>The bets nobody knew the fate of: what the database holds, told to their zones as a 15002.</summary>
    private async Task TellOwedAsync(CancellationToken stop)
    {
        while (_owed.TryDequeue(out var owed))
        {
            try
            {
                var standing = await _database.BackgroundAsync(token => _desk.StandingAsync(owed.RoundId, owed.Watcher.PlayerId, token), stop);
                var held = TaiXiuLiveBigSmallNarration.HeldOf(standing.Stakes, LastTold?.View.Table);
                // Kept, at the version told: no table shows it, and a version ahead of what was told would leave the zone's next table waiting.
                owed.Watcher.Offer(ToldVersion(), Encode(owed.Watcher.Codec, TaiXiuLiveBigSmallFrames.Bet(held)), kept: true);
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                // The next 15000 of the zone shows what it holds: never a guess in the meantime.
                Log.TruthUnread(_logger, owed.RoundId, DatabaseWork.Describe(ex));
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
        Volatile.Write(ref _told, new Told(version, view, ResultToldOf(view)));
        if (first)
        {
            StaleAll(version);
        }

        return version;
    }

    /// <summary>The version of the table as told: what a zone shown a table now has seen.</summary>
    private long ToldVersion() => Volatile.Read(ref _told)?.Version ?? 0;

    /// <summary>Whether the view's newest Dealer round is the one narrated and its result told — never another round's flag.</summary>
    private bool ResultToldOf(LiveTableView view) => _finished && view.Table.Dealer?.SessionId == _session;

    private async Task RetryLaterAsync(TaiXiuLiveBigSmallWatcher watcher)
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

    /// <summary>The table as told: its version, the core's view it told, and whether the newest Dealer round's result was told.</summary>
    internal sealed record Told(long Version, LiveTableView View, bool ResultTold);

    /// <summary>Frames, encoded once per frame type, for every zone of that type.</summary>
    private sealed class Encoded(JsonArray[] frames)
    {
        private Outgoing[]? _binary;
        private Outgoing[]? _text;

        public Outgoing[] For(WebSocketMessageType codec) => codec == WebSocketMessageType.Binary
            ? _binary ??= Encode(WebSocketMessageType.Binary, frames)
            : _text ??= Encode(WebSocketMessageType.Text, frames);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Tai Xiu Live gen-B: a zone fell behind and gets a table in place of what waited")]
        public static partial void FellBehind(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tai Xiu Live gen-B: the narration failed; the next turn tries again ({HeldBack} more held back)")]
        public static partial void NarrationFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tai Xiu Live gen-B: a zone's table could not be read; it is tried again ({HeldBack} more held back)")]
        public static partial void TableFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tai Xiu Live gen-B: what round {RoundId} paid could not be read ({Reason}); its result goes without the players' wm")]
        public static partial void WinsUnread(ILogger logger, long roundId, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tai Xiu Live gen-B: round {RoundId}'s bettors could not be read ({Reason}); its refund is not told")]
        public static partial void RefundUnread(ILogger logger, long roundId, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tai Xiu Live gen-B: a bet of round {RoundId} whose fate was not known could not be read back ({Reason})")]
        public static partial void TruthUnread(ILogger logger, long roundId, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tai Xiu Live gen-B: a chat line was not told; the room goes on ({HeldBack} more held back)")]
        public static partial void ChatNotTold(ILogger logger, Exception exception, long heldBack);
    }
}
