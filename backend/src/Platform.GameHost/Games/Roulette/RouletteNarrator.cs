using System.Text.Json.Nodes;
using Games.Roulette;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Roulette;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.Roulette;
using Platform.Protocol.Cc30;

namespace Platform.GameHost.Games.Roulette;

/// <summary>
/// Tells the table what happens to it (docs/THIET-KE-ROULETTE.md §4.8) — Baccarat's narrator with no phase 3: every <see cref="Tick"/> it reads
/// the newest round and the database's clock — the database is the truth, whichever host drives the rounds — and:
/// <list type="bullet">
/// <item>a new round: its seats, before its first frame — the seven richest at the table, the players here and the virtual table's guests (<see cref="RouletteVirtualTable"/>, §4.14) alike.</item>
/// <item>a new phase: <c>tsu</c> on the table's channel; phase 0's carries the rules, the road and the hot and cold numbers. Phase 4 — only once
///   the round is settled — each player's <c>pfe</c>, the one frame of a live round with its number, and the balances of everybody at the table read
///   again.</item>
/// <item>while bets are taken: <c>tbr</c> every <see cref="BettingEvery"/> when bets came in or were taken back, numbered 1, 2, … within the
///   round: the client goes to panic on a jump (BTGameStateTable.ts:226-245).</item>
/// <item>the seats or the count changed: <c>psu</c>, at most every <see cref="SeatsEvery"/>; the count is the players with a socket here, the virtual table's guests and the audience (<see cref="RouletteCrowd"/>).</item>
/// <item>the bots' chat (<see cref="RouletteBotChatter"/>): the seated bettors of each <c>tbr</c>, the wins of each <c>pfe</c> — the virtual table's with the players' —, and a tick at every read while a round plays.</item>
/// </list>
/// Nothing is told before the database holds it: no number leaves before phase 4 (the frames cannot carry it before), no win before the settlement has
/// committed. A read that fails is tried at the next tick; the clients wait a phase's end and one second more before they ask for the state themselves
/// (glt). Its loop ending while the host runs fails the host (<see cref="BackgroundLoops"/>).
/// </summary>
internal sealed partial class RouletteNarrator(
    IRouletteRoundStore store,
    IGameSwitches switches,
    DatabaseWork database,
    RouletteRoom room,
    RouletteCrowd crowd,
    RouletteVirtualTable shown,
    RouletteBotChatter chatter,
    RouletteHistoryStore history,
    RouletteJackpot jackpot,
    Cc30Sockets sockets,
    Cc30Clock clock,
    RouletteOptions options,
    TimeProvider time,
    ILogger<RouletteNarrator> logger) : BackgroundService, IAsyncDisposable
{
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);

    /// <summary>The pace of <c>tbr</c> while bets are taken (Sicbo's live pace, docs/HOP-DONG-SICBO.md §5.3).</summary>
    public static readonly TimeSpan BettingEvery = TimeSpan.FromMilliseconds(400);

    /// <summary>
    /// How often a <c>tbr</c> really goes while bets are taken: at the first tick at least <see cref="BettingEvery"/> after the last one — every second tick. The virtual table's frames are this long: a <c>tbr</c>
    /// tells one (RouletteVirtualPlan).
    /// </summary>
    public static readonly TimeSpan BettingFrame = Tick * Math.Ceiling(BettingEvery / Tick);

    public static readonly TimeSpan SeatsEvery = TimeSpan.FromSeconds(1);

    /// <summary>How often the table is read while no round plays (none yet, or the newest ended long ago: the game switched off).</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(2);

    /// <summary>Players whose balances one read after a settlement asks for (the lobbies' resync reads as many).</summary>
    private const int BalancesARead = 1_000;

    private readonly LogThrottle _failures = new(time, TimeSpan.FromSeconds(10));
    private readonly CancellationTokenSource _stop = new();
    private RouletteView? _view;
    private RouletteTableFacts? _facts;
    private long _tableBettingVersion;
    private long _lastBettingAt;
    private long _lastBetId;
    private bool _betsPrimed;
    private long? _pot;
    private string? _seatsText;
    private long? _rosterReadAt;
    private long _lastSeatsAt;
    private Task? _loop;
    private Task? _switching;
    private Task? _supervised;
    private int _disposed;
    private long _idleUntil;
    private long _closedToldFor;
    private int _closed;

    // The game's switch as this host last read it, refreshed every couple of seconds OFF the narrator loop (as Sicbo's).
    private readonly Platform.GameHost.Tables.GameSwitchCache _switch = new(switches, [options.GameId], time, logger);

    /// <summary>The table as it is told now; null before the first round was read. Any thread.</summary>
    public RouletteView? Current => Volatile.Read(ref _view);

    /// <summary>The game is closed from the operator switch and its last round is over: a join or a glt is answered 0099. Any thread.</summary>
    public bool Closed => Volatile.Read(ref _closed) == 1;

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        if (crowd.Nameless)
        {
            Log.VirtualTableNameless(logger, options.GameId);
        }

        _loop = NarrateAsync(_stop.Token);
        _switching = _switch.RunAsync(_stop.Token);
        _supervised = BackgroundLoops.SuperviseAsync("Roulette's narrator", _stop.Token, _loop, _switching);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Tells the table until the host is disposed: the sockets still open through the drain still play.</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Once: the container disposes the narrator under both its registrations (the service and the hosted service).</summary>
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
        using var ticks = new PeriodicTimer(Tick, time);
        try
        {
            // The chat's last lines from before this host started, back in the room before the guests say their first
            // (docs/THIET-KE-QUAN-LY-BOT.md §7.2). It never fails: a read that cannot be made leaves the room empty.
            await room.RestoreChatAsync(stop);
            do
            {
                if (time.GetTimestamp() < Volatile.Read(ref _idleUntil))
                {
                    continue;
                }

                try
                {
                    if (!await StepAsync(stop))
                    {
                        Volatile.Write(ref _idleUntil, time.GetTimestamp() + (long)(IdleEvery.TotalSeconds * time.TimestampFrequency));
                    }
                }
                catch (Exception ex) when (!stop.IsCancellationRequested)
                {
                    if (_failures.TryWrite(out var heldBack))
                    {
                        Log.StepFailed(logger, ex, heldBack);
                    }
                }
            }
            while (await ticks.WaitForNextTickAsync(stop));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The host is disposed.
        }
    }

    /// <summary>One read of the table and what it tells; false when no round plays (<see cref="IdleEvery"/>).</summary>
    private async Task<bool> StepAsync(CancellationToken stop)
    {
        var seen = await database.BackgroundAsync(store.ReadLatestRoundSeenAsync, stop);
        clock.Observe(seen.Clock);
        if (seen.Round is not { } round)
        {
            return false;
        }

        var playing = round.IsLive || seen.Clock <= round.Times.Ends + RouletteSession.StoppedAfter;
        var (phase, starts, end) = RouletteNarration.Shown(round, seen.Clock);
        var previous = _view;
        var newRound = previous is null || previous.Round.Id != round.Id;
        if (!newRound && previous!.Phase == phase)
        {
            // Same phase: what the round's row says now (a status that moved within the phase), the window, the money.
            var view = previous with { Round = round, Starts = starts, End = end };
            if (phase == RoulettePhase.Betting && time.GetElapsedTime(_lastBettingAt) >= BettingEvery)
            {
                _lastBettingAt = time.GetTimestamp();
                // The new bets first: the totals read after them hold every one of them. A cancel changes the totals and adds no bet. With them, the virtual table's frames over by now — its guests' money down by
                // their bets before the seats' money (psm) is read.
                var fresh = await database.BackgroundAsync(token => store.ReadBetsAfterAsync(round.Id, _lastBetId, token), stop);
                var players = await database.BackgroundAsync(token => store.ReadGateTotalsAsync(round.Id, token), stop);
                var virtualBets = shown.Take(round, clock.Now);
                var totals = shown.Totals(players);
                var seats = room.Seats();
                var newBets = RouletteNarration.NewBets([.. _betsPrimed ? fresh : [], .. virtualBets.Guests], [.. seats.Select(seat => seat.PlayerId)], virtualBets.Crowd);
                _betsPrimed = true;
                if (fresh.Count > 0)
                {
                    _lastBetId = fresh[^1].BetId;
                }

                if (!SameTotals(totals, previous.GateTotals) || !newBets.IsEmpty)
                {
                    view = view with { GateTotals = totals };
                    Broadcast(Cc30Wire.TableBetting, RouletteFrames.TableBetting(RouletteRoom.TableId, ++_tableBettingVersion, round.Gn, totals, newBets, seats));
                }

                chatter.Betting(round.Id, newBets);
            }

            if (round.Status is RouletteRoundStatus.Voiding or RouletteRoundStatus.Voided)
            {
                // Refunded while it is held locked (RouletteNarration.Shown): the guests get their stakes back too.
                shown.Refunded(round.Id);
            }

            Volatile.Write(ref _view, view);
            TellSeats();
            if (playing)
            {
                chatter.Tick(round.Id);
            }

            MaybeClose(round, phase);
            return playing;
        }

        if (newRound)
        {
            // A round opened: the game is open again (the switch gates the round-opening statement).
            Volatile.Write(ref _closed, 0);
            _pot = await jackpot.PotAsync(_pot, stop);
            _facts = RouletteNarration.Facts(options, await database.BackgroundAsync(token => store.ReadRoadAsync(RouletteNarration.ResultsRead, token), stop), _pot);
            await SeatAsync(round, stop);
            // Bets made before this host first saw the round (it started in the middle of one) are not told as new.
            _lastBetId = 0;
            _betsPrimed = phase == RoulettePhase.Start;
        }

        if (phase >= RoulettePhase.EndBetting)
        {
            shown.Close(round.Id);
        }

        var gateTotals = phase == RoulettePhase.Start
            ? (IReadOnlyDictionary<int, long>)new Dictionary<int, long>()
            : shown.Totals(await database.BackgroundAsync(token => store.ReadGateTotalsAsync(round.Id, token), stop));
        RouletteRoundWins? wins = null;
        if (phase == RoulettePhase.Finish && round.Status == RouletteRoundStatus.Settled)
        {
            // The players' wins as settled, and the virtual table's on the same number.
            var bets = await database.BackgroundAsync(token => store.ReadRoundBetsAsync(round.Id, token), stop);
            wins = RouletteNarration.Wins(round, bets, [.. room.Seats().Select(seat => seat.PlayerId)], shown.Bets(round.Id));
        }

        var shownJackpot = wins is null ? null : await jackpot.FinishedAsync(round, _pot, stop);
        var next = new RouletteView(round, phase, starts, end, gateTotals, _facts!, wins, Jackpot: shownJackpot);
        var state = TableState(next, clock.NextVersion());
        next = next with { TableVersion = state.Version };
        Volatile.Write(ref _view, next);
        if (phase == RoulettePhase.Betting)
        {
            _tableBettingVersion = 0;
            _lastBettingAt = time.GetTimestamp();
        }

        Broadcast(Cc30Wire.TableState, phase == RoulettePhase.Start ? RouletteFrames.NewRound(state, next.Facts) : RouletteFrames.TableUpdate(state));
        if (wins is not null)
        {
            // Before the read inside it, which may fail: the view already holds this phase, so no later step tells it again.
            chatter.Finished(round.Id, wins);
            shown.Paid(round);
            await FinishAsync(next, stop);
        }
        else if (round.Status is RouletteRoundStatus.Voiding or RouletteRoundStatus.Voided)
        {
            shown.Refunded(round.Id);
        }

        _seatsText = SeatsText(state.Seats, state.PlayerCount);
        _lastSeatsAt = time.GetTimestamp();
        if (playing)
        {
            chatter.Tick(round.Id);
        }

        MaybeClose(round, phase);
        return playing;
    }

    /// <summary>
    /// Phase 4's private frames: the balances read first, the settlement committed, so that each <c>pfe</c> says what the wallet holds — the client shows it
    /// less the win until the ball has landed, and holds its wallet still meanwhile (GameWriter3959.ts:230-245; FinishState3959.ts:76-80). Then the balances
    /// told, AFTER the frames: a wallet told first would show the win before the ball is thrown. A read that fails costs the frames their <c>mn</c>, nothing
    /// else: the bus still brings the balances. The view already holds this phase, so no later step tells it again: nothing here may throw past the frames.
    /// </summary>
    private async Task FinishAsync(RouletteView view, CancellationToken stop)
    {
        var balances = new List<PlayerBalances>();
        try
        {
            foreach (var chunk in room.Players().Chunk(BalancesARead))
            {
                balances.AddRange(await database.BackgroundBalancesAsync(chunk, stop));
            }
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            if (_failures.TryWrite(out var heldBack))
            {
                Log.StepFailed(logger, ex, heldBack);
            }
        }

        var gold = balances.ToDictionary(balance => balance.PlayerId, balance => balance.Gold);
        foreach (var session in room.Sessions())
        {
            var mine = gold.TryGetValue(session.PlayerId, out var money) ? money : (long?)null;
            session.SendVersioned(Cc30Wire.Finish, version => Finish(view, version, session.PlayerId, mine));
        }

        foreach (var balance in balances)
        {
            room.Offer(balance);
            sockets.Tell(balance);
        }
    }

    /// <summary>
    /// The game closed from the operator switch: once the round is over — settled and in phase 4, or refunded — the seated
    /// sockets are pushed 0099 (ServerMaintain), once per round, so the client shows the maintenance notice and leaves; from
    /// then a join or a glt is answered 0099 too. The switch is read off this loop (as Sicbo's narrator).
    /// </summary>
    private void MaybeClose(RouletteRoundRecord round, RoulettePhase phase)
    {
        var over = (phase == RoulettePhase.Finish && round.Status == RouletteRoundStatus.Settled) || round.Status == RouletteRoundStatus.Voided;
        if (!over || _closedToldFor == round.Id || room.PlayerCount == 0)
        {
            return;
        }

        if (!_switch.Known(options.GameId) || _switch.IsOpen(options.GameId))
        {
            return;
        }

        _closedToldFor = round.Id;
        Volatile.Write(ref _closed, 1);
        foreach (var session in room.Sessions())
        {
            session.SendPrivate(Cc30Wire.Error, RouletteFrames.Error(Cc30Wire.ServerMaintain, null));
        }
    }

    /// <summary>The table's frame of a view under <paramref name="version"/>: its seats as the room holds them now, its count now.</summary>
    public RouletteTableState TableState(RouletteView view, long version)
    {
        ArgumentNullException.ThrowIfNull(view);
        return new RouletteTableState(
            RouletteRoom.TableId,
            version,
            view.Round.Gn,
            PlayerCount(),
            room.Seats(),
            (int)view.Phase,
            view.StartsMilliseconds,
            view.EndMilliseconds,
            view.GateTotals);
    }

    /// <summary><c>pfe</c> of a settled view, for one player.</summary>
    public static JsonObject Finish(RouletteView view, long version, long playerId, long? balance)
    {
        ArgumentNullException.ThrowIfNull(view);
        return RouletteFrames.Finish(
            version,
            view.Round.Gn,
            RouletteRoom.TableId,
            view.StartsMilliseconds,
            view.EndMilliseconds,
            RouletteNarration.Result(view.Round),
            view.Wins ?? throw new InvalidOperationException("Only a settled round's phase 4 has its wins."),
            playerId,
            balance,
            view.Jackpot);
    }

    /// <summary><c>psu</c> when the seats or the count changed, at most every <see cref="SeatsEvery"/>.</summary>
    private void TellSeats()
    {
        if (time.GetElapsedTime(_lastSeatsAt) < SeatsEvery)
        {
            return;
        }

        _lastSeatsAt = time.GetTimestamp();
        var seats = room.Seats();
        var count = PlayerCount();
        var text = SeatsText(seats, count);
        if (text != _seatsText)
        {
            _seatsText = text;
            Broadcast(Cc30Wire.PlayerList, RouletteFrames.PlayerList(clock.NextVersion(), seats, count));
        }
    }

    /// <summary><c>cp</c>: the players with a socket here, the virtual table's guests and the audience (<see cref="RouletteCrowd"/>), as Sicbo's.</summary>
    private int PlayerCount() => room.PlayerCount + room.GuestCount + crowd.Audience(time.GetUtcNow());

    /// <summary>
    /// A new round's seats: the players at the table, then the virtual table's guests for the round (<see cref="RouletteVirtualTable.Begin"/>) — the crowd's names read again every
    /// <see cref="RouletteCrowd.RosterEvery"/>. No guest while the virtual table is off. No balance is read: a guest's money is the virtual table's.
    /// </summary>
    private async Task SeatAsync(RouletteRoundRecord round, CancellationToken stop)
    {
        if (crowd.Enabled && (_rosterReadAt is not { } readAt || time.GetElapsedTime(readAt) >= RouletteCrowd.RosterEvery))
        {
            crowd.Know(await database.BackgroundAsync(history.ReadCrowdNamesAsync, stop));
            _rosterReadAt = time.GetTimestamp();
        }

        shown.Begin(round, clock.Now, _facts!.Hot);
    }

    /// <summary>One frame to the table's channel: encoded once (+1), queued to every socket at the table that opened it.</summary>
    private void Broadcast(string eventName, JsonObject data)
    {
        var json = Cc30Envelope.ServerMessageJson(new Cc30ServerMessage(
            Cc30Session.NewId(),
            eventName,
            Cc30Wire.Presence,
            clock.NowMilliseconds,
            RouletteWire.ServiceId,
            Cc30Session.NewId(),
            data,
            Cc30Session.MessageVersion));
        Cc30WireMessage[] group = [.. Cc30Envelope.EncodePlusOne(RouletteRoom.TableNamespace, json)];
        foreach (var session in room.Sessions())
        {
            session.SendTable(group);
        }
    }

    private static string SeatsText(IReadOnlyList<RouletteSeat> seats, int count) =>
        RouletteFrames.Seats(seats) + "|" + count.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static bool SameTotals(IReadOnlyDictionary<int, long> a, IReadOnlyDictionary<int, long> b) =>
        a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out var other) && other == pair.Value);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Roulette's narrator could not read the table; it tries again at the next tick ({HeldBack} more failures since the last line)")]
        public static partial void StepFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Roulette's virtual table is on and the crowd gives game {GameId} no name (Crowd:Uses:{GameId} is not set): the table shows nobody")]
        public static partial void VirtualTableNameless(ILogger logger, short gameId);
    }
}
