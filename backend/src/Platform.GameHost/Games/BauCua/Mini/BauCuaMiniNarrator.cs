using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.BauCua;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.BauCua.Mini;
using Platform.Protocol.Cc30;

namespace Platform.GameHost.Games.BauCua.Mini;

/// <summary>
/// Tells the sockets at Bầu Cua Mini what happens to its rounds, in 5998's frames
/// (docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md §4): it follows the round as this host reads it
/// (<see cref="BauCuaRoundView"/>) — the database, never another host — and pushes each phase on the game's presence
/// channel, once and in order.
/// </summary>
/// <remarks>
/// <para>🔴 Every phase is pushed, in the order <c>sg · bt · ebt · sr · f</c>: the client holds a timer for
/// <c>nt − svt + 1000</c> ms and panics into a re-join when a frame arrives whose <c>cs</c> is neither the phase it is in nor
/// the one after it (GS <c>_waitForSwitchGameState</c>). A phase is never skipped and never told twice over — but a
/// <c>bt</c> frame IS told again, every <see cref="BetsTold"/>, to carry the gates' new money: the client takes a frame of
/// the phase it is in (§4.3).</para>
/// <para>🔴 The dice are drawn at the open and kept on the round's row: none of them leaves before <c>sr</c>, which waits
/// for the round to be closed in the database. <c>f</c> waits for it to be SETTLED — the money has moved (CLAUDE.md rule
/// 19) — and carries each player's own frame: what their cells held and what the round gave back.</para>
/// <para>The gates' money is the real bets as the database has them (read forward by bet id, so a bet counts once) plus the
/// virtual table's guests (<see cref="BauCuaVirtualTable"/>), whose money is this host's memory alone: never a bet, a row or
/// a ledger entry. 5998 shows no player list and no seats — a guest reaches the client as nothing but its coins in
/// <c>bds</c> and the people counted there, and as a line of chat (<see cref="BauCuaBotChatter"/>).</para>
/// <para>Client sources, as <see cref="BauCuaMiniWire"/> cites them: GS = T362/gameState5998.js, DIR = T357/Director5998.js,
/// MAIN = T357/BauCuaMain5998.js.</para>
/// </remarks>
internal sealed partial class BauCuaMiniNarrator : BackgroundService, IAsyncDisposable
{
    /// <summary>How often a running <c>bt</c> frame is told again with the gates' new money (the family's own).</summary>
    public static readonly TimeSpan BetsTold = TimeSpan.FromMilliseconds(400);

    /// <summary>Chat lines the game keeps: what a socket joining is given, newest last.</summary>
    public const int ChatKept = 40;

    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);

    private static readonly ImmutableArray<long> NoCoins = [0, 0, 0, 0, 0, 0];

    private readonly BauCuaRoundView _view;
    private readonly IBauCuaRoundStore _store;
    private readonly BauCuaHistoryStore _history;
    private readonly BauCuaCrowd _crowd;
    private readonly BauCuaVirtualTable _shown;
    private readonly BauCuaBotChatter _chatter;
    private readonly BauCuaJackpot _jackpot;
    private readonly DatabaseWork _database;
    private readonly Cc30Clock _clock;
    private readonly Cc30Sockets _sockets;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly GameSwitchCache _switch;
    private readonly Cc30ChatKept _chat;
    private readonly ConcurrentDictionary<BauCuaMiniSession, byte> _watchers = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly LogThrottle _failures;
    private readonly string _build;

    // What has been told, as a join reads it: swapped whole.
    private Told? _told;
    private int _disposed;
    private Task? _loop;
    private Task? _switching;
    private Task? _supervised;

    // The narration loop's own.
    private long _roundId;
    private BauCuaPhase? _phase;
    private long _stateIndex;
    private long _betCursor;
    private long _betsToldAt;
    private long[] _coins = [0, 0, 0, 0, 0, 0];
    private readonly HashSet<long>[] _people = [.. Enumerable.Range(0, Gates.Count).Select(_ => new HashSet<long>())];
    private long? _rosterReadAt;

    public BauCuaMiniNarrator(
        [FromKeyedServices(BauCuaMiniOptions.GameId)] BauCuaRoundView view,
        [FromKeyedServices(BauCuaMiniOptions.GameId)] IBauCuaRoundStore store,
        [FromKeyedServices(BauCuaMiniOptions.GameId)] BauCuaHistoryStore history,
        [FromKeyedServices(BauCuaMiniOptions.GameId)] BauCuaCrowd crowd,
        [FromKeyedServices(BauCuaMiniOptions.GameId)] BauCuaVirtualTable shown,
        [FromKeyedServices(BauCuaMiniOptions.GameId)] BauCuaBotChatter chatter,
        [FromKeyedServices(BauCuaMiniOptions.GameId)] BauCuaJackpot jackpot,
        IGameSwitches switches,
        DatabaseWork database,
        Cc30Clock clock,
        Cc30Sockets sockets,
        TimeProvider time,
        ILogger<BauCuaMiniNarrator> logger,
        BotChatTails tails,
        IBotKnobs knobs,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(time);
        _view = view;
        _store = store;
        _history = history;
        _crowd = crowd;
        _shown = shown;
        _chatter = chatter;
        _jackpot = jackpot;
        _database = database;
        _clock = clock;
        _sockets = sockets;
        _time = time;
        _logger = logger;
        _failures = new LogThrottle(time, LogWindow);
        _switch = new GameSwitchCache(switches, [BauCuaMiniOptions.GameId], time, logger);
        _chat = new Cc30ChatKept(BauCuaMiniOptions.GameId, string.Empty, ChatKept, clock, tails, knobs);
        // The commit the image was built from, as /health/version reports it: the client appends it to its own version label
        // (MAIN:261-268). Unknown where the variable is not set, never empty: the client would show a trailing "|".
        _build = configuration["PLATFORM_REVISION"] is { Length: > 0 } revision ? revision : "unknown";
    }

    /// <summary>The game's presence channel as the client opens it (<c>/p-5998</c>): what every table frame goes on.</summary>
    public static string TableNamespace { get; } = Cc30Wire.NamespaceOf(BauCuaMiniWire.Channel);

    /// <summary>The round as the narrator last told it; null before it told any — a join is then refused as maintenance.</summary>
    public Told? Current => Volatile.Read(ref _told);

    /// <summary>The build this host runs, for the join's <c>extendData.gv</c>.</summary>
    public string Build => _build;

    /// <summary>A socket joined the game: it is told the rounds from the next frame on.</summary>
    public void Watch(BauCuaMiniSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _watchers[session] = 0;
    }

    public void Unwatch(BauCuaMiniSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _watchers.TryRemove(session, out _);
    }

    /// <summary>The chat the game keeps, newest last: what a socket is given when its popup asks.</summary>
    public JsonArray ChatHistory() => _chat.History();

    /// <summary>
    /// A line of chat told to every socket here, the writer's own too, under the writer's name: the client's popup shows what
    /// it is told and keeps no line of its own (GS:596-605). Kept for the lines a later socket is given.
    /// </summary>
    public void TellChat(long playerId, string displayName, string text)
    {
        var line = BauCuaMiniFrames.Chat(playerId.ToString(System.Globalization.CultureInfo.InvariantCulture), displayName, text);
        _chat.Add(line);
        Broadcast(BauCuaMiniWire.ChatMessage, (JsonObject)line.DeepClone());
    }

    /// <summary>Reading and supervised from HERE, before the host serves: since .NET 10 ExecuteAsync starts later.</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var stop = _stop.Token;
        _loop = NarrateAsync(stop);
        _switching = _switch.RunAsync(stop);
        _supervised = BackgroundLoops.SuperviseAsync("Bau Cua Mini's narrator", stop, _loop, _switching);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Nothing: the narrator tells the sockets through the drain, and ends with the host (<see cref="DisposeAsync"/>).</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Once: the container disposes the narrator under both its registrations.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        await _stop.CancelAsync();
        if (_loop is { } loop && _switching is { } switching)
        {
            await Task.WhenAll(loop, switching).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        _stop.Dispose();
        Dispose();
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => _supervised ?? Task.CompletedTask;

    private async Task NarrateAsync(CancellationToken stop)
    {
        try
        {
            // The lines kept across a deploy, back in their places before the guests say their first.
            await _chat.RestoreAsync(stop);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return;
        }

        while (!stop.IsCancellationRequested)
        {
            try
            {
                await _view.NextReadAsync(stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }

            try
            {
                await StepAsync(stop);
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
                        Log.NarrationUnavailable(_logger, DatabaseWork.Describe(ex), heldBack);
                    }
                    else
                    {
                        Log.NarrationFailed(_logger, ex, heldBack);
                    }
                }
            }
        }
    }

    /// <summary>One look at the round after a read of the view: the phases it has reached since the last look, in order.</summary>
    private async Task StepAsync(CancellationToken stop)
    {
        if (_view.Current is not { } round || _view.DatabaseNow is not { } now)
        {
            return;
        }

        _clock.Observe(now);
        if (round.Id != _roundId)
        {
            await NewRoundAsync(round, now, stop);
        }

        // The phase the round has reached by the database's clock, held back to what the row allows: the dice wait for the
        // close, the finish for the settlement.
        var reached = Reached(round, now);
        while (Next(_phase) is { } next && next <= reached)
        {
            await TellAsync(round, next, now, stop);
        }

        if (_phase == BauCuaPhase.Betting && _time.GetElapsedTime(_betsToldAt) >= BetsTold)
        {
            // Not a new phase: the running bet window told again, with what the gates hold now.
            await TellAsync(round, BauCuaPhase.Betting, now, stop);
        }

        if (_chatter.Enabled && Volatile.Read(ref _told) is { } told)
        {
            foreach (var line in _chatter.Tick(round.Gn, told.Guests, !_watchers.IsEmpty, jackpotShown: _jackpot.On))
            {
                if (told.NameOf(line.PlayerId) is { } name)
                {
                    TellChat(line.PlayerId, name, line.Text);
                }
            }
        }
    }

    /// <summary>
    /// The furthest phase of <paramref name="round"/> that may be told now: the clock's phase, but never <c>sr</c> before the
    /// round is closed (the dice are its row's) nor <c>f</c> before it is settled or voided (the money has moved).
    /// </summary>
    private static BauCuaPhase Reached(BauCuaRoundRecord round, DateTimeOffset now)
    {
        var byClock = round.Times.PhaseAt(now).Phase;
        var byRow = round.Status switch
        {
            BauCuaRoundStatus.Open or BauCuaRoundStatus.Voiding => BauCuaPhase.Locked,
            BauCuaRoundStatus.Closed => BauCuaPhase.Result,
            _ => BauCuaPhase.Finish,
        };

        return byClock <= byRow ? byClock : byRow;
    }

    /// <summary>The phase after <paramref name="phase"/>, or the first when none was told; null past the finish.</summary>
    private static BauCuaPhase? Next(BauCuaPhase? phase) => phase switch
    {
        null => BauCuaPhase.Start,
        BauCuaPhase.Start => BauCuaPhase.Betting,
        BauCuaPhase.Betting => BauCuaPhase.Locked,
        BauCuaPhase.Locked => BauCuaPhase.Result,
        BauCuaPhase.Result => BauCuaPhase.Finish,
        _ => null,
    };

    /// <summary>
    /// A round this narrator has not followed yet: the crowd's names read again every <see cref="BauCuaCrowd.RosterEvery"/>,
    /// its guests drawn, the pool read, and the counters cleared. Nothing of the round before is told any more; its guests
    /// are paid off the virtual table first (<see cref="BauCuaVirtualTable.Paid"/> is the narrator's alone to call).
    /// </summary>
    private async Task NewRoundAsync(BauCuaRoundRecord round, DateTimeOffset now, CancellationToken stop)
    {
        if (_crowd.Enabled && (_rosterReadAt is not { } readAt || _time.GetElapsedTime(readAt) >= BauCuaCrowd.RosterEvery))
        {
            _crowd.Know(await _database.BackgroundAsync(_history.ReadCrowdIdentitiesAsync, stop));
            _rosterReadAt = _time.GetTimestamp();
        }

        var guests = await _crowd.GuestsAtAsync(round, stop);
        // Never holds the round up: not read in time, the pool as last told (BauCuaJackpot.ReadBudget).
        var pot = await _jackpot.PotAsync(Volatile.Read(ref _told)?.Pot, stop);

        // Nothing awaited from here: the round's guests are drawn once, and told with it.
        _roundId = round.Id;
        _phase = null;
        _betCursor = 0;
        _betsToldAt = 0;
        _coins = [.. NoCoins];
        foreach (var cell in _people)
        {
            cell.Clear();
        }

        _shown.Begin(round, now, BetsTold, guests, []);
        _shown.TakeChanges();
        Publish(round, pot, dice: null, pop: null);
    }

    /// <summary>
    /// One phase of the round, told on the presence channel and — at the finish — to each player on their own socket. The
    /// bets are read forward from <see cref="_betCursor"/>, so a bet is counted once, and the guests' chips are taken from
    /// the virtual table as the frames fall due.
    /// </summary>
    private async Task TellAsync(BauCuaRoundRecord round, BauCuaPhase phase, DateTimeOffset now, CancellationToken stop)
    {
        await CountBetsAsync(round, now, phase, stop);
        var finished = phase == BauCuaPhase.Finish;
        var dice = phase >= BauCuaPhase.Result ? Shown(round) : null;
        var pop = finished ? await PopAsync(round, stop) : null;
        var pot = finished ? await _jackpot.PotAsync(Volatile.Read(ref _told)?.Pot, stop) : Volatile.Read(ref _told)?.Pot;
        _phase = phase;
        _betsToldAt = _time.GetTimestamp();
        var told = Publish(round, pot, dice, pop?.Shown);
        Broadcast(BauCuaMiniWire.StateUpdated, BauCuaMiniFrames.Pushed(BauCuaMiniFrames.Table(new BauCuaMiniTableFrame(
            PhaseName(phase),
            _clock.NextVersion(),
            Interlocked.Increment(ref _stateIndex),
            round.Gn,
            told.Starts,
            told.Ends,
            _clock.NowMilliseconds,
            told.Bets,
            dice,
            Maintenance: finished && _switch.ReadClosed(BauCuaMiniOptions.GameId),
            Pop: pop?.Shown))));

        if (finished)
        {
            await TellPlayersAsync(round, told, pop, stop);
        }
    }

    /// <summary>
    /// The bets the gates hold: the real ones read forward by bet id — a bet whose id already passed is never counted again —
    /// and the guests' chips as the virtual table hands them out. Only while bets can still arrive; from the close on, every
    /// bet of the round is already in.
    /// </summary>
    private async Task CountBetsAsync(BauCuaRoundRecord round, DateTimeOffset now, BauCuaPhase phase, CancellationToken stop)
    {
        if (phase <= BauCuaPhase.Locked)
        {
            foreach (var bet in await _database.BackgroundAsync(token => _store.ReadBetsAfterAsync(round.Id, _betCursor, token), stop))
            {
                _betCursor = Math.Max(_betCursor, bet.BetId);
                Count(bet.GateId, bet.PlayerId, bet.Amount);
            }

            foreach (var bet in phase == BauCuaPhase.Betting ? _shown.Take(round, now) : _shown.Close(round.Id))
            {
                Count(bet.Gate, bet.PlayerId, bet.Amount);
            }
        }
    }

    private void Count(int gate, long playerId, long amount)
    {
        if (Gates.IsValid(gate))
        {
            _coins[gate] += amount;
            _people[gate].Add(playerId);
        }
    }

    /// <summary>
    /// Each player at the game their own frame of the finished round: the cells they held and what the round gave back, stake
    /// and profit together (<see cref="Paytable"/>, the game's own rule), and their share of a pop. 🔴 Never beside the bets:
    /// the client reads a frame carrying <c>bds</c> as a bet that went through (§4.4).
    /// </summary>
    private async Task TellPlayersAsync(BauCuaRoundRecord round, Told told, Popped? pop, CancellationToken stop)
    {
        var players = _watchers.Keys.Select(watcher => watcher.PlayerId).Distinct().ToArray();
        if (players.Length == 0)
        {
            return;
        }

        var stakes = await _database.BackgroundAsync(token => _store.ReadPlayerStakesAsync(round.Id, players, token), stop);
        foreach (var watcher in _watchers.Keys)
        {
            if (!stakes.TryGetValue(watcher.PlayerId, out var mine) || mine.Count == 0)
            {
                // Nothing in the round: the finish tells them only the clock (§4.4).
                watcher.TellFinished(round, told, null, 0, null);
                continue;
            }

            var byGate = new long[Gates.Count];
            long back = 0;
            foreach (var (gate, amount) in mine)
            {
                if (Gates.IsValid(gate))
                {
                    byGate[gate] = amount;
                    back += amount * Paytable.ReturnMultiple((Animal)gate, round.Dice);
                }
            }

            var cells = BauCuaMiniGates.ByCell(gate => byGate[gate]);

            var share = pop?.Shares.GetValueOrDefault(watcher.PlayerId) ?? 0;
            watcher.TellFinished(
                round,
                told,
                cells,
                back + share,
                share > 0 && round.JackpotTicket is { } ticket ? new BauCuaMiniWin(share, ticket) : null);
        }
    }

    /// <summary>
    /// The round's pop as the game tells it: its shares by player, and the one name the client's alert holds — the largest
    /// share, the earliest bettor of equal ones (the lead, 2026-12-27). None while the jackpot is off, the round did not pop,
    /// or nobody took a share.
    /// </summary>
    private async Task<Popped?> PopAsync(BauCuaRoundRecord round, CancellationToken stop)
    {
        if (await _jackpot.PoppedAsync(round.Id, stop) is not { } popped || popped.Winners.Count == 0 || round.JackpotTicket is not { } ticket)
        {
            return null;
        }

        var shares = popped.Winners.GroupBy(winner => winner.PlayerId).ToDictionary(group => group.Key, group => group.Sum(winner => winner.Won));
        var first = popped.Winners.Aggregate((best, winner) => winner.Won > best.Won ? winner : best);
        return new Popped(shares, new BauCuaMiniPop(NameOf(first.PlayerId), first.Won, ticket));
    }

    /// <summary>The name a pop is announced under: the player's as a socket here knows it, a guest's as the table shows it.</summary>
    private string NameOf(long playerId) =>
        _watchers.Keys.FirstOrDefault(watcher => watcher.PlayerId == playerId)?.DisplayName
        ?? Volatile.Read(ref _told)?.NameOf(playerId)
        ?? playerId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The dice as the client reads them: the cells they show, 1..6 — only from <c>sr</c> on.</summary>
    private static IReadOnlyList<int> Shown(BauCuaRoundRecord round) =>
        [BauCuaMiniGates.CellOf((int)round.Dice.First), BauCuaMiniGates.CellOf((int)round.Dice.Second), BauCuaMiniGates.CellOf((int)round.Dice.Third)];

    /// <summary>What the frames of the round say now, for a socket that joins between two of them.</summary>
    private Told Publish(BauCuaRoundRecord round, long? pot, IReadOnlyList<int>? dice, BauCuaMiniPop? pop)
    {
        var window = round.Times.PhaseAt(_phase is { } phase ? StartOf(round, phase) : round.Times.Opens);
        var guests = _shown.Guests;
        var told = new Told(
            round,
            _phase ?? BauCuaPhase.Start,
            window.Starts.ToUnixTimeMilliseconds(),
            window.DeclaredEnd.ToUnixTimeMilliseconds(),
            BauCuaMiniGates.ByCell(gate => new BauCuaMiniCellBets(_coins[gate], _people[gate].Count)),
            dice,
            pop,
            pot,
            guests,
            guests.ToDictionary(guest => guest.PlayerId, guest => guest.DisplayName));
        Volatile.Write(ref _told, told);
        return told;
    }

    /// <summary>When a phase of <paramref name="round"/> began, on the database's clock.</summary>
    private static DateTimeOffset StartOf(BauCuaRoundRecord round, BauCuaPhase phase) => phase switch
    {
        BauCuaPhase.Start => round.Times.Opens,
        BauCuaPhase.Betting => round.Times.Betting,
        BauCuaPhase.Locked => round.Times.Closes,
        BauCuaPhase.Result => round.Times.Reveals,
        _ => round.Times.Settles,
    };

    /// <summary>The phase as 5998 names it (§4.3).</summary>
    public static string PhaseName(BauCuaPhase phase) => phase switch
    {
        BauCuaPhase.Start => BauCuaMiniWire.PhaseStart,
        BauCuaPhase.Betting => BauCuaMiniWire.PhaseBetting,
        BauCuaPhase.Locked => BauCuaMiniWire.PhaseEndBetting,
        BauCuaPhase.Result => BauCuaMiniWire.PhaseShowResult,
        _ => BauCuaMiniWire.PhaseFinish,
    };

    /// <summary>One frame to the game's channel: encoded once (+1), queued to every socket that opened it.</summary>
    private void Broadcast(string eventName, JsonObject data)
    {
        var json = Cc30Envelope.ServerMessageJson(new Cc30ServerMessage(
            Cc30Session.NewId(),
            eventName,
            Cc30Wire.Presence,
            _clock.NowMilliseconds,
            BauCuaMiniWire.ServiceId,
            Cc30Session.NewId(),
            data,
            Cc30Session.MessageVersion));
        Cc30WireMessage[] group = [.. Cc30Envelope.EncodePlusOne(TableNamespace, json)];
        foreach (var session in _sockets.Listening(TableNamespace))
        {
            session.SendChannel(TableNamespace, group);
        }
    }

    /// <summary>A round's pop: what each player takes, and the one the alert names.</summary>
    internal sealed record Popped(IReadOnlyDictionary<long, long> Shares, BauCuaMiniPop Shown);

    /// <summary>
    /// What the narrator last told of the round, as a joining socket reads it: the round's row, the phase and its clock, the
    /// gates' money, the dice once they are out, the pop, the pool, and the guests at the table.
    /// </summary>
    internal sealed record Told(
        BauCuaRoundRecord Round,
        BauCuaPhase Phase,
        long Starts,
        long Ends,
        IReadOnlyList<BauCuaMiniCellBets> Bets,
        IReadOnlyList<int>? Dice,
        BauCuaMiniPop? Pop,
        long? Pot,
        IReadOnlyList<BauCuaGuest> GuestsShown,
        IReadOnlyDictionary<long, string> Names)
    {
        /// <summary>The guests as the chatter knows them: who may speak now.</summary>
        public IReadOnlyList<BauCuaBot> Guests => [.. GuestsShown.Select(guest => new BauCuaBot(guest.PlayerId, guest.DisplayName))];

        public string? NameOf(long playerId) => Names.GetValueOrDefault(playerId);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Bau Cua Mini's narrator could not reach the database ({Reason}); it tries again at the next read ({HeldBack} more since the last line)")]
        public static partial void NarrationUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Bau Cua Mini's narrator failed on a round; it tries again at the next read ({HeldBack} more since the last line)")]
        public static partial void NarrationFailed(ILogger logger, Exception exception, long heldBack);
    }
}
