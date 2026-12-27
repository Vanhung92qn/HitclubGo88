using System.Text.Json.Nodes;
using Games.RongHo.Ktek;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.RongHo;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.Cc30;
using Platform.Protocol.RongHo.Ktek;

namespace Platform.GameHost.Games.RongHo.Ktek;

/// <summary>
/// Tells the 3919 table what happens to it (docs/cong/go88/HOP-DONG-RONG-HO-3919.md §5) — Baccarat's narrator on this
/// bundle's four phases: every <see cref="Tick"/> it reads the newest round and the database's clock — the database is the
/// truth, whichever host drives the rounds — and:
/// <list type="bullet">
/// <item>a new round: its seats, before its first frame — the five richest at the table, the players here and the virtual
///   table's guests (<see cref="RongHoKtekVirtualTable"/>) alike.</item>
/// <item>a new phase: <c>tsu</c> on the table's channel; phase 0's carries the MD5, the road and the result just finished.</item>
/// <item>🔴 phase 3 twice, because this bundle has no fourth phase: at the reveal each player's <c>pse</c> — the cards, the
///   winning gates and what every box pays — and once the round is SETTLED each player's <c>pfe</c>, whose <c>mn</c> is the
///   wallet after the payout, so the balances are read again BEFORE it goes (contract §5.6).</item>
/// <item>while bets are taken: <c>tbr</c> every <see cref="BettingEvery"/> when bets came in, numbered 1, 2, … within the
///   round: the client goes to panic on a jump (BGT:373-392). The virtual table's bets ride in them with the players': its
///   seated guests' under their ids, its crowd's under "a", its money in <c>tbd</c>; never in a player's own row.</item>
/// <item>the seats or the count changed: <c>psu</c>, at most every <see cref="SeatsEvery"/>; the count is the players with a
///   socket here, the virtual table's guests and the audience (<see cref="RongHoKtekCrowd"/>).</item>
/// <item>the bots' chat (<see cref="RongHoKtekBotChatter"/>): the seated bettors of each <c>tbr</c>, the wins of each
///   <c>pfe</c> — the virtual table's with the players' —, and a tick at every read while a round plays.</item>
/// </list>
/// Nothing is told before the database holds it: no card or key leaves before the round is closed (the frames cannot carry
/// them before it), no wallet before the settlement has committed. A read that fails is tried at the next tick; the clients
/// ask for the state themselves (<c>glt</c>) when a phase's end passes. Its loop ending while the host runs fails the host
/// (<see cref="BackgroundLoops"/>).
/// </summary>
internal sealed partial class RongHoKtekNarrator(
    IRongHoRoundStore store,
    IGameSwitches switches,
    DatabaseWork database,
    RongHoKtekRoom room,
    RongHoKtekCrowd crowd,
    RongHoKtekVirtualTable shown,
    RongHoKtekBotChatter chatter,
    RongHoHistoryStore history,
    Cc30Sockets sockets,
    Cc30Clock clock,
    RongHoOptions options,
    TimeProvider time,
    ILogger<RongHoKtekNarrator> logger) : BackgroundService, IAsyncDisposable
{
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);

    /// <summary>The pace of <c>tbr</c> while bets are taken (Sicbo's live pace, docs/HOP-DONG-SICBO.md §5.3).</summary>
    public static readonly TimeSpan BettingEvery = TimeSpan.FromMilliseconds(400);

    /// <summary>
    /// How often a <c>tbr</c> really goes while bets are taken: at the first tick at least <see cref="BettingEvery"/> after
    /// the last one — every second tick. The virtual table's frames are this long: a <c>tbr</c> tells one
    /// (<see cref="RongHoKtekVirtualPlan"/>).
    /// </summary>
    public static readonly TimeSpan BettingFrame = Tick * Math.Ceiling(BettingEvery / Tick);

    public static readonly TimeSpan SeatsEvery = TimeSpan.FromSeconds(1);

    /// <summary>How often the table is read while no round plays (none yet, or the newest ended long ago: the game switched off).</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(2);

    /// <summary>Players whose balances one read after a settlement asks for (the lobbies' resync reads as many).</summary>
    private const int BalancesARead = 1_000;

    private readonly LogThrottle _failures = new(time, TimeSpan.FromSeconds(10));
    private readonly CancellationTokenSource _stop = new();
    private RongHoKtekView? _view;
    private RongHoKtekTableFacts? _facts;
    private long _factsRoundId;
    private RongHoKtekPhase _factsPhase;
    private long _tableBettingVersion;
    private long _lastBettingAt;
    private long _lastBetId;
    private bool _betsPrimed;
    private string? _seatsText;
    private long _lastSeatsAt;
    private long? _rosterReadAt;
    private long _resultToldFor;
    private long _finishToldFor;
    private Task? _loop;
    private Task? _switching;
    private Task? _supervised;
    private int _disposed;
    private long _idleUntil;
    private long _closedToldFor;
    private int _closed;

    // The game's switch as this host last read it, refreshed every couple of seconds OFF the narrator loop (as Baccarat's).
    private readonly Platform.GameHost.Tables.GameSwitchCache _switch = new(switches, [options.GameId], time, logger);

    /// <summary>The table as it is told now; null before the first round was read. Any thread.</summary>
    public RongHoKtekView? Current => Volatile.Read(ref _view);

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
        _supervised = BackgroundLoops.SuperviseAsync("Rong Ho 3919's narrator", _stop.Token, _loop, _switching);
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

        var playing = round.IsLive || seen.Clock <= round.Times.Ends + RongHoKtekSession.StoppedAfter;
        var (phase, starts, end) = RongHoKtekNarration.Shown(round, seen.Clock);
        var previous = _view;
        var newRound = previous is null || previous.Round.Id != round.Id;

        // 🔴 Phase 3 is told twice: once the cards are out (the round is closed) and again once the money has moved. The
        // second is not a phase change — this bundle has no fourth phase — so it is named here.
        var paying = phase == RongHoKtekPhase.Result && round.Status == RongHoRoundStatus.Settled && _finishToldFor != round.Id;
        if (!newRound && previous!.Phase == phase && !paying)
        {
            return await SamePhaseAsync(round, phase, starts, end, previous, playing, stop);
        }

        await RefreshFactsAsync(round, phase, newRound, stop);
        if (newRound)
        {
            // A round opened: the game is open again (the switch gates the round-opening statement).
            Volatile.Write(ref _closed, 0);
            await SeatAsync(round, stop);
            // Bets made before this host first saw the round (it started in the middle of one) are not told as new.
            _lastBetId = 0;
            _betsPrimed = phase == RongHoKtekPhase.Start;
        }

        if (phase >= RongHoKtekPhase.Locked)
        {
            shown.Close(round.Id);
        }

        var gateTotals = phase == RongHoKtekPhase.Start
            ? (IReadOnlyDictionary<int, long>)new Dictionary<int, long>()
            : shown.Totals(await database.BackgroundAsync(token => store.ReadGateTotalsAsync(round.Id, token), stop));
        RongHoKtekRoundWins? wins = null;
        if (phase == RongHoKtekPhase.Result && round.Status is RongHoRoundStatus.Closed or RongHoRoundStatus.Settled)
        {
            // The players' stakes as the settlement scores them, and the virtual table's on the same cards. A closed round's
            // money has not moved yet: these are what the reveal shows, and the settlement pays exactly them.
            var bets = await database.BackgroundAsync(token => store.ReadRoundBetsAsync(round.Id, token), stop);
            wins = RongHoKtekNarration.Wins(round, bets, [.. room.Seats().Select(seat => seat.PlayerId)], shown.Bets(round.Id));
        }

        if (paying)
        {
            // 🔴 Before the finish frames, not after them: pfe's mn is the wallet AFTER the payout (contract §5.6) and it is
            // read from the table's copy. Read here, where nothing of this phase has been told yet, so a read that fails
            // leaves the whole finish to the next tick.
            await RereadBalancesAsync(stop);
        }

        var next = new RongHoKtekView(round, phase, starts, end, gateTotals, _facts!, wins);
        var state = TableState(next, clock.NextVersion());
        next = next with { TableVersion = state.Version };
        Volatile.Write(ref _view, next);
        if (phase == RongHoKtekPhase.Betting)
        {
            _tableBettingVersion = 0;
            _lastBettingAt = time.GetTimestamp();
        }

        Broadcast(RongHoKtekWire.TableState, TableFrame(next, state));
        if (next.ResultShown && wins is { } told)
        {
            TellResult(next, told, settled: paying);
        }

        if (paying)
        {
            _finishToldFor = round.Id;
            chatter.Finished(round.Id, wins!);
            shown.Paid(round);
        }
        else if (round.Status is RongHoRoundStatus.Voiding or RongHoRoundStatus.Voided)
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

    /// <summary>The same phase as the last tick: the money, the new bets and the seats, each only when it moved.</summary>
    private async Task<bool> SamePhaseAsync(
        RongHoRoundRecord round, RongHoKtekPhase phase, DateTimeOffset starts, DateTimeOffset end, RongHoKtekView previous, bool playing, CancellationToken stop)
    {
        var view = previous with { Round = round, Starts = starts, End = end };
        if (phase == RongHoKtekPhase.Betting && time.GetElapsedTime(_lastBettingAt) >= BettingEvery)
        {
            _lastBettingAt = time.GetTimestamp();
            // The new bets first: the totals read after them hold every one of them. With them, the virtual table's frames
            // over by now — its guests' money down by their bets before the seats' money (psm) is read.
            var fresh = await database.BackgroundAsync(token => store.ReadBetsAfterAsync(round.Id, _lastBetId, token), stop);
            var players = await database.BackgroundAsync(token => store.ReadGateTotalsAsync(round.Id, token), stop);
            var virtualBets = shown.Take(round, clock.Now);
            var totals = shown.Totals(players);
            var seats = room.Seats();
            var newBets = RongHoKtekNarration.NewBets(
                [.. _betsPrimed ? fresh : [], .. virtualBets.Guests], [.. seats.Select(seat => seat.PlayerId)], virtualBets.Crowd);
            _betsPrimed = true;
            if (fresh.Count > 0)
            {
                _lastBetId = fresh[^1].BetId;
            }

            if (!SameTotals(totals, previous.GateTotals) || !newBets.IsEmpty)
            {
                view = view with { GateTotals = totals };
                Broadcast(
                    RongHoKtekWire.TableBetting,
                    RongHoKtekFrames.TableBetting(RongHoKtekWire.TableId, ++_tableBettingVersion, round.Gn, totals, newBets, seats));
            }

            chatter.Betting(round.Id, newBets);
        }

        if (round.Status is RongHoRoundStatus.Voiding or RongHoRoundStatus.Voided)
        {
            // Refunded while it is held locked (RongHoKtekNarration.Shown): the guests get their stakes back too.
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

    /// <summary>
    /// Phase 3's private frames, one a socket: <c>pse</c> at the reveal, <c>pfe</c> once the money has moved. Each carries
    /// the player's own row — its stakes in the round, its wallet as the table holds it — the public result and the key.
    /// </summary>
    private void TellResult(RongHoKtekView view, RongHoKtekRoundWins wins, bool settled)
    {
        if (!settled && _resultToldFor == view.Round.Id)
        {
            return;
        }

        _resultToldFor = view.Round.Id;
        if (RongHoKtekNarration.Reveal(view.Round) is not { } reveal)
        {
            // A round opened without a commitment: this version always publishes one, so there is nothing to reveal and the
            // table frame's public result is all anybody gets.
            return;
        }

        foreach (var member in room.Sessions())
        {
            if (member is not RongHoKtekSession session)
            {
                continue;
            }

            var stakes = wins.Players.TryGetValue(session.PlayerId, out var mine)
                ? mine.Gates.ToDictionary(gate => gate.Gate, gate => gate.Stake)
                : [];
            session.SendResult(view, wins, reveal, stakes, settled);
        }
    }

    /// <summary>
    /// The game closed from the operator switch: once the round is over — settled in phase 3, or refunded — the seated
    /// sockets are pushed 0099 (ServerMaintain), once per round, so the client shows the maintenance notice and leaves; from
    /// then a join or a glt is answered 0099 too. The switch is read off this loop (as Baccarat's narrator).
    /// </summary>
    private void MaybeClose(RongHoRoundRecord round, RongHoKtekPhase phase)
    {
        var over = (phase == RongHoKtekPhase.Result && round.Status == RongHoRoundStatus.Settled) || round.Status == RongHoRoundStatus.Voided;
        if (!over || _closedToldFor == round.Id || room.PlayerCount == 0 || !_switch.ReadClosed(options.GameId))
        {
            return;
        }

        _closedToldFor = round.Id;
        Volatile.Write(ref _closed, 1);
        foreach (var session in room.Sessions())
        {
            session.SendPrivate(RongHoKtekWire.Error, RongHoKtekFrames.Error(RongHoKtekWire.ServerMaintain, null), RongHoKtekWire.ServiceId);
        }
    }

    /// <summary>The table's frame of a view under <paramref name="version"/>: its seats as the room holds them now, its count now.</summary>
    public RongHoKtekTableState TableState(RongHoKtekView view, long version)
    {
        ArgumentNullException.ThrowIfNull(view);
        return new RongHoKtekTableState(
            RongHoKtekWire.TableId,
            version,
            view.Round.Gn,
            PlayerCount(),
            room.Seats(),
            (int)view.Phase,
            view.StartsMilliseconds,
            view.EndMilliseconds,
            view.GateTotals,
            view.Md5);
    }

    /// <summary>
    /// The <c>tsu</c> of a phase: phase 0's carries the rules, the road and the result just finished (<c>lhr</c>, which the
    /// client unshifts onto the road itself); phase 3's the cards and the key for everybody who did not bet; the rest the
    /// table alone.
    /// </summary>
    private static JsonObject TableFrame(RongHoKtekView view, RongHoKtekTableState state)
    {
        if (view.Phase == RongHoKtekPhase.Start)
        {
            var (facts, lastResultType) = RongHoKtekNarration.Opening(view.Facts);
            return RongHoKtekFrames.NewRound(state, facts, lastResultType);
        }

        return view.ResultShown && view.Wins is { } wins && RongHoKtekNarration.Reveal(view.Round) is { } reveal
            ? RongHoKtekFrames.TableResult(state, wins, reveal)
            : RongHoKtekFrames.TableUpdate(state);
    }

    /// <summary>The facts are read again when a round begins and when its cards are shown: the road then has one more round.</summary>
    private async Task RefreshFactsAsync(RongHoRoundRecord round, RongHoKtekPhase phase, bool newRound, CancellationToken stop)
    {
        if (_facts is not null && !newRound && !(phase >= RongHoKtekPhase.Result && _factsPhase < RongHoKtekPhase.Result && _factsRoundId == round.Id))
        {
            return;
        }

        var past = await database.BackgroundAsync(token => store.ReadShownRoundsAsync(RongHoKtekNarration.RoadLength, token), stop);
        _facts = RongHoKtekNarration.Facts(options, past, round.Gn);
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
            Broadcast(RongHoKtekWire.PlayerList, RongHoKtekFrames.PlayerList(clock.NextVersion(), seats, count));
        }
    }

    /// <summary>
    /// <c>cp</c>: the players with a socket here, the virtual table's guests and the audience
    /// (<see cref="RongHoKtekCrowd"/>) — as Baccarat's and Sicbo's, whose live table counted ~1,100 at its peak.
    /// </summary>
    private int PlayerCount() => room.PlayerCount + room.GuestCount + crowd.Audience(time.GetUtcNow());

    /// <summary>
    /// A new round's seats (<see cref="Cc30Table.Seat"/>): the players at the table, then the virtual table's guests for the
    /// round (<see cref="RongHoKtekVirtualTable.Begin"/>) — the crowd's names read again every
    /// <see cref="RongHoKtekCrowd.RosterEvery"/>. No guest while the virtual table is off. No balance is read: a guest's
    /// money is the virtual table's.
    /// </summary>
    private async Task SeatAsync(RongHoRoundRecord round, CancellationToken stop)
    {
        if (crowd.Enabled && (_rosterReadAt is not { } readAt || time.GetElapsedTime(readAt) >= RongHoKtekCrowd.RosterEvery))
        {
            crowd.Know(await database.BackgroundAsync(history.ReadCrowdIdentitiesAsync, stop));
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
            RongHoKtekWire.Presence,
            clock.NowMilliseconds,
            RongHoKtekWire.ServiceId,
            Cc30Session.NewId(),
            data,
            Cc30Session.MessageVersion));
        Cc30WireMessage[] group = [.. Cc30Envelope.EncodePlusOne(RongHoKtekWire.TableNamespace, json)];
        foreach (var session in room.Sessions())
        {
            session.SendTable(group);
        }
    }

    private static string SeatsText(IReadOnlyList<Cc30TableSeat> seats, int count) =>
        RongHoKtekFrames.Seats(seats) + "|" + count.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static bool SameTotals(IReadOnlyDictionary<int, long> a, IReadOnlyDictionary<int, long> b) =>
        a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out var other) && other == pair.Value);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Rong Ho 3919's narrator could not read the table; it tries again at the next tick ({HeldBack} more failures since the last line)")]
        public static partial void StepFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Rong Ho 3919's virtual table is on and the crowd gives game {GameId} no name (Crowd:Uses:{GameId} is not set): the table shows nobody")]
        public static partial void VirtualTableNameless(ILogger logger, short gameId);
    }
}
