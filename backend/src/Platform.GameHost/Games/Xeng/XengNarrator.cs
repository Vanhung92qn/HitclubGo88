using System.Text.Json.Nodes;
using Games.Xeng;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Xeng;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.Cc30;
using Platform.Protocol.Xeng;

namespace Platform.GameHost.Games.Xeng;

/// <summary>
/// Tells the table what happens to it (docs/THIET-KE-XENG.md §4.7) — Roulette's narrator with the light's phase 3: every <see cref="Tick"/> it reads
/// the newest round and the database's clock — the database is the truth, whichever host drives the rounds — and:
/// <list type="bullet">
/// <item>a new round: its seats, before its first frame — the seven richest at the table.</item>
/// <item>a new phase: <c>tsu</c> on the table's channel; phase 0's carries the limits and the history strip. 🔴 Phase 3's — only once the round is
///   closed and the database's clock has passed its reveal — carries the result (<c>r</c>) and where the light stands (<c>p</c>): the first frame
///   with it. Phase 4's — only once the round is settled — carries the result again with its winning gates and the history strip with the round
///   in it; then each player's <c>pfe</c>, and the balances of everybody at the table read again.</item>
/// <item>while bets are taken: <c>tbr</c> every <see cref="BettingEvery"/> when bets came in, numbered 1, 2, … within the round: the client goes to
///   panic on a jump or on another game number (GameState3985.ts:187-199).</item>
/// <item>the seats or the count changed: <c>psu</c>, at most every <see cref="SeatsEvery"/>.</item>
/// </list>
/// Nothing is told before the database holds it: no result leaves before phase 3 (the frames cannot carry it before), no win before the settlement
/// has committed. A read that fails is tried at the next tick; the clients wait a phase's end and one second more before they ask for the state
/// themselves (glt). Its loop ending while the host runs fails the host (<see cref="BackgroundLoops"/>).
/// </summary>
internal sealed partial class XengNarrator(
    IXengRoundStore store,
    IGameSwitches switches,
    DatabaseWork database,
    XengRoom room,
    XengCrowd crowd,
    XengVirtualTable shown,
    XengBotChatter chatter,
    XengHistoryStore history,
    Cc30Sockets sockets,
    Cc30Clock clock,
    XengOptions options,
    TimeProvider time,
    ILogger<XengNarrator> logger) : BackgroundService, IAsyncDisposable
{
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);

    /// <summary>The pace of <c>tbr</c> while bets are taken (Sicbo's live pace, docs/HOP-DONG-SICBO.md §5.3).</summary>
    public static readonly TimeSpan BettingEvery = TimeSpan.FromMilliseconds(400);

    /// <summary>
    /// How often a <c>tbr</c> really goes while bets are taken: at the first tick at least <see cref="BettingEvery"/> after the last one — every second tick. The
    /// virtual table's frames are this long: a <c>tbr</c> tells one (<see cref="XengVirtualPlan"/>).
    /// </summary>
    public static readonly TimeSpan BettingFrame = Tick * Math.Ceiling(BettingEvery / Tick);

    public static readonly TimeSpan SeatsEvery = TimeSpan.FromSeconds(1);

    /// <summary>How often the table is read while no round plays (none yet, or the newest ended long ago: the game switched off).</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(2);

    /// <summary>Players whose balances one read after a settlement asks for (the lobbies' resync reads as many).</summary>
    private const int BalancesARead = 1_000;

    private readonly LogThrottle _failures = new(time, TimeSpan.FromSeconds(10));
    private readonly CancellationTokenSource _stop = new();
    private XengView? _view;
    private XengTableFacts? _facts;
    private int _restCell = 1;
    private long _tableBettingVersion;
    private long _lastBettingAt;
    private long _lastBetId;
    private bool _betsPrimed;
    private string? _seatsText;
    private long _lastSeatsAt;
    private long? _rosterReadAt;
    private Task? _loop;
    private Task? _switching;
    private Task? _supervised;
    private int _disposed;
    private long _idleUntil;
    private long _closedToldFor;
    private int _closed;

    // The game's switch as this host last read it, refreshed every couple of seconds OFF the narrator loop (as Roulette's).
    private readonly Platform.GameHost.Tables.GameSwitchCache _switch = new(switches, [options.GameId], time, logger);

    /// <summary>The table as it is told now; null before the first round was read. Any thread.</summary>
    public XengView? Current => Volatile.Read(ref _view);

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
        _supervised = BackgroundLoops.SuperviseAsync("Xeng's narrator", _stop.Token, _loop, _switching);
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
                        if (DatabaseWork.IsTransient(ex))
                        {
                            Log.StepUnavailable(logger, DatabaseWork.Describe(ex), heldBack);
                        }
                        else
                        {
                            Log.StepFailed(logger, ex, heldBack);
                        }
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

        var playing = round.IsLive || seen.Clock <= round.Times.Ends + XengSession.StoppedAfter;
        var (phase, starts, end) = XengNarration.Shown(round, seen.Clock);
        var previous = _view;
        var newRound = previous is null || previous.Round.Id != round.Id;
        if (!newRound && previous!.Phase == phase)
        {
            // Same phase: what the round's row says now (a status that moved within the phase), the window, the money.
            var view = previous with { Round = round, Starts = starts, End = end };
            if (phase == XengPhase.Betting && time.GetElapsedTime(_lastBettingAt) >= BettingEvery)
            {
                _lastBettingAt = time.GetTimestamp();
                // The new bets first: the totals read after them hold every one of them. With them, the virtual table's frames over by now — its guests'
                // money down by their bets before the seats' money (psm) is read.
                var fresh = await database.BackgroundAsync(token => store.ReadBetsAfterAsync(round.Id, _lastBetId, token), stop);
                var players = await database.BackgroundAsync(token => store.ReadGateTotalsAsync(round.Id, token), stop);
                var virtualBets = shown.Take(round, clock.Now);
                var totals = shown.Totals(players);
                var seats = room.Seats();
                var newBets = XengNarration.NewBets([.. _betsPrimed ? fresh : [], .. virtualBets.Guests], [.. seats.Select(seat => seat.PlayerId)], virtualBets.Crowd);
                _betsPrimed = true;
                if (fresh.Count > 0)
                {
                    _lastBetId = fresh[^1].BetId;
                }

                if (!SameTotals(totals, previous.GateTotals) || !newBets.IsEmpty)
                {
                    view = view with { GateTotals = totals };
                    Broadcast(Cc30Wire.TableBetting, XengFrames.TableBetting(XengRoom.TableId, ++_tableBettingVersion, round.Gn, totals, newBets, seats));
                }

                chatter.Betting(round.Id, newBets);
            }

            if (round.Status is XengRoundStatus.Voiding or XengRoundStatus.Voided)
            {
                // Refunded while it is held locked (XengNarration.Shown): the guests get their stakes back too.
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
            // A round opened: the game is open again (the switch gates the round-opening statement). Its facts, and where the light stands: where the
            // last settled round left it.
            Volatile.Write(ref _closed, 0);
            var results = await database.BackgroundAsync(token => store.ReadResultsAsync(XengWire.RoadLength, token), stop);
            _facts = XengNarration.Facts(options, results);
            // A round this host first sees settled (it started in the middle of phase 4) is the newest of them itself.
            _restCell = XengNarration.RestCell(round.Status == XengRoundStatus.Settled ? [.. results.Skip(1)] : results);
            await SeatAsync(round, stop);
            // Bets made before this host first saw the round (it started in the middle of one) are not told as new.
            _lastBetId = 0;
            _betsPrimed = phase == XengPhase.Start;
        }

        if (phase >= XengPhase.EndBetting)
        {
            shown.Close(round.Id);
        }

        var gateTotals = phase == XengPhase.Start
            ? (IReadOnlyDictionary<int, long>)new Dictionary<int, long>()
            : shown.Totals(await database.BackgroundAsync(token => store.ReadGateTotalsAsync(round.Id, token), stop));
        XengShown? result = phase >= XengPhase.ShowResult ? XengNarration.Result(round, _restCell) : null;
        XengRoundWins? wins = null;
        if (phase == XengPhase.Finish && round.Status == XengRoundStatus.Settled)
        {
            // The players' wins as settled, the virtual table's on the same result — its guests named as they sit —, and the history strip with this round in it.
            var bets = await database.BackgroundAsync(token => store.ReadRoundBetsAsync(round.Id, token), stop);
            var names = new Dictionary<long, string>(await database.BackgroundAsync(token => history.ReadRoundNamesAsync(round.Id, token), stop));
            foreach (var guest in room.Guests())
            {
                names.TryAdd(guest.PlayerId, guest.DisplayName);
            }

            wins = XengNarration.Wins(round, bets, [.. room.Seats().Select(seat => seat.PlayerId)], names, shown.Bets(round.Id));
            var road = await database.BackgroundAsync(token => store.ReadResultsAsync(XengWire.RoadLength, token), stop);
            _facts = _facts! with { Road = XengNarration.Road(road) };
        }

        var next = new XengView(round, phase, starts, end, gateTotals, _facts!, result, wins);
        var state = TableState(next, clock.NextVersion());
        next = next with { TableVersion = state.Version };
        Volatile.Write(ref _view, next);
        if (phase == XengPhase.Betting)
        {
            _tableBettingVersion = 0;
            _lastBettingAt = time.GetTimestamp();
        }

        Broadcast(Cc30Wire.TableState, TableFrame(next, state));
        if (wins is not null)
        {
            // Before the read inside it, which may fail: the view already holds this phase, so no later step tells it again.
            chatter.Finished(round.Id, wins);
            shown.Paid(round);
            await FinishAsync(next, stop);
        }
        else if (round.Status is XengRoundStatus.Voiding or XengRoundStatus.Voided)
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
    /// A new round's seats: the players at the table, then the virtual table's guests for the round (<see cref="XengVirtualTable.Begin"/>) — the crowd's names read
    /// again every <see cref="XengCrowd.RosterEvery"/>. No guest while the virtual table is off. No balance is read: a guest's money is the virtual table's.
    /// </summary>
    private async Task SeatAsync(XengRoundRecord round, CancellationToken stop)
    {
        if (crowd.Enabled && (_rosterReadAt is not { } readAt || time.GetElapsedTime(readAt) >= XengCrowd.RosterEvery))
        {
            crowd.Know(await database.BackgroundAsync(history.ReadCrowdNamesAsync, stop));
            _rosterReadAt = time.GetTimestamp();
        }

        shown.Begin(round, clock.Now);
    }

    /// <summary>
    /// The <c>tsu</c> of a new phase: phase 0's with the limits and the history strip; phase 3's with the result and where the light stands; phase 4's with
    /// the result, its winning gates and the history strip with the round in it (GameWriter3985.ts:318-331).
    /// </summary>
    private static JsonObject TableFrame(XengView view, XengTableState state)
    {
        if (view.Phase == XengPhase.Start)
        {
            return XengFrames.NewRound(state, view.Facts);
        }

        var frame = XengFrames.TableUpdate(state, view.Result);
        if (view.Phase == XengPhase.Finish)
        {
            frame["rh"] = XengFrames.Road(view.Facts.Road);
        }

        return frame;
    }

    /// <summary>
    /// Phase 4's private frames: the balances read first, the settlement committed, so that each <c>pfe</c> goes before the wallet that holds the win —
    /// the client holds its wallet still meanwhile. Then the balances told, AFTER the frames. A read that fails costs the frames nothing: the bus still
    /// brings the balances. The view already holds this phase, so no later step tells it again: nothing here may throw past the frames.
    /// </summary>
    private async Task FinishAsync(XengView view, CancellationToken stop)
    {
        foreach (var session in room.Sessions())
        {
            session.SendVersioned(Cc30Wire.Finish, version => Finish(view, version, session.PlayerId));
        }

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

        foreach (var balance in balances)
        {
            room.Offer(balance);
            sockets.Tell(balance);
        }
    }

    /// <summary>
    /// The game closed from the operator switch: once the round is over — settled and in phase 4, or refunded — the seated sockets are pushed 0099
    /// (ServerMaintain), once per round, so the client shows the maintenance notice and leaves; from then a join or a glt is answered 0099 too. The switch
    /// is read off this loop (as Roulette's narrator).
    /// </summary>
    private void MaybeClose(XengRoundRecord round, XengPhase phase)
    {
        var over = (phase == XengPhase.Finish && round.Status == XengRoundStatus.Settled) || round.Status == XengRoundStatus.Voided;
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
            session.SendPrivate(Cc30Wire.Error, XengFrames.Error(Cc30Wire.ServerMaintain, null));
        }
    }

    /// <summary>The table's frame of a view under <paramref name="version"/>: its seats as the room holds them now, its count now.</summary>
    public XengTableState TableState(XengView view, long version)
    {
        ArgumentNullException.ThrowIfNull(view);
        return new XengTableState(
            XengRoom.TableId,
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
    public static JsonObject Finish(XengView view, long version, long playerId)
    {
        ArgumentNullException.ThrowIfNull(view);
        return XengFrames.Finish(
            version,
            view.Round.Gn,
            XengRoom.TableId,
            view.StartsMilliseconds,
            view.EndMilliseconds,
            view.Result ?? throw new InvalidOperationException("Only a settled round's phase 4 has its result."),
            view.Wins ?? throw new InvalidOperationException("Only a settled round's phase 4 has its wins."),
            playerId);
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
            Broadcast(Cc30Wire.PlayerList, XengFrames.PlayerList(clock.NextVersion(), seats, count));
        }
    }

    /// <summary><c>cp</c>: the players with a socket here, the virtual table's guests and the audience (<see cref="XengCrowd"/>), as Roulette's.</summary>
    private int PlayerCount() => room.PlayerCount + room.GuestCount + crowd.Audience(time.GetUtcNow());

    /// <summary>One frame to the table's channel: encoded once (+1), queued to every socket at the table that opened it.</summary>
    private void Broadcast(string eventName, JsonObject data)
    {
        var json = Cc30Envelope.ServerMessageJson(new Cc30ServerMessage(
            Cc30Session.NewId(),
            eventName,
            Cc30Wire.Presence,
            clock.NowMilliseconds,
            XengWire.ServiceId,
            Cc30Session.NewId(),
            data,
            Cc30Session.MessageVersion));
        Cc30WireMessage[] group = [.. Cc30Envelope.EncodePlusOne(XengRoom.TableNamespace, json)];
        foreach (var session in room.Sessions())
        {
            session.SendTable(group);
        }
    }

    private static string SeatsText(IReadOnlyList<XengSeat> seats, int count) =>
        XengFrames.Seats(seats) + "|" + count.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static bool SameTotals(IReadOnlyDictionary<int, long> a, IReadOnlyDictionary<int, long> b) =>
        a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out var other) && other == pair.Value);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "Xeng's narrator could not read the table; it tries again at the next tick ({HeldBack} more failures since the last line)")]
        public static partial void StepFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Xeng's narrator could not reach the database ({Reason}); it tries again at the next tick ({HeldBack} more failures since the last line)")]
        public static partial void StepUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Xeng's virtual table is on and the crowd gives game {GameId} no name (Crowd:Uses:{GameId} is not set): the table shows nobody")]
        public static partial void VirtualTableNameless(ILogger logger, short gameId);
    }
}
