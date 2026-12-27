using System.Text.Json.Nodes;
using Games.Baccarat;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Baccarat;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.Baccarat;
using Platform.Protocol.Cc30;

namespace Platform.GameHost.Games.Baccarat;

/// <summary>
/// Tells the table what happens to it (docs/THIET-KE-BACCARAT.md §4.8) — Sicbo's narrator: every <see cref="Tick"/> it reads
/// the newest round and the database's clock — the database is the truth, whichever host drives the rounds — and:
/// <list type="bullet">
/// <item>a new round: its seats, before its first frame — the seven richest at the table, the players here and the virtual
///   table's guests (<see cref="BaccaratVirtualTable"/>, §4.12) alike.</item>
/// <item>a new phase: <c>tsu</c> on the table's channel; phase 0's carries the MD5 and the road. Phase 3: each player's
///   <c>pse</c> — the coup, read again at phase 3, so a coup a lever laid at the close is the one told. Phase 4 — only once
///   the round is settled — each player's <c>pfe</c>, and the balances of everybody at the table read again.</item>
/// <item>while bets are taken: <c>tbr</c> every <see cref="BettingEvery"/> when bets came in, numbered 1, 2, … within the
///   round: the client goes to panic on a jump (BTGameStateTable.ts:226-245). The virtual table's bets ride in them with the
///   players': its seated guests' under their ids, its crowd's under "a", its money in <c>tbd</c>; never in a player's own row.</item>
/// <item>the seats or the count changed: <c>psu</c>, at most every <see cref="SeatsEvery"/>; the count is the players with a
///   socket here, the virtual table's guests and the audience (<see cref="BaccaratCrowd"/>).</item>
/// <item>the bots' chat (<see cref="BaccaratBotChatter"/>): the seated bettors of each <c>tbr</c>, the wins of each <c>pfe</c>
///   — the virtual table's with the players' —, and a tick at every read while a round plays.</item>
/// </list>
/// Nothing is told before the database holds it: no card, key or phase-3 end leaves before phase 3 (the frames cannot carry
/// them before it), no win before the settlement has committed. A read that fails is tried at the next tick; the clients
/// wait a phase's end and one second more before they ask for the state themselves (glt). Its loop ending while the host
/// runs fails the host (<see cref="BackgroundLoops"/>).
/// </summary>
internal sealed partial class BaccaratNarrator(
    IBaccaratRoundStore store,
    IGameSwitches switches,
    DatabaseWork database,
    BaccaratRoom room,
    BaccaratCrowd crowd,
    BaccaratVirtualTable shown,
    BaccaratBotChatter chatter,
    BaccaratHistoryStore history,
    Cc30Sockets sockets,
    Cc30Clock clock,
    BaccaratOptions options,
    TimeProvider time,
    ILogger<BaccaratNarrator> logger) : BackgroundService, IAsyncDisposable
{
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);

    /// <summary>The pace of <c>tbr</c> while bets are taken (Sicbo's live pace, docs/HOP-DONG-SICBO.md §5.3).</summary>
    public static readonly TimeSpan BettingEvery = TimeSpan.FromMilliseconds(400);

    /// <summary>
    /// How often a <c>tbr</c> really goes while bets are taken: at the first tick at least <see cref="BettingEvery"/> after the
    /// last one — every second tick. The virtual table's frames are this long: a <c>tbr</c> tells one (BaccaratVirtualPlan).
    /// </summary>
    public static readonly TimeSpan BettingFrame = Tick * Math.Ceiling(BettingEvery / Tick);

    public static readonly TimeSpan SeatsEvery = TimeSpan.FromSeconds(1);

    /// <summary>How often the table is read while no round plays (none yet, or the newest ended long ago: the game switched off).</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(2);

    /// <summary>Players whose balances one read after a settlement asks for (the lobbies' resync reads as many).</summary>
    private const int BalancesARead = 1_000;

    private readonly LogThrottle _failures = new(time, TimeSpan.FromSeconds(10));
    private readonly CancellationTokenSource _stop = new();
    private BaccaratView? _view;
    private BaccaratTableFacts? _facts;
    private long _factsRoundId;
    private BaccaratPhase _factsPhase;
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

    // The game's switch as this host last read it, refreshed every couple of seconds OFF the narrator loop (as Sicbo's).
    private readonly Platform.GameHost.Tables.GameSwitchCache _switch = new(switches, [options.GameId], time, logger);

    /// <summary>The table as it is told now; null before the first round was read. Any thread.</summary>
    public BaccaratView? Current => Volatile.Read(ref _view);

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
        _supervised = BackgroundLoops.SuperviseAsync("Baccarat's narrator", _stop.Token, _loop, _switching);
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

        var playing = round.IsLive || seen.Clock <= round.Times.Ends + BaccaratSession.StoppedAfter;
        var (phase, starts, end) = BaccaratNarration.Shown(round, seen.Clock);
        var previous = _view;
        var newRound = previous is null || previous.Round.Id != round.Id;
        if (!newRound && previous!.Phase == phase)
        {
            // Same phase: what the round's row says now (a status that moved within the phase), the window, the money.
            var view = previous with { Round = round, Starts = starts, End = end };
            if (phase == BaccaratPhase.Betting && time.GetElapsedTime(_lastBettingAt) >= BettingEvery)
            {
                _lastBettingAt = time.GetTimestamp();
                // The new bets first: the totals read after them hold every one of them. With them, the virtual table's frames
                // over by now — its guests' money down by their bets before the seats' money (psm) is read.
                var fresh = await database.BackgroundAsync(token => store.ReadBetsAfterAsync(round.Id, _lastBetId, token), stop);
                var players = await database.BackgroundAsync(token => store.ReadGateTotalsAsync(round.Id, token), stop);
                var virtualBets = shown.Take(round, clock.Now);
                var totals = shown.Totals(players);
                var seats = room.Seats();
                var newBets = BaccaratNarration.NewBets(
                    [.. _betsPrimed ? fresh : [], .. virtualBets.Guests], [.. seats.Select(seat => seat.PlayerId)], virtualBets.Crowd);
                _betsPrimed = true;
                if (fresh.Count > 0)
                {
                    _lastBetId = fresh[^1].BetId;
                }

                if (!SameTotals(totals, previous.GateTotals) || !newBets.IsEmpty)
                {
                    view = view with { GateTotals = totals };
                    Broadcast(Cc30Wire.TableBetting, BaccaratFrames.TableBetting(BaccaratWire.TableId, ++_tableBettingVersion, round.Gn, totals, newBets, seats));
                }

                chatter.Betting(round.Id, newBets);
            }

            if (round.Status is BaccaratRoundStatus.Voiding or BaccaratRoundStatus.Voided)
            {
                // Refunded while it is held locked (BaccaratNarration.Shown): the guests get their stakes back too.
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

        await RefreshFactsAsync(round, phase, newRound, stop);
        if (newRound)
        {
            // A round opened: the game is open again (the switch gates the round-opening statement).
            Volatile.Write(ref _closed, 0);
            await SeatAsync(round, stop);
            // Bets made before this host first saw the round (it started in the middle of one) are not told as new.
            _lastBetId = 0;
            _betsPrimed = phase == BaccaratPhase.Start;
        }

        if (phase >= BaccaratPhase.EndBetting)
        {
            shown.Close(round.Id);
        }

        var gateTotals = phase == BaccaratPhase.Start
            ? (IReadOnlyDictionary<int, long>)new Dictionary<int, long>()
            : shown.Totals(await database.BackgroundAsync(token => store.ReadGateTotalsAsync(round.Id, token), stop));
        BaccaratRoundWins? wins = null;
        if (phase == BaccaratPhase.Finish && round.Status == BaccaratRoundStatus.Settled)
        {
            // The players' wins as settled, and the virtual table's on the same coup.
            var bets = await database.BackgroundAsync(token => store.ReadRoundBetsAsync(round.Id, token), stop);
            wins = BaccaratNarration.Wins(round, bets, [.. room.Seats().Select(seat => seat.PlayerId)], options.Paytable, shown.Bets(round.Id));
        }

        var next = new BaccaratView(round, phase, starts, end, gateTotals, _facts!, wins);
        var state = TableState(next, clock.NextVersion());
        next = next with { TableVersion = state.Version };
        Volatile.Write(ref _view, next);
        if (phase == BaccaratPhase.Betting)
        {
            _tableBettingVersion = 0;
            _lastBettingAt = time.GetTimestamp();
        }

        Broadcast(Cc30Wire.TableState, phase == BaccaratPhase.Start ? BaccaratFrames.NewRound(state, next.Facts) : BaccaratFrames.TableUpdate(state));
        if (phase == BaccaratPhase.ShowResult && next.ResultShown)
        {
            foreach (var session in room.Sessions())
            {
                session.SendVersioned(Cc30Wire.ShowResult, version => ShowResult(next, version));
            }
        }

        if (wins is not null)
        {
            foreach (var session in room.Sessions())
            {
                session.SendVersioned(Cc30Wire.Finish, version => Finish(next, version, session.PlayerId));
            }

            // Before the read below, which may fail: the view already holds this phase, so no later step tells it again.
            chatter.Finished(round.Id, wins);
            shown.Paid(round);
            await RereadBalancesAsync(stop);
        }
        else if (round.Status is BaccaratRoundStatus.Voiding or BaccaratRoundStatus.Voided)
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
    /// The game closed from the operator switch: once the round is over — settled and in phase 4, or refunded — the seated
    /// sockets are pushed 0099 (ServerMaintain), once per round, so the client shows the maintenance notice and leaves; from
    /// then a join or a glt is answered 0099 too. The switch is read off this loop (as Sicbo's narrator).
    /// </summary>
    private void MaybeClose(BaccaratRoundRecord round, BaccaratPhase phase)
    {
        var over = (phase == BaccaratPhase.Finish && round.Status == BaccaratRoundStatus.Settled) || round.Status == BaccaratRoundStatus.Voided;
        if (!over || _closedToldFor == round.Id || room.PlayerCount == 0)
        {
            return;
        }

        if (!_switch.ReadClosed(options.GameId))
        {
            return;
        }

        _closedToldFor = round.Id;
        Volatile.Write(ref _closed, 1);
        foreach (var session in room.Sessions())
        {
            session.SendPrivate(Cc30Wire.Error, BaccaratFrames.Error(Cc30Wire.ServerMaintain, null), BaccaratWire.ServiceId);
        }
    }

    /// <summary>The table's frame of a view under <paramref name="version"/>: its seats as the room holds them now, its count now.</summary>
    public BaccaratTableState TableState(BaccaratView view, long version)
    {
        ArgumentNullException.ThrowIfNull(view);
        return new BaccaratTableState(
            BaccaratWire.TableId,
            version,
            view.Round.Gn,
            PlayerCount(),
            room.Seats(),
            (int)view.Phase,
            view.StartsMilliseconds,
            view.EndMilliseconds,
            view.GateTotals,
            view.Round.Md5);
    }

    /// <summary><c>pse</c> of a view whose coup is shown.</summary>
    public static JsonObject ShowResult(BaccaratView view, long version)
    {
        ArgumentNullException.ThrowIfNull(view);
        var times = view.Round.Times;
        return BaccaratFrames.ShowResult(
            version,
            view.Round.Gn,
            times.Reveals.ToUnixTimeMilliseconds(),
            Math.Max(times.Settles.ToUnixTimeMilliseconds(), view.Phase == BaccaratPhase.ShowResult ? view.EndMilliseconds : 0),
            BaccaratNarration.Reveal(view.Round));
    }

    /// <summary><c>pfe</c> of a settled view, for one player.</summary>
    public static JsonObject Finish(BaccaratView view, long version, long playerId)
    {
        ArgumentNullException.ThrowIfNull(view);
        return BaccaratFrames.Finish(
            version,
            view.Round.Gn,
            BaccaratWire.TableId,
            view.StartsMilliseconds,
            view.EndMilliseconds,
            BaccaratNarration.Reveal(view.Round),
            view.Wins ?? throw new InvalidOperationException("Only a settled round's phase 4 has its wins."),
            playerId);
    }

    /// <summary>The facts are read again when a round begins and when its coup is shown: the road then has one more round.</summary>
    private async Task RefreshFactsAsync(BaccaratRoundRecord round, BaccaratPhase phase, bool newRound, CancellationToken stop)
    {
        if (_facts is not null && !newRound && !(phase >= BaccaratPhase.ShowResult && _factsPhase < BaccaratPhase.ShowResult && _factsRoundId == round.Id))
        {
            return;
        }

        var shown = await database.BackgroundAsync(token => store.ReadShownRoundsAsync(BaccaratNarration.RoadLength, token), stop);
        _facts = BaccaratNarration.Facts(options, shown);
        _factsRoundId = round.Id;
        _factsPhase = phase;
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
            Broadcast(Cc30Wire.PlayerList, BaccaratFrames.PlayerList(clock.NextVersion(), seats, count));
        }
    }

    /// <summary>
    /// <c>cp</c>: the players with a socket here, the virtual table's guests and the audience (<see cref="BaccaratCrowd"/>) — as
    /// Sicbo's, whose live table counted ~1,100 at its peak.
    /// </summary>
    private int PlayerCount() => room.PlayerCount + room.GuestCount + crowd.Audience(time.GetUtcNow());

    /// <summary>
    /// A new round's seats (<see cref="BaccaratRoom.Seat"/>): the players at the table, then the virtual table's guests for the
    /// round (<see cref="BaccaratVirtualTable.Begin"/>) — the crowd's names read again every <see cref="BaccaratCrowd.RosterEvery"/>.
    /// No guest while the virtual table is off. No balance is read: a guest's money is the virtual table's.
    /// </summary>
    private async Task SeatAsync(BaccaratRoundRecord round, CancellationToken stop)
    {
        if (crowd.Enabled && (_rosterReadAt is not { } readAt || time.GetElapsedTime(readAt) >= BaccaratCrowd.RosterEvery))
        {
            crowd.Know(await database.BackgroundAsync(history.ReadCrowdNamesAsync, stop));
            _rosterReadAt = time.GetTimestamp();
        }

        shown.Begin(round, clock.Now);
    }

    /// <summary>After a settlement every balance at the table moved or may have: read again, newer ones told (as the bus would).</summary>
    private async Task RereadBalancesAsync(CancellationToken stop)
    {
        foreach (var chunk in room.Players().Chunk(BalancesARead))
        {
            foreach (var balances in await database.BackgroundBalancesAsync(chunk, stop))
            {
                room.Offer(balances);
                sockets.Tell(balances);
            }
        }
    }

    /// <summary>One frame to the table's channel: encoded once (+1), queued to every socket at the table that opened it.</summary>
    private void Broadcast(string eventName, JsonObject data)
    {
        var json = Cc30Envelope.ServerMessageJson(new Cc30ServerMessage(
            Cc30Session.NewId(),
            eventName,
            Cc30Wire.Presence,
            clock.NowMilliseconds,
            BaccaratWire.ServiceId,
            Cc30Session.NewId(),
            data,
            Cc30Session.MessageVersion));
        Cc30WireMessage[] group = [.. Cc30Envelope.EncodePlusOne(BaccaratWire.TableNamespace, json)];
        foreach (var session in room.Sessions())
        {
            session.SendTable(group);
        }
    }

    private static string SeatsText(IReadOnlyList<Cc30TableSeat> seats, int count) =>
        BaccaratFrames.Seats(seats) + "|" + count.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static bool SameTotals(IReadOnlyDictionary<int, long> a, IReadOnlyDictionary<int, long> b) =>
        a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out var other) && other == pair.Value);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Baccarat's narrator could not read the table; it tries again at the next tick ({HeldBack} more failures since the last line)")]
        public static partial void StepFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Baccarat's virtual table is on and the crowd gives game {GameId} no name (Crowd:Uses:{GameId} is not set): the table shows nobody")]
        public static partial void VirtualTableNameless(ILogger logger, short gameId);
    }
}
