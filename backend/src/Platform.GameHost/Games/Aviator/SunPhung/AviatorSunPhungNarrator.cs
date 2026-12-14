using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.Aviator;
using Games.Aviator.SunPhung;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.Aviator.SunPhung;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.Aviator.SunPhung;

/// <summary>
/// Tells the zones watching Aviator what happens to its rounds, on EVERY host (docs/HOP-DONG-DUAL.md L4, docs/THIET-KE-AVIATOR.md §8.2): it
/// follows the round as this host reads it from the database, never another host, and offers each moment to the watchers of this host's
/// sockets (<see cref="AviatorSunPhungWatcher"/>).
/// </summary>
/// <remarks>
/// <para>🔴 It knows no crash point of a live round: it reads <see cref="AviatorRoundView"/>, whose statement leaves it out until the round has
/// crashed in the database, and the sky it tells comes from a seed that takes no crash point (<see cref="SunPhungFlightScript"/>). So nothing told
/// before the crash can say where it is: the crash frame goes after the COMMIT (§8.3).</para>
/// <para>The client draws the rate by itself; frame 914 is one moment of the sky, about one every 1 to 2.5 s, never a tick. What keeps a hand's
/// cash-out from waiting behind what is told: everything told to a zone goes in one queued turn of its socket's work loop.</para>
/// </remarks>
internal sealed partial class AviatorSunPhungNarrator(
    [FromKeyedServices(AviatorSunPhungGame.GameId)] IAviatorRoundStore store,
    [FromKeyedServices(AviatorSunPhungGame.GameId)] AviatorHistoryStore history,
    [FromKeyedServices(AviatorSunPhungGame.GameId)] AviatorOptions options,
    AviatorSunPhungCrowd crowd,
    AviatorSunPhungVirtualTable guests,
    AviatorSunPhungBotChatter chatter,
    AviatorSunPhungJackpot jackpot,
    DatabaseWork database,
    BalanceReader balances,
    RetryJitter jitter,
    TimeProvider time,
    [FromKeyedServices(AviatorSunPhungGame.GameId)] AviatorMetrics metrics,
    ILogger<AviatorSunPhungNarrator> logger,
    BotChatTails tails,
    IBotKnobs knobs) : BackgroundService, IAsyncDisposable
{
    /// <summary>The bird's frames are told within this of the sky's own time: the client's rate starts with the first of them.</summary>
    public static readonly TimeSpan FlightLook = TimeSpan.FromMilliseconds(50);

    /// <summary>On the ground the round moves by whole seconds.</summary>
    public static readonly TimeSpan GroundLook = TimeSpan.FromMilliseconds(250);

    /// <summary>How often new bets and cash-outs are read while the round is live.</summary>
    public static readonly TimeSpan BetsTold = TimeSpan.FromMilliseconds(200);

    /// <summary>How often the room's count may be told again when it changes.</summary>
    public static readonly TimeSpan RoomTold = TimeSpan.FromSeconds(1);

    /// <summary>The chat lines kept for FETCH_CHAT_HISTORY: the client keeps 100, shows fewer.</summary>
    public const int ChatKept = 50;

    /// <summary>The lines of a table's list: the client keeps 50 (AviatorUserBetPanel.ts <c>_maxUserPanel</c>).</summary>
    public const int LinesShown = 50;

    /// <summary>A look's bubbles of guests leaving: a popular target must not fill the screen. The list still shows them all.</summary>
    public const int GuestBubbles = 2;

    private static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);

    private readonly ConcurrentDictionary<AviatorSunPhungWatcher, byte> _watchers = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly LogThrottle _failures = new(time, LogWindow);
    private readonly LogThrottle _tableFailures = new(time, LogWindow);
    private readonly LogThrottle _rosterFailures = new(time, LogWindow);

    // The room's last lines, kept for the chat history and across a deploy: as many as a joiner may ever be given.
    private readonly KeptChat<AviatorSunPhungChatLine> _chat = new(tails, time, AviatorSunPhungGame.GameId, "", Math.Max(ChatKept, BotChatTails.Keep), ChatBody, ReadChatBody);

    // What tables read: swapped whole.
    private Told? _told;
    private long _version;
    private int _disposed;
    private Task? _loop;
    private Task? _supervised;

    // The jackpot's meter as last told, −1 before the first: what a table joining gets, never a fresh read — a fresh read in the flight of a
    // round that pops would show the pool back at its seed before the round's end says why.
    private long _toldPot = -1;

    // The narration loop's own.
    private long _roundId;
    private SunPhungFlightScript? _script;
    private bool _scriptPops;
    private IReadOnlyList<AviatorBetRow> _lastBets = [];
    private long _toldUpToMs;
    private Stage _stage;
    private long _betsReadAt;
    private long _roomToldAt;
    private long _roomTold;
    private long? _rosterReadAt;
    private readonly Dictionary<long, AviatorBetRow> _known = [];

    /// <summary>The narrator's monotonic clock: the deadlines of the moments it offers.</summary>
    public long Timestamp => time.GetTimestamp();

    /// <summary>
    /// The lines this host told the table, oldest first: the last <see cref="ChatKept"/>, or as many as the bot settings give a joiner
    /// (docs/THIET-KE-QUAN-LY-BOT.md §7.2).
    /// </summary>
    public IReadOnlyList<AviatorSunPhungChatLine> ChatLines => _chat.Last(knobs.Now(AviatorSunPhungGame.GameId)?.HistoryLines ?? ChatKept);

    /// <summary>How many are at the table on this host: its different players, and the virtual table's guests.</summary>
    public long InRoom => _watchers.Keys.Select(watcher => watcher.PlayerId).Distinct().LongCount() + guests.InRoom;

    /// <summary>A page of who is at the table on this host (frame 1106): the players first, each with its gold read, then the guests with the money the table gives them.</summary>
    public async Task<IReadOnlyList<AviatorSunPhungRoomLine>> RoomPageAsync(int skip, int limit, CancellationToken cancellationToken)
    {
        var players = _watchers.Keys
            .Select(watcher => (watcher.PlayerId, watcher.DisplayName))
            .Distinct()
            .OrderBy(player => player.PlayerId)
            .ToList();
        var page = players.Skip(skip).Take(limit).ToList();
        var golds = await Task.WhenAll(page.Select(player => balances.AskAsync(player.PlayerId, cancellationToken)));
        return
        [
            .. page.Select((player, index) => new AviatorSunPhungRoomLine(
                player.DisplayName, player.PlayerId.ToString(CultureInfo.InvariantCulture), golds[index].Gold, Avatars.UrlFor(player.PlayerId), 0)),
            .. guests.Guests.Skip(Math.Max(0, skip - players.Count)).Take(limit - page.Count).Select(guest => new AviatorSunPhungRoomLine(
                guest.DisplayName, guest.PlayerId.ToString(CultureInfo.InvariantCulture), guest.Money, Avatars.UrlFor(guest.PlayerId), 0)),
        ];
    }

    /// <summary>Work loop of the zone's socket, its 1950: a watcher for the zone from now on, in place of the one it had.</summary>
    public AviatorSunPhungWatcher Watch(long playerId, string displayName, IZoneWatches zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var watcher = new AviatorSunPhungWatcher(this, zone, playerId, displayName);
        _watchers[watcher] = 0;
        zone.Watch(watcher);
        return watcher;
    }

    /// <summary>A watcher disposed: the zone left, logged out, or watches through another.</summary>
    public void Leave(AviatorSunPhungWatcher watcher) => _watchers.TryRemove(watcher, out _);

    /// <summary>
    /// The table as it stands, for one zone: frame 202 with the reader's own open bets read from the database, then its own numbers (frame
    /// 100), one read of the balance. Null before the first round: the first telling brings the zone its turn.
    /// </summary>
    public async Task<Outgoing[]?> TableAsync(AviatorSunPhungWatcher watcher, WebSocketMessageType codec, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        var version = Volatile.Read(ref _version);
        if (Volatile.Read(ref _told) is not { Round: { } round } told)
        {
            return null;
        }

        var clock = round.Clock + time.GetElapsedTime(told.ReadAt);
        var own = await database.BoundedAsync(token => store.ReadRoundBetsAsync(round.Id, token), cancellationToken);
        var open = round.Status is AviatorRoundStatus.Open or AviatorRoundStatus.Closed
            ? own.Where(bet => bet.PlayerId == watcher.PlayerId && bet.Status == AviatorBetStatus.Open).Select(bet => new AviatorSunPhungOpenStake(bet.Panel, bet.Stake)).ToList()
            : [];
        var gold = await balances.AskAsync(watcher.PlayerId, cancellationToken);

        var (phase, remaining, flown) = PhaseOf(round, clock);
        var script = SunPhungFlightScript.Of(round.ScriptSeed, round.Jackpot);
        var flownMs = flown is { } seconds ? (long)(seconds * 1000) : 0;
        var lines = Lines(own);
        lines.AddRange(guests.Lines(LinesShown - lines.Count));
        var table = new AviatorSunPhungTable(
            phase,
            round.Gn,
            remaining,
            flown,
            options.Version.Curve.AtMs(flownMs),
            flown is null ? SunPhungFlightScript.FirstLane : script.LaneAt(flownMs),
            flown is null ? 0 : script.FeathersBy(flownMs),
            told.Results,
            lines,
            Totals(own),
            InRoom,
            open);
        watcher.Shown(version);
        var pot = Volatile.Read(ref _toldPot);
        return Encode(
            codec,
            jackpot.On && pot >= 0
                ?
                [
                    AviatorSunPhungFrames.Table(table, AviatorSunPhungGame.PaceOf(options)),
                    AviatorSunPhungFrames.UserInfo(watcher.PlayerId, watcher.DisplayName, gold.Gold, gold.Safe, Avatars.UrlFor(watcher.PlayerId)),
                    AviatorSunPhungFrames.JackpotMeter(pot),
                ]
                :
                [
                    AviatorSunPhungFrames.Table(table, AviatorSunPhungGame.PaceOf(options)),
                    AviatorSunPhungFrames.UserInfo(watcher.PlayerId, watcher.DisplayName, gold.Gold, gold.Safe, Avatars.UrlFor(watcher.PlayerId)),
                ]);
    }

    /// <summary>A chat line of the table, a brag included, told to every zone watching here, its writer's too: the client shows a line only when it comes back.</summary>
    public void TellChat(string displayName, string line)
    {
        var said = new AviatorSunPhungChatLine(displayName, line);
        _chat.Say(said);

        OfferAll([AviatorSunPhungFrames.Chat(said)]);
    }

    /// <summary>A request of this zone whose money outcome is not known: its next turn is a table, its own bets and balance read anew.</summary>
    public void Refresh(IZoneWatches? zone)
    {
        if (zone?.Watching(AviatorSunPhungWire.Plugin) is AviatorSunPhungWatcher watcher)
        {
            watcher.Stale(Interlocked.Increment(ref _version));
        }
    }

    public void FellBehind(string why) => metrics.Behind(why);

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
    public void RetryTable(AviatorSunPhungWatcher watcher)
    {
        if (watcher.TryBeginRetry())
        {
            _ = RetryLaterAsync(watcher);
        }
    }

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        if (crowd.Nameless)
        {
            Log.VirtualTableNameless(logger, AviatorSunPhungGame.GameId);
        }

        var stop = _stop.Token;
        _loop = NarrateAsync(stop);
        _supervised = BackgroundLoops.SuperviseAsync("Aviator's narrator", stop, _loop);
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
        try
        {
            // The room's lines kept across a deploy, back in their places before the guests say their first.
            await _chat.ReadBackAsync(stop);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return;
        }

        while (!stop.IsCancellationRequested)
        {
            var wait = GroundLook;
            try
            {
                if (await database.BackgroundAsync(store.ReadLatestViewAsync, stop) is { } round)
                {
                    wait = round.Status == AviatorRoundStatus.Closed ? FlightLook : GroundLook;
                    await StepAsync(round, stop);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Told nothing more this tick: the next one tries again from where this one stood.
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
            }

            try
            {
                await Task.Delay(wait, time, stop);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>One look at the round: what happened since the last is told, in order.</summary>
    private async Task StepAsync(AviatorRoundView round, CancellationToken stop)
    {
        var told = Volatile.Read(ref _told);
        if (round.Id != _roundId)
        {
            var first = _roundId == 0;
            var unfinished = !first && _stage is not (Stage.Ended or Stage.Refunded);
            var results = await database.BackgroundAsync(token => history.ReadResultsAsync(AviatorHistoryStore.MostResults, token), stop);
            _roundId = round.Id;
            _script = SunPhungFlightScript.Of(round.ScriptSeed);
            _scriptPops = false;
            _lastBets = [];
            _toldUpToMs = -1;
            _known.Clear();
            _betsReadAt = 0;
            Publish(new Told(round, time.GetTimestamp(), [.. results]));
            await BeginGuestsAsync(round, stop);

            // The meter's first reading, on the ground only: in the air a round may already have popped it.
            if (jackpot.On && Volatile.Read(ref _toldPot) < 0 && round.Status is not (AviatorRoundStatus.Closed or AviatorRoundStatus.Voiding)
                && await jackpot.PotAsync(stop) is { } pot)
            {
                Volatile.Write(ref _toldPot, pot);
            }

            if (first || unfinished)
            {
                // First seen mid-way (the host just started), or a round not told to its end: nothing of what happened is told, a table shows it.
                _stage = StageOf(round);
                _toldUpToMs = round.FlyingAt is { } flying ? (long)(round.Clock - flying).TotalMilliseconds : -1;
                await ReadBetsAsync(round, tell: false, stop);
                StaleAll();
                return;
            }

            _stage = Stage.None;
        }
        else
        {
            Publish(told! with { Round = round, ReadAt = time.GetTimestamp() });
        }

        // The take-off marks a round that pops in the same statement as its flight: its sky has five feathers, told as the bird reaches them.
        if (round.Jackpot && !_scriptPops)
        {
            _script = SunPhungFlightScript.Of(round.ScriptSeed, jackpot: true);
            _scriptPops = true;
        }

        TellRoomCount();
        TellGuestChat(round);

        // 🔴 The client takes a payment (1952) only in the air: 912 sets its TAKE_OFF, a 914 its FLYING, and its bet panel drops a payment
        // told in any other state, TAKE_OFF too (AviatorGamePlay.ts:153-165, AviatorGamePlayBetDefault.ts:537-538). So before the bets this
        // look reads: the take-off, then the sky flown up to now, or up to the moment before the crash once settled — as the round just read
        // from the database has them, what this narrator told already not told again. A look that finds the bird up, its flight half told or
        // the round settled since the last tells them first. After the feathers' script above: a popping round caught up on shows them.
        if (round.Status == AviatorRoundStatus.Closed || (round.Status == AviatorRoundStatus.Settled && _stage < Stage.Crashed))
        {
            if (_stage < Stage.TakingOff)
            {
                _stage = Stage.TakingOff;
                OfferAll([AviatorSunPhungFrames.TakeOff()]);
            }

            if (round.Status == AviatorRoundStatus.Settled)
            {
                TellFlight(round, (long)round.CrashMs!.Value - 1);
            }
            else if (round.FlyingAt is { } flyingAt)
            {
                TellFlight(round, (long)(round.Clock - flyingAt).TotalMilliseconds);
            }
        }

        // Bets and cash-outs next: a crash's automatic payments go out before the bird dies.
        if (round.Status != AviatorRoundStatus.Voiding && (time.GetElapsedTime(_betsReadAt) >= BetsTold || _betsReadAt == 0 || round.Status == AviatorRoundStatus.Settled && _stage < Stage.Crashed))
        {
            await ReadBetsAsync(round, tell: true, stop);
        }

        switch (round.Status)
        {
            case AviatorRoundStatus.Open:
                if (_stage < Stage.Started)
                {
                    _stage = Stage.Started;
                    OfferAll([AviatorSunPhungFrames.StartGame(round.Gn)]);
                }

                break;

            case AviatorRoundStatus.Closed:
                // Its take-off and its sky are told above, before the bets.
                break;

            case AviatorRoundStatus.Settled:
                if (_stage < Stage.Crashed)
                {
                    TellCrash(round);
                    if (round.Jackpot)
                    {
                        // Nobody loses where the jackpot popped: the guests still in win at the crash, as the players' bets did.
                        var finished = guests.FinishPopped(round.Id, round.CrashRate!.Value);
                        if (finished.Lines.Count > 0)
                        {
                            OfferAll([AviatorSunPhungFrames.TotalsAndBets(Totals(_lastBets), finished.Lines)]);
                        }

                        chatter.Finished(finished.Results);
                    }
                    else
                    {
                        chatter.Finished(guests.Finish(round.Id));
                    }
                }

                if (_stage == Stage.Crashed && round.Clock >= round.SettledAt!.Value.AddMilliseconds(round.CrashToEndMs))
                {
                    await TellEndAsync(round, stop);
                }

                break;

            case AviatorRoundStatus.Voided:
                if (_stage < Stage.Refunded)
                {
                    await TellRefundAsync(round, stop);
                }

                break;

            // Voiding: frozen, the refund comes; nothing to tell yet.
        }
    }

    /// <summary>The sky between the last telling and now. The first moment, at 0, starts the client's rate.</summary>
    private void TellFlight(AviatorRoundView round, long flownMs)
    {
        foreach (var moment in _script!.Between(_toldUpToMs, flownMs))
        {
            OfferAll([AviatorSunPhungFrames.Flying(round.Gn, Wire(moment), options.Version.Curve.AtMs(moment.Ms))]);
        }

        _toldUpToMs = Math.Max(_toldUpToMs, flownMs);
    }

    /// <summary>The bird dies: only now, after the commit, the crash point leaves this host. The moments it reached are told first, for a narrator that fell behind.</summary>
    private void TellCrash(AviatorRoundView round)
    {
        var crashMs = (long)round.CrashMs!.Value;
        if (crashMs > _toldUpToMs)
        {
            TellFlight(round, crashMs - 1);
        }

        _stage = Stage.Crashed;
        OfferAll([AviatorSunPhungFrames.Flying(round.Gn, Wire(_script!.CrashAt(crashMs)), round.CrashRate!.Value)]);
    }

    /// <summary>
    /// The round's end (907), its rate into the strip — a round that popped carries the jackpot's mark, as the client marks its own. Then
    /// the jackpot, while it runs: a popping round's shares (908, after its money is in: the settlement paid them before it settled), and
    /// the meter as it now stands — once a round, after its end, whether it popped or not, so that nothing about a pop shows before.
    /// </summary>
    private async Task TellEndAsync(AviatorRoundView round, CancellationToken stop)
    {
        _stage = Stage.Ended;
        var told = Volatile.Read(ref _told)!;
        var results = told.Results.Add(round.CrashRate!.Value + (round.Jackpot ? AviatorHistoryStore.JackpotMark : 0));
        if (results.Length > AviatorHistoryStore.MostResults)
        {
            results = results.RemoveAt(0);
        }

        Publish(told with { Results = results });
        OfferAll([AviatorSunPhungFrames.EndGame()]);
        if (!jackpot.On)
        {
            return;
        }

        if (round.Jackpot)
        {
            await TellPopAsync(round, stop);
        }

        if (await jackpot.PotAsync(stop) is { } pot)
        {
            Volatile.Write(ref _toldPot, pot);
            OfferAll([AviatorSunPhungFrames.JackpotMeter(pot)]);
        }
    }

    /// <summary>
    /// 🔴 Frame 908 sets the balance it says on whoever it names (AviatorDataManager.ts:168-181): every zone gets the shares, and each real
    /// player who has one gets its own balance with them, read now — after the settlement, which paid its share and its bets. A balance
    /// that cannot be read leaves that player its shares without it.
    /// </summary>
    private async Task TellPopAsync(AviatorRoundView round, CancellationToken stop)
    {
        if (await jackpot.PoppedAsync(round.Id, stop) is not { Count: > 0 } shares)
        {
            return;
        }

        IReadOnlyList<AviatorSunPhungJackpotWin> wins = [.. shares.Select(share => new AviatorSunPhungJackpotWin(share.PlayerId, share.Won))];
        var real = shares.Where(share => share.Wallet).Select(share => share.PlayerId).ToHashSet();
        var watching = _watchers.Keys.Select(watcher => watcher.PlayerId).Where(real.Contains).Distinct().ToList();
        Dictionary<long, long> golds = [];
        if (watching.Count > 0)
        {
            try
            {
                golds = (await database.BackgroundBalancesAsync(watching, stop)).ToDictionary(balance => balance.PlayerId, balance => balance.Gold);
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                Log.PopBalancesUnread(logger, round.Id, DatabaseWork.Describe(ex));
            }
        }

        var version = Interlocked.Increment(ref _version);
        var shown = new Encoded([AviatorSunPhungFrames.JackpotPopped(wins, null)]);
        foreach (var watcher in _watchers.Keys)
        {
            if (golds.TryGetValue(watcher.PlayerId, out var gold))
            {
                watcher.Offer(version, Encode(watcher.Codec, [AviatorSunPhungFrames.JackpotPopped(wins, new AviatorSunPhungOwnGold(watcher.PlayerId, gold))]), kept: true);
            }
            else
            {
                watcher.Offer(version, shown.For(watcher.Codec));
            }
        }
    }

    /// <summary>A round refunded: each of its bettors is told, kept through any table, and every zone gets the game as it stands, its balance read.</summary>
    private async Task TellRefundAsync(AviatorRoundView round, CancellationToken stop)
    {
        var bets = await database.BackgroundAsync(token => store.ReadRoundBetsAsync(round.Id, token), stop);
        _stage = Stage.Refunded;
        guests.Refund(round.Id);
        var refunded = bets.Where(bet => bet.Status == AviatorBetStatus.Refunded).Select(bet => bet.PlayerId).ToHashSet();
        var version = Interlocked.Increment(ref _version);
        var notice = new Encoded([AviatorSunPhungFrames.Error(AviatorSunPhungMessages.Voided)]);
        foreach (var watcher in _watchers.Keys)
        {
            // The words after the table, in one step: never before it (AviatorSunPhungWatcher.Stale).
            watcher.Stale(version, refunded.Contains(watcher.PlayerId) ? notice.For(watcher.Codec) : null);
        }
    }

    /// <summary>The round's bets, new or changed since the last read: the list's lines, and for each new cash-out its frame to whom it is owed.</summary>
    private async Task ReadBetsAsync(AviatorRoundView round, bool tell, CancellationToken stop)
    {
        _betsReadAt = time.GetTimestamp();
        var bets = await database.BackgroundAsync(token => store.ReadRoundBetsAsync(round.Id, token), stop);
        _lastBets = bets;
        var changed = bets.Where(bet => !_known.TryGetValue(bet.Id, out var known) || known != bet).ToList();

        // 🔴 Frame 1952 sets the gold it says: the balance of NOW, read after what it tells, never one kept since a later payment. Read before anything is marked known: a read that
        // fails tells nothing, and the next tick finds the same.
        var automatic = tell ? changed.Where(bet => bet is { Status: AviatorBetStatus.CashedOut, Auto: true }).Select(bet => bet.PlayerId).Distinct().ToList() : [];
        var golds = automatic.Count == 0
            ? []
            : (await database.BackgroundBalancesAsync(automatic, stop)).ToDictionary(balance => balance.PlayerId, balance => balance.Gold);
        foreach (var bet in changed)
        {
            _known[bet.Id] = bet;
        }

        var news = guests.Advance(round.Id, (long)(round.Clock - round.OpensAt).TotalMilliseconds, FlownForGuests(round));
        if (!tell || (changed.Count == 0 && news.Lines.Count == 0))
        {
            return;
        }

        OfferAll([AviatorSunPhungFrames.TotalsAndBets(Totals(bets), [.. Lines(changed), .. news.Lines])]);
        // A bet the jackpot paid is no cash-out: the client draws it won at the round's end (AviatorGamePlayBetDefault.ts:562-582).
        foreach (var cashed in changed.Where(bet => bet is { Status: AviatorBetStatus.CashedOut, Jackpot: false }))
        {
            TellCashOut(cashed, golds.GetValueOrDefault(cashed.PlayerId));
        }

        if (news.CashedOut.Count > 0)
        {
            OfferAll([.. news.CashedOut.Take(GuestBubbles).Select(guest => AviatorSunPhungFrames.OtherCashedOut(guest.Rate, guest.Won))]);
        }

        chatter.Placed(round.Gn, news.Placed);
        chatter.Cashed(news.CashedOut);
    }

    /// <summary>
    /// 🔴 All the virtual table is told of the flight: its clock, only from a read that says the bird still flies. A narrator that stalled past the crash reads the round settled, and no
    /// guest leaves on that read, however far the clock has gone.
    /// </summary>
    internal static long? FlownForGuests(AviatorRoundView round) =>
        round is { IsFlying: true, FlyingAt: { } flyingAt } ? (long)(round.Clock - flyingAt).TotalMilliseconds : null;

    /// <summary>The round's guests. The names are decoration: a read that fails leaves the ones known, and the round goes on.</summary>
    private async Task BeginGuestsAsync(AviatorRoundView round, CancellationToken stop)
    {
        if (crowd.Enabled && (_rosterReadAt is not { } readAt || time.GetElapsedTime(readAt) >= AviatorSunPhungCrowd.RosterEvery))
        {
            try
            {
                var names = await database.BackgroundAsync(history.ReadCrowdIdentitiesAsync, stop);
                crowd.Know(names);
                _rosterReadAt = names.Count > 0 ? time.GetTimestamp() : null;
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                if (_rosterFailures.TryWrite(out var heldBack))
                {
                    Log.RosterFailed(logger, DatabaseWork.Describe(ex), heldBack);
                }
            }
        }

        guests.Begin(round.Id, round.Gn, round.ClosesAt - round.OpensAt, crowd.GuestsAt(round.OpensAt));
    }

    private void TellGuestChat(AviatorRoundView round)
    {
        if (chatter.Enabled)
        {
            // Watched or not: with nobody watching here the chatter is silent, unless the bot settings say the guests talk all the same.
            foreach (var line in chatter.Tick(round.Gn, guests.Guests, !_watchers.IsEmpty))
            {
                TellChat(line.DisplayName, line.Text);
            }
        }
    }

    /// <summary>
    /// 🔴 Frame 1952 sets the gold on whoever reads it, uid unread (AviatorDataManager.ts:153-157): its own player's only, and only for an
    /// automatic one, whose answer went to no request. Everybody else gets the nameless bubble.
    /// </summary>
    private void TellCashOut(AviatorBetRow cashed, long gold)
    {
        var version = Interlocked.Increment(ref _version);
        var others = new Encoded([AviatorSunPhungFrames.OtherCashedOut(cashed.CashRate!.Value, cashed.Won!.Value)]);
        var own = cashed.Auto
            ? new Encoded([AviatorSunPhungFrames.CashedOut(cashed.PlayerId, cashed.DisplayName, cashed.Panel, cashed.CashRate.Value, cashed.Won.Value, gold)])
            : null;
        foreach (var watcher in _watchers.Keys)
        {
            if (watcher.PlayerId != cashed.PlayerId)
            {
                watcher.Offer(version, others.For(watcher.Codec));
            }
            else if (own is not null)
            {
                watcher.Offer(version, own.For(watcher.Codec), kept: true);
            }
        }
    }

    private void TellRoomCount()
    {
        var inRoom = InRoom;
        if (inRoom != _roomTold && time.GetElapsedTime(_roomToldAt) >= RoomTold)
        {
            _roomTold = inRoom;
            _roomToldAt = time.GetTimestamp();
            OfferAll([AviatorSunPhungFrames.RoomCount(inRoom)]);
        }
    }

    /// <summary>The table's phase at <paramref name="clock"/>: <c>rmT</c> while betting runs to the flight, and the client takes the take-off off it (AviatorController.ts:192-193).</summary>
    private static (AviatorSunPhungTablePhase Phase, long Remaining, double? Flown) PhaseOf(AviatorRoundView round, DateTimeOffset clock)
    {
        static long Until(DateTimeOffset end, DateTimeOffset from) => Math.Max(0, (long)(end - from).TotalMilliseconds);

        switch (round.Status)
        {
            case AviatorRoundStatus.Open:
                return (AviatorSunPhungTablePhase.Betting, Until(round.FliesAt, clock), null);
            case AviatorRoundStatus.Closed when round.FlyingAt is { } flying:
                return (AviatorSunPhungTablePhase.Flying, 0, Math.Max(0, (clock - flying).TotalSeconds));
            case AviatorRoundStatus.Closed:
                return (AviatorSunPhungTablePhase.TakeOff, 0, null);
            case AviatorRoundStatus.Settled:
                return (AviatorSunPhungTablePhase.Rest, Until(round.SettledAt!.Value.AddMilliseconds(round.CrashToEndMs + round.RestMs), clock), null);
            default:
                return (AviatorSunPhungTablePhase.Rest, 0, null);
        }
    }

    private static Stage StageOf(AviatorRoundView round) => round.Status switch
    {
        AviatorRoundStatus.Settled => Stage.Ended,
        AviatorRoundStatus.Voided => Stage.Refunded,
        AviatorRoundStatus.Closed => Stage.TakingOff,
        AviatorRoundStatus.Voiding => Stage.TakingOff,
        _ => Stage.Started,
    };

    private static AviatorSunPhungMoment Wire(SunPhungFlightEvent moment) => new(moment.Lane, moment.EventLane, (int)moment.Kind, moment.Shift);

    /// <summary>The round's totals: its bets', and what the virtual table shows beside them.</summary>
    private AviatorSunPhungTotals Totals(IReadOnlyList<AviatorBetRow> bets)
    {
        var shown = guests.Totals;
        return new(bets.Sum(bet => bet.Stake) + shown.Staked, bets.Sum(bet => bet.Won ?? 0) + shown.Won, bets.Select(bet => bet.PlayerId).Distinct().LongCount() + shown.Bettors);
    }

    private static List<AviatorSunPhungBetLine> Lines(IEnumerable<AviatorBetRow> bets) =>
    [
        .. bets.OrderByDescending(bet => bet.Stake).Take(LinesShown).Select(bet => new AviatorSunPhungBetLine(
            bet.PlayerId.ToString(CultureInfo.InvariantCulture), bet.DisplayName, bet.Stake, bet.Panel, bet.CashRate, bet.Won)),
    ];

    private void OfferAll(JsonArray[] frames)
    {
        var version = Interlocked.Increment(ref _version);
        var encoded = new Encoded(frames);
        foreach (var watcher in _watchers.Keys)
        {
            watcher.Offer(version, encoded.For(watcher.Codec));
        }
    }

    private void StaleAll()
    {
        var version = Interlocked.Increment(ref _version);
        foreach (var watcher in _watchers.Keys)
        {
            watcher.Stale(version);
        }
    }

    /// <summary>Published before the version that tells it is taken (<see cref="TableAsync"/> reads the version first).</summary>
    private void Publish(Told told) => Volatile.Write(ref _told, told);

    private async Task RetryLaterAsync(AviatorSunPhungWatcher watcher)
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

    /// <summary>A kept line as its JSON: the name and the words.</summary>
    private static JsonObject ChatBody(AviatorSunPhungChatLine line) => new() { ["n"] = line.DisplayName, ["m"] = line.Message };

    private static bool ReadChatBody(JsonNode body, out AviatorSunPhungChatLine line)
    {
        if (body is JsonObject kept && kept["n"]?.GetValue<string>() is { } name && kept["m"]?.GetValue<string>() is { } words)
        {
            line = new AviatorSunPhungChatLine(name, words);
            return true;
        }

        line = default;
        return false;
    }

    /// <summary>What of the round being narrated has been told.</summary>
    private enum Stage
    {
        None,
        Started,
        TakingOff,
        Crashed,
        Ended,
        Refunded,
    }

    /// <param name="Round">The round as last read, with the database's clock at <paramref name="ReadAt"/>.</param>
    /// <param name="ReadAt">This host's monotonic clock when it was read.</param>
    /// <param name="Results">The crash points shown, oldest first, at most 100.</param>
    private sealed record Told(AviatorRoundView Round, long ReadAt, ImmutableArray<int> Results);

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
        [LoggerMessage(Level = LogLevel.Warning, Message = "Aviator's narration could not read the database: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void NarrationUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Aviator's narration failed; {HeldBack} more such failures since the last line")]
        public static partial void NarrationFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "An Aviator table could not be read: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void TableUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "An Aviator table could not be read; {HeldBack} more such failures since the last line")]
        public static partial void TableFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "The crowd's names could not be read for Aviator's table, which keeps the ones known: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void RosterFailed(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Aviator's virtual table is on and Crowd:Uses names no place for game {GameId}: the table shows nobody")]
        public static partial void VirtualTableNameless(ILogger logger, short gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Aviator round {RoundId} popped the jackpot, and its real players' balances could not be read for frame 908 (their shares are paid): {Reason}")]
        public static partial void PopBalancesUnread(ILogger logger, long roundId, string reason);
    }
}
