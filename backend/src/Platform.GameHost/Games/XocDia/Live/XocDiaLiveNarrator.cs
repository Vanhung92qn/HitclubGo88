using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.XocDia.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live.Chat;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.XocDia.Live;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.XocDia.Live;

/// <summary>
/// Tells the zones watching Xóc Đĩa Live what happens at its table, on EVERY host (docs/THIET-KE-XOC-DIA-LIVE.md §5): it follows the core's
/// table as this host reads it from the database (<see cref="ILiveBetDesk.WaitForChangeAsync"/>, and once a second for what the clock
/// alone moves), asks <see cref="XocDiaLiveStory"/> what to tell, and offers each moment to the watchers of this host's sockets
/// (<see cref="XocDiaLiveWatcher"/>). It never touches money: what a settled round paid, it reads after the core committed it. It listens to
/// the game's chat room too (ILivestreamChat: players' lines and tips of every host, this host's guests' lines) and tells each line to
/// every zone (1958), and at its turn lets the virtual table's guests talk (<see cref="XocDiaLiveBotChatter"/>).
/// </summary>
internal sealed partial class XocDiaLiveNarrator(
    ILiveBetDesk desk,
    XocDiaLiveVirtualTable guests,
    ILivestreamChat chat,
    XocDiaLiveBotChatter chatter,
    LiveJackpotStore jackpots,
    IGameSwitches switches,
    DatabaseWork database,
    RetryJitter jitter,
    TimeProvider time,
    ILogger<XocDiaLiveNarrator> logger) : BackgroundService, IAsyncDisposable, ILivestreamChatListener
{
    /// <summary>The dealer a tip names when the table knew none when it was taken.</summary>
    public const string DealerFallback = "Dealer";

    /// <summary>The longest wait for the table to change: the story's clocks (graces, the betting's pace, a still feed) move each second.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    /// <summary>How often the game's switch is read: its maintenance cover.</summary>
    public static readonly TimeSpan SwitchRead = TimeSpan.FromSeconds(5);

    /// <summary>After a bet whose outcome nobody knows, how long before the player's bets are read again and told.</summary>
    public static readonly TimeSpan RecheckAfter = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);
    private static readonly short GameId = XocDiaLiveRules.LiveGameId;

    private readonly ConcurrentDictionary<XocDiaLiveWatcher, byte> _watchers = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly LogThrottle _failures = new(time, LogWindow);
    private readonly LogThrottle _tableFailures = new(time, LogWindow);
    private readonly LogThrottle _chatFailures = new(time, LogWindow);
    private readonly XocDiaLiveStory _story = new();

    private long _version;
    private int _disposed;
    private Task? _loop;
    private Task? _supervised;
    private IDisposable? _listening;

    // Read by tables on any socket's loop; written by the narration loop.
    private volatile bool _switchOpen;
    private volatile bool _feedStale;
    private bool _toldMaintain;
    private long _switchReadAt;

    /// <summary>Whether the maintenance cover shows: the game closed by its switch, or its feed still (Q8 of 2026-11-13).</summary>
    public bool Maintain => !_switchOpen || _feedStale;

    /// <summary>Work loop of the zone's socket, its 1950: a watcher for the zone from now on, in place of the one it had.</summary>
    public XocDiaLiveWatcher Watch(long playerId, string displayName, IZoneWatches zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var watcher = new XocDiaLiveWatcher(this, zone, playerId, displayName);
        _watchers[watcher] = 0;
        zone.Watch(watcher);
        return watcher;
    }

    /// <summary>A watcher disposed: the zone left, logged out, or watches through another.</summary>
    public void Leave(XocDiaLiveWatcher watcher) => _watchers.TryRemove(watcher, out _);

    /// <summary>
    /// The table as it stands, for one zone (1950): the core's table as last read, the reader's own bets read now. Null before the first
    /// read of the game: the first telling brings the zone its turn.
    /// </summary>
    public async Task<Outgoing[]?> TableAsync(XocDiaLiveWatcher watcher, WebSocketMessageType codec, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        var version = Volatile.Read(ref _version);
        if (desk.TableOf(GameId) is not { } view)
        {
            return null;
        }

        var now = time.GetUtcNow();
        var table = XocDiaLiveStory.TableNow(guests.WithGuests(view, now), now);
        IReadOnlyDictionary<short, long> own = table.RoundId is { } roundId
            ? (await database.BoundedAsync(token => desk.StandingAsync(roundId, watcher.PlayerId, token), cancellationToken)).Stakes
            : new Dictionary<short, long>();
        watcher.Shown(version);
        return Encode(codec,
        [
            XocDiaLiveFrames.Table(new XocDiaLiveTable(
                table.SessionId,
                table.DealerName,
                table.StartTime,
                table.CountdownSeconds,
                table.StopBetSeconds,
                AllGates(table.Totals),
                Held(own),
                table.Players,
                [.. table.HistoryOldestFirst.Select(result => new XocDiaLiveResult(result.SessionId, result.ResultRaw))],
                JackpotAmount: JackpotOf(view),
                Maintain)),
        ]);
    }

    /// <summary>
    /// A bet of this player whose outcome nobody knows (CLAUDE.md rule 10): never told lost or refused — once the writer settled, its standing
    /// on the round is read and told to its zone as it is.
    /// </summary>
    public void Recheck(IZoneWatches? zone, long roundId, long playerId)
    {
        if (zone?.Watching(XocDiaLiveWire.Plugin) is XocDiaLiveWatcher watcher)
        {
            _ = RecheckLaterAsync(watcher, roundId, playerId);
        }
    }

    public void FellBehind(string why) => Log.Behind(logger, why);

    public void TableFailed(Exception exception)
    {
        if (_tableFailures.TryWrite(out var heldBack))
        {
            if (DatabaseWork.IsTransient(exception))
            {
                Log.TableUnavailable(logger, DatabaseWork.Describe(exception), heldBack);
            }
            else
            {
                Log.TableFailed(logger, exception, heldBack);
            }
        }
    }

    /// <summary>A zone's table could not be read: its turn comes again after a pause, once at a time.</summary>
    public void RetryTable(XocDiaLiveWatcher watcher)
    {
        if (watcher.TryBeginRetry())
        {
            _ = RetryLaterAsync(watcher);
        }
    }

    /// <summary>
    /// The chat's pump: a line of the game's room — a player's, a tip, a guest's — told to every zone watching here (1958). It never blocks
    /// nor throws; a zone that falls behind may miss a line (the chat history, 1959, has it).
    /// </summary>
    public void Heard(LivestreamChatLine line)
    {
        try
        {
            if (LineOf(line) is { } shown)
            {
                OfferAll([XocDiaLiveFrames.Chat(shown)]);
            }
        }
        catch (Exception ex)
        {
            if (_chatFailures.TryWrite(out var heldBack))
            {
                Log.ChatLineFailed(logger, ex, heldBack);
            }
        }
    }

    /// <summary>
    /// A line of the room as the page shows it (XDLiveStreamChatController.ts:97-137): a player's or a guest's under its name (CHAT), a tip
    /// as "name đã tip dealer amount" (TIP, its message ""); null for one nothing can show.
    /// </summary>
    internal static XocDiaLiveChatLine? LineOf(LivestreamChatLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (string.IsNullOrWhiteSpace(line.SenderName))
        {
            return null;
        }

        return line.Kind switch
        {
            LivestreamChatKind.Tip => line.TipAmount is > 0 and { } amount
                ? new XocDiaLiveChatLine(XocDiaLiveWire.TipLine, line.SenderName, string.Empty, string.IsNullOrWhiteSpace(line.DealerName) ? DealerFallback : line.DealerName, amount)
                : null,
            _ => string.IsNullOrWhiteSpace(line.Text) ? null : new XocDiaLiveChatLine(XocDiaLiveWire.ChatLine, line.SenderName, line.Text, null, 0),
        };
    }

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        _listening = chat.Listen(GameId, this);
        var stop = _stop.Token;
        _loop = NarrateAsync(stop);
        _supervised = BackgroundLoops.SuperviseAsync("Xoc Dia Live's narrator", stop, _loop);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Nothing: the narrator tells the sockets through the drain, and ends with the host (<see cref="DisposeAsync"/>).</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        _listening?.Dispose();
        await _stop.CancelAsync();
        if (_loop is { } loop)
        {
            await loop.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        _stop.Dispose();
        Dispose();
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => _supervised ?? Task.CompletedTask;

    private async Task NarrateAsync(CancellationToken stop)
    {
        long seen = 0;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                LiveTableView? view;
                try
                {
                    view = await desk.WaitForChangeAsync(GameId, seen, stop).WaitAsync(Tick, time, stop);
                }
                catch (TimeoutException)
                {
                    view = desk.TableOf(GameId);
                }

                await ReadSwitchAsync(stop);
                if (view is not null)
                {
                    seen = view.Version;
                    var now = time.GetUtcNow();
                    foreach (var telling in _story.Next(guests.WithGuests(view, now), now))
                    {
                        await TellAsync(telling, stop);
                    }
                }

                _feedStale = _story.Maintain;
                if (Maintain != _toldMaintain)
                {
                    _toldMaintain = Maintain;
                    OfferAll([XocDiaLiveFrames.Maintenance(_toldMaintain)]);
                }

                Talk(view, time.GetUtcNow());
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Told nothing more this turn: the next one tries again from where the story stands.
                if (_failures.TryWrite(out var heldBack))
                {
                    if (DatabaseWork.IsTransient(ex))
                    {
                        Log.NarrationUnavailable(logger, DatabaseWork.Describe(ex), heldBack);
                    }
                    else
                    {
                        Log.NarrationFailed(logger, ex, heldBack);
                    }
                }

                try
                {
                    await Task.Delay(RetryPause, time, stop);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    private async Task TellAsync(XocDiaLiveTelling telling, CancellationToken stop)
    {
        switch (telling)
        {
            case XocDiaLiveStarted started:
                OfferAll([XocDiaLiveFrames.Started(started.SessionId, started.CountdownSeconds, started.DealerName, started.StartTime, started.JackpotAmount)]);
                break;
            case XocDiaLiveBetting betting:
                OfferAll([XocDiaLiveFrames.Betting(AllGates(betting.Totals), betting.Players)]);
                break;
            case XocDiaLiveFinished finished:
                await TellFinishAsync(finished, stop);
                break;
            case XocDiaLiveRefunded refunded:
                await TellRefundAsync(refunded.Round, stop);
                break;
            case XocDiaLiveMaintenance:
                // Told with the switch's own (NarrateAsync).
                break;
        }
    }

    /// <summary>
    /// A result: every zone is told it; a zone whose player had a bet in our settled round, its own line with what came back and its balance
    /// read after the COMMIT — kept through any table; a refunded round's bettors, their refund. A Sunwin pop the core shared on the round
    /// (§9.1): every zone plays the jackpot (<c>totalBetJackpotAmount</c> &gt; 0), and a zone whose player has a share is told it (<c>Jws</c>).
    /// </summary>
    private async Task TellFinishAsync(XocDiaLiveFinished finished, CancellationToken stop)
    {
        var winning = XocDiaLiveStory.WinningGates(finished.ResultRaw);
        // The story has moved on: a read that fails here must not lose the result for everyone — it is told without money lines then
        // (the wallets are right; the client refreshes its money at the result, XocDiaLiveStreamController.ts:553).
        var standings = finished.Round is { } round ? await StandingsOrNoneAsync(round.Id, stop) : [];
        var golds = await GoldsAsync(standings.Keys, stop);
        var pop = finished.Round is { Status: LiveBetRoundStatus.Settled } ? await PopOrNoneAsync(finished.SessionId, stop) : null;
        var plain = new XocDiaLiveFinish(finished.SessionId, finished.DealerName, finished.StartTime, finished.ResultRaw, winning, null, PlayedJackpot(pop), null);
        var version = Interlocked.Increment(ref _version);
        var encoded = new Encoded([XocDiaLiveFrames.Finished(plain)]);
        foreach (var watcher in _watchers.Keys)
        {
            var share = ShareOf(pop, watcher.PlayerId);
            var ownJackpot = share is { } won ? new XocDiaLiveOwnJackpot(XocDiaLiveFrames.Uid(watcher.PlayerId), won) : null;
            if (finished.Round is { Status: LiveBetRoundStatus.Settled } && standings.TryGetValue(watcher.PlayerId, out var standing)
                && golds.TryGetValue(watcher.PlayerId, out var gold))
            {
                var own = new XocDiaLiveOwnWin(XocDiaLiveFrames.Uid(watcher.PlayerId), standing.Returned ?? 0, gold);
                watcher.Offer(version, Encode(watcher.Codec, [XocDiaLiveFrames.Finished(plain with { Own = own, OwnJackpot = ownJackpot })]), kept: true);
                continue;
            }

            if (ownJackpot is not null)
            {
                // Its balance unread: its share is told all the same (the wallet holds it; the page refreshes its money at the result).
                watcher.Offer(version, Encode(watcher.Codec, [XocDiaLiveFrames.Finished(plain with { OwnJackpot = ownJackpot })]), kept: true);
                continue;
            }

            watcher.Offer(version, encoded.For(watcher.Codec));
            if (finished.Round is { Status: LiveBetRoundStatus.Voided } voided && standings.ContainsKey(watcher.PlayerId)
                && golds.TryGetValue(watcher.PlayerId, out var refunded))
            {
                watcher.Offer(version, Encode(watcher.Codec, [XocDiaLiveFrames.SessionInfo(JackpotOf(desk.TableOf(GameId)), XocDiaLiveWire.Words.RoundRefunded(voided.SessionId), refunded)]), kept: true);
            }
        }

        // Only now that the result frame is told: the guests of a settled round may say how they did.
        if (finished.Round is { Status: LiveBetRoundStatus.Settled } settled && XocDiaLiveRules.TryReadReds(finished.ResultRaw, out var reds)
            && guests.RoundOf(settled) is { } plan)
        {
            chatter.Finished(plan, reds);
        }
    }

    /// <summary>
    /// The guests' turn to talk, while the table is up: the round taking bets, if any, and who stands at the table now. What they say goes to
    /// the room on this host (ILivestreamChat.Tell), and from there to every zone watching here (<see cref="Heard"/>).
    /// </summary>
    private void Talk(LiveTableView? view, DateTimeOffset now)
    {
        if (!chatter.Enabled || Maintain)
        {
            return;
        }

        try
        {
            var round = view?.Table.Round;
            // The road as the page draws it (view.Results, newest first): a guest reads it aloud only when it really runs.
            var cau = view is not null ? XocDiaLiveCau.From(view.Results.Select(result => result.ResultRaw)) : XocDiaLiveCau.None;
            var betting = round is { Status: LiveBetRoundStatus.Open } && (view!.Table.Dealer is not { } dealer || dealer.SessionId == round.SessionId)
                ? guests.RoundOf(round)
                : null;
            // The dealer opening the bowl now, by the name the page shows (1950/1955): the guests speak to it by name.
            var dealerName = view?.Table.Dealer?.DealerName;
            var lines = chatter.Look(betting, betting is null ? TimeSpan.Zero : now - round!.OpensAt, guests.GuestsAt(now), cau, dealerName);
            if (!chatter.Talks(() => !_watchers.IsEmpty))
            {
                // The bot settings say not to talk to nobody, and nobody watches here: what came due is said to nobody — not told, not kept.
                return;
            }

            foreach (var line in lines)
            {
                if (line.TipAmount > 0)
                {
                    // A guest tips the dealer: it renders as a TIP line (1958), and moves no money — TellTip keeps no row and no ledger entry.
                    // The dealer the tip names is this table's (owner 2026-11-17), so the frame shows "<User> đã tip <dealer>", not a fallback.
                    chat.TellTip(GameId, line.DisplayName, line.TipAmount, dealerName);
                }
                else
                {
                    chat.Tell(GameId, line.DisplayName, line.Text);
                }
            }
        }
        catch (Exception ex)
        {
            if (_chatFailures.TryWrite(out var heldBack))
            {
                Log.ChatLineFailed(logger, ex, heldBack);
            }
        }
    }

    /// <summary>
    /// What a pop shared on the table plays on every page (<c>totalBetJackpotAmount</c>): the stakes, players' and guests', on the popped gates when
    /// the core shared it; 0 when the round did not pop, or popped on nobody of ours, or could not be shared (voided, an amount not known…).
    /// </summary>
    internal static long PlayedJackpot(LiveJackpotPop? pop) => pop is { Reason: LiveJackpotReason.Shared, Staked: > 0, Paid: > 0 } ? pop.Staked : 0;

    /// <summary>A player's own share of a pop paid to its wallet; null when it has none.</summary>
    internal static long? ShareOf(LiveJackpotPop? pop, long playerId) =>
        pop is { Reason: LiveJackpotReason.Shared } && pop.Shares.FirstOrDefault(share => share.Wallet && share.PersonId == playerId && share.Won > 0) is { } share
            ? share.Won
            : null;

    /// <summary>The jackpot the newest Dealer round opened with as Sunwin said it; 0 when not said (the page shows 0, nothing made up).</summary>
    internal static long JackpotOf(LiveTableView? view) => view?.Table.Dealer?.JackpotAmount ?? 0;

    /// <summary>A round's pop as the core decided it; none when it has none, or when the read fails (logged): the result goes without the jackpot then.</summary>
    private async Task<LiveJackpotPop?> PopOrNoneAsync(long sessionId, CancellationToken stop)
    {
        try
        {
            return await database.BackgroundAsync(token => jackpots.ReadPopAsync(GameId, sessionId, token), stop);
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            Log.PopUnread(logger, sessionId, DatabaseWork.Describe(ex));
            return null;
        }
    }

    /// <summary>A round of ours refunded with no result to tell: each of its bettors watching here is told so, with its balance.</summary>
    private async Task TellRefundAsync(LiveBetRoundRecord round, CancellationToken stop)
    {
        var standings = await StandingsOrNoneAsync(round.Id, stop);
        var golds = await GoldsAsync(standings.Keys, stop);
        var version = Interlocked.Increment(ref _version);
        foreach (var watcher in _watchers.Keys)
        {
            if (golds.TryGetValue(watcher.PlayerId, out var gold))
            {
                watcher.Offer(version, Encode(watcher.Codec, [XocDiaLiveFrames.SessionInfo(JackpotOf(desk.TableOf(GameId)), XocDiaLiveWire.Words.RoundRefunded(round.SessionId), gold)]), kept: true);
            }
        }
    }

    /// <summary>
    /// The standing in <paramref name="roundId"/> of each player watching here who had a bet in it; none when the reads fail (logged) — the
    /// moment is told without money lines rather than not at all.
    /// </summary>
    private async Task<Dictionary<long, LivePlayerStanding>> StandingsOrNoneAsync(long roundId, CancellationToken stop)
    {
        var standings = new Dictionary<long, LivePlayerStanding>();
        try
        {
            foreach (var player in _watchers.Keys.Select(watcher => watcher.PlayerId).Distinct())
            {
                var standing = await database.BackgroundAsync(token => desk.StandingAsync(roundId, player, token), stop);
                if (standing.Stake > 0)
                {
                    standings[player] = standing;
                }
            }
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            Log.StandingsUnread(logger, roundId, DatabaseWork.Describe(ex));
            return [];
        }

        return standings;
    }

    /// <summary>
    /// The balances of these players, read after their money moved. A read that fails leaves them their result without a balance line: their
    /// wallet is right, and the client refreshes its money at the result and at the next round (XocDiaLiveStreamController.ts:526, 553).
    /// </summary>
    private async Task<Dictionary<long, long>> GoldsAsync(IEnumerable<long> players, CancellationToken stop)
    {
        var watching = players.ToList();
        if (watching.Count == 0)
        {
            return [];
        }

        try
        {
            return (await database.BackgroundBalancesAsync(watching, stop)).ToDictionary(balance => balance.PlayerId, balance => balance.Gold);
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            Log.BalancesUnread(logger, DatabaseWork.Describe(ex));
            return [];
        }
    }

    private async Task ReadSwitchAsync(CancellationToken stop)
    {
        if (_switchReadAt != 0 && time.GetElapsedTime(_switchReadAt) < SwitchRead)
        {
            return;
        }

        try
        {
            _switchOpen = await database.BackgroundAsync(token => switches.ReadAsync(GameId, token), stop) is { Open: true };
            _switchReadAt = time.GetTimestamp();
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            // The last value stands; the first read failing leaves the cover on (the switch starts unknown, closed).
            Log.SwitchUnread(logger, DatabaseWork.Describe(ex));
        }
    }

    private async Task RecheckLaterAsync(XocDiaLiveWatcher watcher, long roundId, long playerId)
    {
        try
        {
            await Task.Delay(RecheckAfter, time, _stop.Token);
            var standing = await database.BackgroundAsync(token => desk.StandingAsync(roundId, playerId, token), _stop.Token);
            var gold = (await database.BackgroundBalancesAsync([playerId], _stop.Token)).Single().Gold;
            watcher.Offer(Interlocked.Increment(ref _version), Encode(watcher.Codec, [XocDiaLiveFrames.OwnBets(AllGates(standing.Stakes), gold)]), kept: true);
        }
        catch (Exception ex) when (!_stop.IsCancellationRequested)
        {
            // The table at the next 1950 says what stands; nothing is guessed.
            Log.RecheckFailed(logger, DatabaseWork.Describe(ex));
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Every gate, by wire name, with what <paramref name="totals"/> holds on it (0 where none): the client assigns each button.</summary>
    internal static IReadOnlyList<XocDiaLiveGateAmount> AllGates(IReadOnlyDictionary<short, long> totals) =>
        [.. XocDiaLiveGates.All.Select(gate => new XocDiaLiveGateAmount(XocDiaLiveGates.WireName(gate), totals.GetValueOrDefault((short)gate)))];

    /// <summary>The gates the player holds money on, by wire name (upstream sends <c>b</c> empty when nothing is held).</summary>
    internal static IReadOnlyList<XocDiaLiveGateAmount> Held(IReadOnlyDictionary<short, long> stakes) =>
        [.. XocDiaLiveGates.All.Where(gate => stakes.GetValueOrDefault((short)gate) > 0)
            .Select(gate => new XocDiaLiveGateAmount(XocDiaLiveGates.WireName(gate), stakes[(short)gate]))];

    private void OfferAll(JsonArray[] frames)
    {
        var version = Interlocked.Increment(ref _version);
        var encoded = new Encoded(frames);
        foreach (var watcher in _watchers.Keys)
        {
            watcher.Offer(version, encoded.For(watcher.Codec));
        }
    }

    private async Task RetryLaterAsync(XocDiaLiveWatcher watcher)
    {
        try
        {
            await Task.Delay(jitter.Spread(RetryPause), time, _stop.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        watcher.Retry();
    }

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
        [LoggerMessage(Level = LogLevel.Warning, Message = "Xoc Dia Live's narration could not read the database: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void NarrationUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Xoc Dia Live's narration failed; {HeldBack} more such failures since the last line")]
        public static partial void NarrationFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Xoc Dia Live: a table could not be read: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void TableUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Xoc Dia Live: a table failed; {HeldBack} more such failures since the last line")]
        public static partial void TableFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Xoc Dia Live: balances unread after a round ({Reason}); its lines go without them")]
        public static partial void BalancesUnread(ILogger logger, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Xoc Dia Live: the standings of round {RoundId} unread ({Reason}); its result goes without money lines")]
        public static partial void StandingsUnread(ILogger logger, long roundId, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Xoc Dia Live: the game's switch could not be read ({Reason}); its last value stands")]
        public static partial void SwitchUnread(ILogger logger, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Xoc Dia Live: a bet of unknown outcome could not be read again ({Reason}); the next table tells it")]
        public static partial void RecheckFailed(ILogger logger, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Xoc Dia Live: the jackpot pop of round {SessionId} unread ({Reason}); its result goes without the jackpot")]
        public static partial void PopUnread(ILogger logger, long sessionId, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Xoc Dia Live: a chat line could not be told; {HeldBack} more such failures since the last line")]
        public static partial void ChatLineFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Xoc Dia Live: a zone fell behind ({Why}): its next turn is a table")]
        public static partial void Behind(ILogger logger, string why);
    }
}
