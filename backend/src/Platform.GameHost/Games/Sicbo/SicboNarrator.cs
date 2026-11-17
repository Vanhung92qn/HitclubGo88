using Games.Sicbo;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.Cc30;
using Platform.Protocol.Sicbo;
using System.Text.Json.Nodes;

namespace Platform.GameHost.Games.Sicbo;

/// <summary>
/// Tells the table what happens to it (docs/THIET-KE-SICBO.md §4.6): every <see cref="Tick"/> it reads the newest round and
/// the database's clock — the database is the truth, whichever host drives the rounds — and:
/// <list type="bullet">
/// <item>a new round: its seats, before its first frame — the players at the table, the richest first, then the virtual
///   table's guests (<see cref="SicboVirtualTable"/>), seven in all.</item>
/// <item>a new phase: <c>tsu</c> on the table's channel, phase 0 included (the live game skips it, and every client then
///   catches up with glt); a new round's carries its history. Phase 3: each player's <c>pse</c>. Phase 4 — only once the
///   round is settled — each player's <c>pfe</c>, and the balances of everybody at the table read again.</item>
/// <item>while bets are taken: <c>tbr</c> every <see cref="BettingEvery"/> when bets came in — the money on the gates, the
///   bets since the last one (<c>lbd</c>) and the seats' money (<c>psm</c>) — numbered 1, 2, … within the round: the client
///   goes to panic on a jump (BTGameStateTable.ts:226-245). The virtual table's bets ride in them with the players': its
///   seated guests' under their ids, its crowd's under "a", its money in <c>tbd</c>; never in a player's own row.</item>
/// <item>the seats or the count changed: <c>psu</c>, at most every <see cref="SeatsEvery"/>. The count (<c>cp</c>) is the
///   players with a socket here, the virtual table's guests and the audience (<see cref="SicboCrowd"/>).</item>
/// <item>the bots' chat (<see cref="SicboBotChatter"/>): the seated bettors of each <c>tbr</c>, the wins of each <c>pfe</c>
///   — the virtual table's with the players' —, and a tick at every read while a round plays.</item>
/// </list>
/// A read that fails is tried at the next tick; the clients wait a phase's end and one second more before they ask for
/// the state themselves (glt). Its loop ending while the host runs fails the host (<see cref="BackgroundLoops"/>).
/// </summary>
internal sealed partial class SicboNarrator(
    ISicboRoundStore store,
    IGameSwitches switches,
    DatabaseWork database,
    SicboRoom room,
    SicboCrowd crowd,
    SicboVirtualTable shown,
    SicboBotChatter chatter,
    Cc30Sockets sockets,
    Cc30Clock clock,
    SicboOptions options,
    TimeProvider time,
    ILogger<SicboNarrator> logger) : BackgroundService, IAsyncDisposable
{
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);

    /// <summary>The live game's pace of <c>tbr</c> (docs/HOP-DONG-SICBO.md §5.3).</summary>
    public static readonly TimeSpan BettingEvery = TimeSpan.FromMilliseconds(400);

    /// <summary>
    /// How often a <c>tbr</c> really goes while bets are taken: at the first tick at least <see cref="BettingEvery"/> after the
    /// last one — every second tick. The virtual table's frames are this long: a <c>tbr</c> tells one (SicboVirtualPlan).
    /// </summary>
    public static readonly TimeSpan BettingFrame = Tick * Math.Ceiling(BettingEvery / Tick);

    public static readonly TimeSpan SeatsEvery = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How often the table is read while no round plays — none yet, or the newest ended long ago (the game switched off):
    /// a host whose game is closed does not read the database four times a second for nothing. A round that opens is seen
    /// within it; a client that joins meanwhile is told the game is under maintenance.
    /// </summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(2);

    /// <summary>Players whose balances one read after a settlement asks for (the lobbies' resync reads as many).</summary>
    private const int BalancesARead = 1_000;

    private readonly LogThrottle _failures = new(time, TimeSpan.FromSeconds(10));
    private readonly CancellationTokenSource _stop = new();
    private SicboView? _view;
    private SicboTableFacts? _facts;
    private long _factsRoundId;
    private SicboPhase _factsPhase;
    private long _tableBettingVersion;
    private long _lastBettingAt;
    private long _lastBetId;
    private bool _betsPrimed;
    private long? _rosterReadAt;
    private string? _seatsText;
    private long _lastSeatsAt;
    private Task? _loop;
    private Task? _switching;
    private Task? _supervised;
    private int _disposed;
    private long _idleUntil;
    private long _closedToldFor;
    private int _closed;

    // The game's switch as this host last read it, refreshed every couple of seconds OFF the narrator loop: MaybeClose
    // reads it synchronously. Open until the first read, so a host that just started never pushes 0099 on a stale settled
    // round; a failed read keeps the last answer.
    private readonly Platform.GameHost.Tables.GameSwitchCache _switch = new(switches, [SicboRoundStore.GameId], time, logger);

    /// <summary>The table as it is told now; null before the first round was read. Any thread.</summary>
    public SicboView? Current => Volatile.Read(ref _view);

    /// <summary>
    /// The game is closed from the operator switch and its last round's result is out: a join or a glt is answered 0099
    /// (<see cref="SicboSession.IsStopped"/>) with no database read per join. Cleared when a round opens again. Any thread.
    /// </summary>
    public bool Closed => Volatile.Read(ref _closed) == 1;

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        _loop = NarrateAsync(_stop.Token);
        _switching = _switch.RunAsync(_stop.Token);
        _supervised = BackgroundLoops.SuperviseAsync("Sicbo's narrator", _stop.Token, _loop, _switching);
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

        var playing = round.IsLive || seen.Clock <= round.Times.Ends + SicboSession.StoppedAfter;

        var (phase, starts, end) = SicboNarration.Shown(round, options.Schedule, seen.Clock);
        var previous = _view;
        var newRound = previous is null || previous.Round.Id != round.Id;
        if (!newRound && previous!.Phase == phase)
        {
            // Same phase: what the round's row says now (a status that moved within the phase), the window, the money.
            var view = previous with { Round = round, Starts = starts, End = end };
            if (phase == SicboPhase.Betting && time.GetElapsedTime(_lastBettingAt) >= BettingEvery)
            {
                _lastBettingAt = time.GetTimestamp();
                // The new bets first: the totals read after them hold every one of them. With them, the virtual table's frames
                // over by now — its guests' money down by their bets before the seats' money (psm) is read.
                var fresh = await database.BackgroundAsync(token => store.ReadBetsAfterAsync(round.Id, _lastBetId, token), stop);
                var players = await database.BackgroundAsync(token => store.ReadGateTotalsAsync(round.Id, token), stop);
                var virtualBets = shown.Take(round, clock.Now);
                var totals = shown.Totals(players);
                var seats = room.Seats();
                var newBets = SicboNarration.NewBets(
                    [.. _betsPrimed ? fresh : [], .. virtualBets.Guests], [.. seats.Select(seat => seat.PlayerId)], virtualBets.Crowd);
                _betsPrimed = true;
                if (fresh.Count > 0)
                {
                    _lastBetId = fresh[^1].BetId;
                }

                if (!SameTotals(totals, previous.GateTotals) || !newBets.IsEmpty)
                {
                    view = view with { GateTotals = totals };
                    Broadcast(SicboWire.TableBetting, SicboFrames.TableBetting(SicboRoom.TableId, ++_tableBettingVersion, round.Gn, totals, newBets, seats));
                }

                chatter.Betting(round.Id, newBets);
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
            // A round opened: the game is open again (the switch gates the round-opening statement). Clear the closed mark.
            Volatile.Write(ref _closed, 0);
            await SeatAsync(round, stop);
            // Bets made before this host first saw the round (it started in the middle of one) are not told as new.
            _lastBetId = 0;
            _betsPrimed = phase == SicboPhase.Start;
        }

        if (phase >= SicboPhase.EndBetting)
        {
            shown.Close(round.Id);
        }

        var gateTotals = phase == SicboPhase.Start
            ? (IReadOnlyDictionary<int, long>)new Dictionary<int, long>()
            : shown.Totals(await database.BackgroundAsync(token => store.ReadGateTotalsAsync(round.Id, token), stop));
        SicboRoundWins? wins = null;
        if (phase == SicboPhase.Finish && round.Status == SicboRoundStatus.Settled)
        {
            // The players' wins as settled, and the virtual table's on the same dice and bonus.
            var bets = await database.BackgroundAsync(token => store.ReadRoundBetsAsync(round.Id, token), stop);
            wins = SicboNarration.Wins(round, bets, [.. room.Seats().Select(seat => seat.PlayerId)], shown.Bets(round.Id));
        }

        IReadOnlyDictionary<long, long>? bonusWins = null;
        if (phase >= SicboPhase.ShowResult && round.Draw.Bonus is { } bonus && round.Status is SicboRoundStatus.Closed or SicboRoundStatus.Settled)
        {
            // Read once a bonus round: at the reveal from its bets, at the finish from its wins or the reveal's.
            bonusWins = wins is not null ? SicboNarration.BonusWins(wins, bonus)
                : !newRound && previous!.BonusWins is { } told ? told
                : SicboNarration.BonusWins(
                    SicboNarration.Wins(round, await database.BackgroundAsync(token => store.ReadRoundBetsAsync(round.Id, token), stop), []),
                    bonus);
        }

        var next = new SicboView(round, phase, starts, end, gateTotals, _facts!, wins) { BonusWins = bonusWins };
        var state = TableState(next, clock.NextVersion());
        next = next with { TableVersion = state.Version };
        Volatile.Write(ref _view, next);
        if (phase == SicboPhase.Betting)
        {
            _tableBettingVersion = 0;
            _lastBettingAt = time.GetTimestamp();
        }

        Broadcast(SicboWire.TableState, phase == SicboPhase.Start ? SicboFrames.NewRound(state, next.Facts) : SicboFrames.TableUpdate(state));
        if (phase == SicboPhase.ShowResult && next.ResultShown)
        {
            foreach (var session in room.Sessions())
            {
                session.SendVersioned(SicboWire.ShowResult, version => ShowResult(next, version, session.PlayerId));
            }
        }

        if (wins is not null)
        {
            foreach (var session in room.Sessions())
            {
                session.SendVersioned(SicboWire.Finish, version => Finish(next, version, session.PlayerId));
            }

            // Before the read below, which may fail: the view already holds this phase, so no later step tells it again.
            chatter.Finished(round.Id, wins);
            shown.Paid(round);
            await RereadBalancesAsync(stop);
        }
        else if (phase == SicboPhase.Finish && round.Status is SicboRoundStatus.Voiding or SicboRoundStatus.Voided)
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
    /// The game closed from the operator switch: once the round has finished and its result is out — phase 4 settled, the
    /// pfe and balances already sent, or the round refunded — the seated sockets are pushed 0099 (ServerMaintain) so the
    /// client shows the maintenance notice and leaves. Told once per round, only when a real player is seated. From then a
    /// join or a glt is answered 0099 too (<see cref="SicboSession.IsStopped"/> reads <see cref="Closed"/>, never the
    /// database per join). The switch is read OFF this loop (<see cref="Platform.GameHost.Tables.GameSwitchCache"/>, every
    /// couple of seconds), so a close landing after the result is caught within a couple of seconds and this method never
    /// waits on the database. Until the cache has read the switch once the game is open; a failed read keeps the last answer.
    /// </summary>
    private void MaybeClose(SicboRoundRecord round, SicboPhase phase)
    {
        if (phase != SicboPhase.Finish || round.Status is not (SicboRoundStatus.Settled or SicboRoundStatus.Voided)
            || _closedToldFor == round.Id || room.PlayerCount == 0)
        {
            return;
        }

        // The switch is read synchronously from the cache (refreshed OFF this loop). Until the cache has read once
        // (Known), the game is taken as open — a host that just started never pushes 0099 on a stale settled round; a
        // failed read keeps the last answer. Only once the cache knows the game is closed are the seated sockets told.
        if (!_switch.Known(SicboRoundStore.GameId) || _switch.IsOpen(SicboRoundStore.GameId))
        {
            return;
        }

        _closedToldFor = round.Id;
        Volatile.Write(ref _closed, 1);
        foreach (var session in room.Sessions())
        {
            session.SendPrivate(SicboWire.Error, SicboFrames.Error(SicboWire.ServerMaintain, null));
        }
    }

    /// <summary>The table's frame of a view under <paramref name="version"/>: its seats as the room holds them now, its count now.</summary>
    public SicboTableState TableState(SicboView view, long version)
    {
        ArgumentNullException.ThrowIfNull(view);
        return new SicboTableState(
            SicboRoom.TableId,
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
    /// <c>pse</c> of a view whose result is shown (live {cs, keyR, keyS, key, gwr, v, nw, gb?, dr}), with
    /// <paramref name="recipientId"/>'s own <c>gbr</c>.
    /// </summary>
    public static JsonObject ShowResult(SicboView view, long version, long recipientId)
    {
        ArgumentNullException.ThrowIfNull(view);
        var draw = view.Round.Draw;
        var times = view.Round.Times;
        return SicboFrames.ShowResult(
            version,
            (int)SicboPhase.ShowResult,
            times.Reveals.ToUnixTimeMilliseconds(),
            Math.Max(times.Settles.ToUnixTimeMilliseconds(), view.Phase == SicboPhase.ShowResult ? view.EndMilliseconds : 0),
            (draw.Dice.First, draw.Dice.Second, draw.Dice.Third),
            SicboNarration.ResultType(draw.Dice),
            Gates.Winning(draw.Dice),
            draw.Bonus is { } bonus ? (bonus.GateId, bonus.Multiplier) : null,
            Commitment.KeyROf(draw.Dice),
            Commitment.Separator,
            draw.Key,
            view.BonusWins?.GetValueOrDefault(recipientId) ?? 0);
    }

    /// <summary><c>pfe</c> of a settled view, for one player.</summary>
    public static JsonObject Finish(SicboView view, long version, long playerId)
    {
        ArgumentNullException.ThrowIfNull(view);
        return SicboFrames.Finish(
            version,
            view.Round.Gn,
            SicboRoom.TableId,
            (int)SicboPhase.Finish,
            view.StartsMilliseconds,
            view.EndMilliseconds,
            view.Wins ?? throw new InvalidOperationException("Only a settled round's phase 4 has its wins."),
            playerId);
    }

    /// <summary>The facts are read again when a round begins and when its result is shown: the history then has one more round.</summary>
    private async Task RefreshFactsAsync(SicboRoundRecord round, SicboPhase phase, bool newRound, CancellationToken stop)
    {
        if (_facts is not null && !newRound && !(phase >= SicboPhase.ShowResult && _factsPhase < SicboPhase.ShowResult && _factsRoundId == round.Id))
        {
            return;
        }

        var shown = await database.BackgroundAsync(token => store.ReadShownRoundsAsync(SicboNarration.BonusLookBack, token), stop);
        _facts = SicboNarration.Facts(options, shown, round.Gn);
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
            Broadcast(SicboWire.PlayerList, SicboFrames.PlayerList(clock.NextVersion(), seats, count));
        }
    }

    /// <summary>
    /// <c>cp</c>: the players with a socket here, the virtual table's guests and the audience (<see cref="SicboCrowd"/>) — the
    /// live table counted ~1,100 at its peak.
    /// </summary>
    private int PlayerCount() => room.PlayerCount + room.GuestCount + crowd.Audience(time.GetUtcNow());

    /// <summary>
    /// A new round's seats (<see cref="SicboRoom.Seat"/>): the players at the table, then the virtual table's guests for the
    /// round (<see cref="SicboVirtualTable.Begin"/>) — the roster read again every <see cref="SicboCrowd.RosterEvery"/>: the
    /// crowd's names when Crowd:Uses names Sicbo's (<see cref="SicboCrowd.TakesNames"/>), the bots otherwise. No guest while the
    /// virtual table is off. No balance is read: a guest's money is the virtual table's.
    /// </summary>
    private async Task SeatAsync(SicboRoundRecord round, CancellationToken stop)
    {
        if (crowd.Enabled && (_rosterReadAt is not { } readAt || time.GetElapsedTime(readAt) >= SicboCrowd.RosterEvery))
        {
            if (crowd.TakesNames)
            {
                crowd.KnowNames(await database.BackgroundAsync(store.ReadCrowdNamesAsync, stop));
            }
            else
            {
                crowd.Know(await database.BackgroundAsync(store.ReadBotsAsync, stop));
            }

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
            SicboSession.NewId(),
            eventName,
            SicboWire.Presence,
            clock.NowMilliseconds,
            SicboWire.ServiceId,
            SicboSession.NewId(),
            data,
            SicboSession.MessageVersion));
        Cc30WireMessage[] group = [.. Cc30Envelope.EncodePlusOne(SicboRoom.TableNamespace, json)];
        foreach (var session in room.Sessions())
        {
            session.SendTable(group);
        }
    }

    private static string SeatsText(IReadOnlyList<SicboSeat> seats, int count) =>
        SicboFrames.Seats(seats) + "|" + count.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static bool SameTotals(IReadOnlyDictionary<int, long> a, IReadOnlyDictionary<int, long> b) =>
        a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out var other) && other == pair.Value);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Sicbo's narrator could not read the table; it tries again at the next tick ({HeldBack} more failures since the last line)")]
        public static partial void StepFailed(ILogger logger, Exception exception, long heldBack);
    }
}
