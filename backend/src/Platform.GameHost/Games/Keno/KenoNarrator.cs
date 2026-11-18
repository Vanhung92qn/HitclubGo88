using System.Text.Json.Nodes;
using Games.Keno;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Keno;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.Cc30;
using Platform.Protocol.Keno;

namespace Platform.GameHost.Games.Keno;

/// <summary>
/// Tells the table what happens to it (docs/THIET-KE-KENO.md §4.8) — Roulette's narrator with Baccarat's phase 3: every <see cref="Tick"/> it reads
/// the newest round and the database's clock — the database is the truth, whichever host drives the rounds — and:
/// <list type="bullet">
/// <item>a new round: its seats, before its first frame — the seven richest players at the table.</item>
/// <item>a new phase: <c>tsu</c> on the table's channel; phase 0's carries the rules, the road, the last result, hot and cold and the empty ticket
///   boxes. Phase 3 — only once the round is closed AND its reveal time has come — each player's <c>pse</c>, the first frame with the balls, with
///   the player's own tickets marked. Phase 4 — only once the round is settled — each player's <c>pfe</c> with the wins, and the balances of
///   everybody at the table read again.</item>
/// <item>while bets are taken: <c>tbr</c> every <see cref="BettingEvery"/> when side bets came in or the tickets changed the "soi số" boxes,
///   numbered 1, 2, … within the round: the client goes to panic on a jump (BTGameStateTable.ts:226-245).</item>
/// <item>the seats or the count changed: <c>psu</c>, at most every <see cref="SeatsEvery"/>.</item>
/// </list>
/// Nothing is told before the database holds it: no ball leaves before phase 3 (the frames cannot carry them before, and phase 3 is never shown
/// before the reveal time on the database's clock), no win before the settlement has committed. A read that fails is tried at the next tick; the
/// clients wait a phase's end and one second more before they ask for the state themselves (glt). Its loop ending while the host runs fails the
/// host (<see cref="BackgroundLoops"/>).
/// </summary>
internal sealed partial class KenoNarrator(
    IKenoRoundStore store,
    IGameSwitches switches,
    DatabaseWork database,
    KenoRoom room,
    KenoCrowd crowd,
    KenoVirtualTable shown,
    KenoBotChatter chatter,
    KenoHistoryStore history,
    KenoJackpot jackpot,
    Cc30Sockets sockets,
    Cc30Clock clock,
    KenoOptions options,
    TimeProvider time,
    ILogger<KenoNarrator> logger) : BackgroundService, IAsyncDisposable
{
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);

    /// <summary>The pace of <c>tbr</c> while bets are taken (Sicbo's live pace, docs/HOP-DONG-SICBO.md §5.3).</summary>
    public static readonly TimeSpan BettingEvery = TimeSpan.FromMilliseconds(400);

    public static readonly TimeSpan SeatsEvery = TimeSpan.FromSeconds(1);

    /// <summary>How often the table is read while no round plays (none yet, or the newest ended long ago: the game switched off).</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(2);

    /// <summary>Players whose balances one read after a settlement asks for (the lobbies' resync reads as many).</summary>
    private const int BalancesARead = 1_000;

    private readonly LogThrottle _failures = new(time, TimeSpan.FromSeconds(10));
    private readonly CancellationTokenSource _stop = new();
    private KenoView? _view;
    private KenoTableFacts? _facts;
    private IReadOnlyList<KenoTicketBoardLine> _board = KenoNarration.Board([]);
    private string? _boardText;
    private long _tableBettingVersion;
    private long _lastBettingAt;
    private long _lastBetId;
    private bool _betsPrimed;
    private string? _seatsText;
    private long _lastSeatsAt;
    private Task? _loop;
    private Task? _switching;
    private Task? _supervised;
    private int _disposed;
    private long _idleUntil;
    private long _closedToldFor;
    private int _closed;
    private long? _rosterReadAt;

    // The jackpots' meters as last told: read when a round begins and once it is paid — never in between, so a pop is not given away by a meter
    // dropping before its balls fall. Null while the jackpots are off.
    private KenoJackpotMeters? _meters;

    // The game's switch as this host last read it, refreshed every couple of seconds OFF the narrator loop (as Sicbo's).
    private readonly Platform.GameHost.Tables.GameSwitchCache _switch = new(switches, [options.GameId], time, logger);

    /// <summary>The table as it is told now; null before the first round was read. Any thread.</summary>
    public KenoView? Current => Volatile.Read(ref _view);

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
        _supervised = BackgroundLoops.SuperviseAsync("Keno's narrator", _stop.Token, _loop, _switching);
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

        var playing = round.IsLive || seen.Clock <= round.Times.Ends + KenoSession.StoppedAfter;
        var (phase, starts, end) = KenoNarration.Shown(round, seen.Clock);
        var previous = _view;
        var newRound = previous is null || previous.Round.Id != round.Id;
        if (!newRound && previous!.Phase == phase)
        {
            // Same phase: what the round's row says now (a status that moved within the phase), the window, the money, the ticket boxes.
            var view = previous with { Round = round, Starts = starts, End = end };
            if (phase == KenoPhase.Betting && time.GetElapsedTime(_lastBettingAt) >= BettingEvery)
            {
                _lastBettingAt = time.GetTimestamp();
                // The new bets first: the totals read after them hold every one of them. With them, the virtual table's frames over by now — its
                // guests' money down by their bets before the seats' money (psm) is read, its crowd's tickets onto the boxes.
                var fresh = await database.BackgroundAsync(token => store.ReadBetsAfterAsync(round.Id, _lastBetId, token), stop);
                var players = await database.BackgroundAsync(token => store.ReadGateTotalsAsync(round.Id, token), stop);
                var playersTickets = await database.BackgroundAsync(token => store.ReadRoundTicketsAsync(round.Id, token), stop);
                var virtualBets = shown.Take(round, clock.Now);
                var totals = shown.Totals(players);
                var board = KenoNarration.Board(shown.Tickets(playersTickets));
                var seats = room.Seats();
                var newBets = KenoNarration.NewBets([.. _betsPrimed ? fresh : [], .. virtualBets.Guests], [.. seats.Select(seat => seat.PlayerId)], virtualBets.Crowd);
                _betsPrimed = true;
                if (fresh.Count > 0)
                {
                    _lastBetId = fresh[^1].BetId;
                }

                var boardText = KenoFrames.TicketBoard(board);
                var boardChanged = boardText != _boardText;
                if (!SameTotals(totals, previous.GateTotals) || !newBets.IsEmpty || boardChanged)
                {
                    view = view with { GateTotals = totals, Board = board };
                    _board = board;
                    _boardText = boardText;
                    Broadcast(
                        Cc30Wire.TableBetting,
                        KenoFrames.TableBetting(KenoRoom.TableId, ++_tableBettingVersion, round.Gn, totals, newBets, seats, boardChanged ? board : null));
                }

                chatter.Betting(round.Id, newBets);
            }

            if (round.Status is KenoRoundStatus.Voiding or KenoRoundStatus.Voided)
            {
                // Refunded while it is held locked (KenoNarration.Shown): the guests get their stakes back too.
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
            // The past as it stood when the round opened: a host that first sees the round once it is settled leaves it out (its balls are the
            // newest result then), or the tray would give back this round's balls for the last one's.
            var results = await database.BackgroundAsync(token => store.ReadResultsAsync(KenoNarration.ResultsRead + 1, token), stop);
            var thisOne = round.Balls is { } balls && results.Count > 0 && results[0].Order.SequenceEqual(balls.Order);
            _facts = KenoNarration.Facts(options, [.. results.Skip(thisOne ? 1 : 0).Take(KenoNarration.ResultsRead)]);
            await SeatAsync(round, stop);
            // Only before the close: a host that first sees the round once its bets are closed would read a pool its close may have popped back to
            // the seed — told before the balls fall. It tells no meter until the round is paid.
            if (phase <= KenoPhase.Betting)
            {
                _meters = await jackpot.MetersAsync(_meters, stop);
            }
            // Bets made before this host first saw the round (it started in the middle of one) are not told as new.
            _lastBetId = 0;
            _betsPrimed = phase == KenoPhase.Start;
            _board = KenoNarration.Board([]);
            _boardText = null;
        }

        if (phase >= KenoPhase.EndBetting)
        {
            shown.Close(round.Id);
        }

        var gateTotals = phase == KenoPhase.Start
            ? (IReadOnlyDictionary<int, long>)new Dictionary<int, long>()
            : shown.Totals(await database.BackgroundAsync(token => store.ReadGateTotalsAsync(round.Id, token), stop));
        KenoReveal? reveal = null;
        KenoRoundWins? wins = null;
        if (phase >= KenoPhase.ShowResult && round.Status is KenoRoundStatus.Closed or KenoRoundStatus.Settled)
        {
            // The balls, from phase 3 on only (KenoNarration.Shown never shows phase 3 before the reveal time): what they pay, worked out once
            // a round from what the database holds since the close — the bets and tickets can no longer change.
            if (!newRound && previous!.Reveal is { } told && previous.Wins is { } paid)
            {
                (reveal, wins) = (told, paid);
            }
            else
            {
                var bets = await database.BackgroundAsync(token => store.ReadRoundBetsAsync(round.Id, token), stop);
                var tickets = await database.BackgroundAsync(token => store.ReadRoundTicketsAsync(round.Id, token), stop);
                reveal = KenoNarration.Reveal(round, _facts!.Last);
                wins = KenoNarration.Wins(round, bets, tickets, [.. room.Seats().Select(seat => seat.PlayerId)], shown.Bets(round.Id));
                _board = KenoNarration.Board(shown.Tickets(tickets));
            }
        }
        else if (phase != KenoPhase.Start)
        {
            _board = KenoNarration.Board(shown.Tickets(await database.BackgroundAsync(token => store.ReadRoundTicketsAsync(round.Id, token), stop)));
        }

        _boardText = KenoFrames.TicketBoard(_board);
        var next = new KenoView(round, phase, starts, end, gateTotals, _facts!, _board, reveal, wins, Meters: _meters);
        var state = TableState(next, clock.NextVersion());
        next = next with { TableVersion = state.Version };
        Volatile.Write(ref _view, next);
        if (phase == KenoPhase.Betting)
        {
            _tableBettingVersion = 0;
            _lastBettingAt = time.GetTimestamp();
        }

        Broadcast(Cc30Wire.TableState, phase == KenoPhase.Start ? KenoFrames.NewRound(state, next.Facts, next.Board) : KenoFrames.TableUpdate(state));
        if (phase == KenoPhase.ShowResult && next.ResultShown)
        {
            foreach (var session in room.Sessions())
            {
                session.SendVersioned(Cc30Wire.ShowResult, version => ShowResult(next, version, session.PlayerId));
            }
        }

        if (next.WinsShown)
        {
            // Before the read inside it, which may fail: the view already holds this phase, so no later step tells it again.
            chatter.Finished(round.Id, next.Wins!);
            shown.Paid(round);
            // The jackpots after the round — its pop, if it popped, and the meters — read within a budget and never failing the step: the round is told
            // without them past it.
            if (await jackpot.FinishedAsync(round.Id, _meters, stop) is { } told)
            {
                _meters = told.Meters;
                next = next with { Meters = _meters, Jackpot = told };
                Volatile.Write(ref _view, next);
            }

            await FinishAsync(next, stop);
        }
        else if (round.Status is KenoRoundStatus.Voiding or KenoRoundStatus.Voided)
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
    /// Phase 4's private frames (<c>pfe</c> carries no wallet: GameWriter3995.ts:282-325), then the balances read and told, AFTER the frames: the
    /// client holds its wallet still through phase 4 (FinishState3995.ts:37-47). The balance bus (Cc30Bus) may have told the settlement's balance
    /// already — as soon as it committed, up to a tick before these frames, as for every cc30 game —; the client then shows the wallet at the very
    /// end of phase 3, the ten balls all down, and the telling here is a no-op (Cc30Session.BalanceChanged keeps only a newer one). A read that
    /// fails costs nothing but the told balances: the bus still brings them. The view already holds this phase, so no later step tells it again:
    /// nothing here may throw past the frames.
    /// </summary>
    private async Task FinishAsync(KenoView view, CancellationToken stop)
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
    /// (ServerMaintain), once per round, so the client shows the maintenance notice and leaves; from then a join or a glt is answered 0099 too.
    /// </summary>
    private void MaybeClose(KenoRoundRecord round, KenoPhase phase)
    {
        var over = (phase == KenoPhase.Finish && round.Status == KenoRoundStatus.Settled) || round.Status == KenoRoundStatus.Voided;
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
            session.SendPrivate(Cc30Wire.Error, KenoFrames.Error(Cc30Wire.ServerMaintain, null));
        }
    }

    /// <summary>The table's frame of a view under <paramref name="version"/>: its seats as the room holds them now, its count now.</summary>
    public KenoTableState TableState(KenoView view, long version)
    {
        ArgumentNullException.ThrowIfNull(view);
        return new KenoTableState(
            KenoRoom.TableId,
            version,
            view.Round.Gn,
            PlayerCount(),
            room.Seats(),
            (int)view.Phase,
            view.StartsMilliseconds,
            view.EndMilliseconds,
            view.GateTotals,
            view.Meters);
    }

    /// <summary>
    /// <c>pse</c> of a view whose balls are shown, for one player: from the reveal to the settlement — the balls fall for (nt − svt), 21 s or more for
    /// the whole fall (ShowResultState3995.ts:52) — with the player's own tickets marked.
    /// </summary>
    public static JsonObject ShowResult(KenoView view, long version, long playerId)
    {
        ArgumentNullException.ThrowIfNull(view);
        var times = view.Round.Times;
        return KenoFrames.ShowResult(
            version,
            view.Round.Gn,
            times.Reveals.ToUnixTimeMilliseconds(),
            Math.Max(times.Settles.ToUnixTimeMilliseconds(), view.Phase == KenoPhase.ShowResult ? view.EndMilliseconds : 0),
            view.Reveal ?? throw new InvalidOperationException("Only a view of phase 3 or 4 has its balls."),
            view.Wins?.Players.GetValueOrDefault(playerId));
    }

    /// <summary><c>pfe</c> of a settled view, for one player.</summary>
    public static JsonObject Finish(KenoView view, long version, long playerId)
    {
        ArgumentNullException.ThrowIfNull(view);
        return KenoFrames.Finish(
            version,
            view.Round.Gn,
            KenoRoom.TableId,
            view.StartsMilliseconds,
            view.EndMilliseconds,
            view.Reveal ?? throw new InvalidOperationException("Only a view of phase 3 or 4 has its balls."),
            view.Wins ?? throw new InvalidOperationException("Only a settled round's phase 4 has its wins."),
            playerId,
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
            Broadcast(Cc30Wire.PlayerList, KenoFrames.PlayerList(clock.NextVersion(), seats, count));
        }
    }

    /// <summary><c>cp</c>: the players with a socket here, the virtual table's guests and the audience (<see cref="KenoCrowd"/>), as Roulette's.</summary>
    private int PlayerCount() => room.PlayerCount + room.GuestCount + crowd.Audience(time.GetUtcNow());

    /// <summary>
    /// A new round's seats: the players at the table, then the virtual table's guests for the round (<see cref="KenoVirtualTable.Begin"/>) — the
    /// crowd's names read again every <see cref="KenoCrowd.RosterEvery"/>. No guest while the virtual table is off. No balance is read: a guest's
    /// money is the virtual table's.
    /// </summary>
    private async Task SeatAsync(KenoRoundRecord round, CancellationToken stop)
    {
        if (crowd.Enabled && (_rosterReadAt is not { } readAt || time.GetElapsedTime(readAt) >= KenoCrowd.RosterEvery))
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
            KenoWire.ServiceId,
            Cc30Session.NewId(),
            data,
            Cc30Session.MessageVersion));
        Cc30WireMessage[] group = [.. Cc30Envelope.EncodePlusOne(KenoRoom.TableNamespace, json)];
        foreach (var session in room.Sessions())
        {
            session.SendTable(group);
        }
    }

    private static string SeatsText(IReadOnlyList<KenoSeat> seats, int count) =>
        KenoFrames.Seats(seats) + "|" + count.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static bool SameTotals(IReadOnlyDictionary<int, long> a, IReadOnlyDictionary<int, long> b) =>
        a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out var other) && other == pair.Value);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "Keno's narrator failed a step; it tries again at the next tick ({HeldBack} more failures since the last line)")]
        public static partial void StepFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Keno's narrator could not reach the database: {Reason}; it tries again at the next tick ({HeldBack} more since the last line)")]
        public static partial void StepUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Keno's virtual table is on and the crowd gives game {GameId} no name (Crowd:Uses:{GameId} is not set): the table shows nobody")]
        public static partial void VirtualTableNameless(ILogger logger, short gameId);
    }
}
