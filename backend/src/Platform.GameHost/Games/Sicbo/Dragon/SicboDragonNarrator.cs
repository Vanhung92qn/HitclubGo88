using System.Text.Json.Nodes;
using Games.Sicbo;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.Cc30;
using Platform.Protocol.Sicbo;
using Platform.Protocol.Sicbo.Dragon;

namespace Platform.GameHost.Games.Sicbo.Dragon;

/// <summary>
/// Tells Sicbo Dragon's table what happens to it (docs/cong/go88/HOP-DONG-SICBO-DRAGON.md §3, §6). It reads the round and
/// the database's clock exactly as <see cref="SicboNarrator"/> does — the same store, the same <see cref="SicboNarration"/>,
/// the same virtual table, the same guests' chat, the same switch cache — and differs ONLY in what it writes, because the
/// 3998 bundle spells a table its own way:
/// <list type="bullet">
/// <item>Tài Phú has four table messages (<c>tsu</c>, <c>tbr</c>, <c>psu</c>, and the per-player <c>pse</c>/<c>pfe</c>);
///   Dragon has ONE, <c>state-updated</c> on the table's channel, carrying the whole table each time under a version
///   strictly above the last (GS:767). So a new round, a new phase, fresh bets and a change of seats are all the same
///   message here, and this narrator counts versions where Tài Phú's counts <c>tbr</c> numbers within a round.</item>
/// <item>🔴 The finish is the PLAYER's frame, not the table's (GS:671-697): at phase 4 every socket is sent its own
///   <c>state-updated</c> carrying the clock, the dice, the winning gates and the money. The table frame of phase 4 goes
///   too — the client needs the round's seats and totals — but it is the player's that draws the result.</item>
/// <item>Dragon has no bonus (<see cref="SicboVariant.HasBonus"/> is false for it), so nothing here reads one.</item>
/// </list>
/// A read that fails is tried at the next tick; the client asks for the state itself a second after a phase's declared end
/// (GS:562). Its loop ending while the host runs fails the host (<see cref="BackgroundLoops"/>).
/// </summary>
internal sealed partial class SicboDragonNarrator(
    ISicboRoundStore store,
    IGameSwitches switches,
    DatabaseWork database,
    SicboRoom room,
    SicboCrowd crowd,
    SicboVirtualTable shown,
    SicboBotChatter chatter,
    Cc30Sockets sockets,
    Cc30Clock clock,
    SicboVariant options,
    TimeProvider time,
    ILogger<SicboDragonNarrator> logger) : BackgroundService, IAsyncDisposable
{
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);

    /// <summary>How often the table is pushed while bets are taken, as Tài Phú's <c>tbr</c> goes.</summary>
    public static readonly TimeSpan BettingEvery = TimeSpan.FromMilliseconds(400);

    /// <summary>What a betting push really covers: the first tick at least <see cref="BettingEvery"/> after the last.</summary>
    public static readonly TimeSpan BettingFrame = Tick * Math.Ceiling(BettingEvery / Tick);

    /// <summary>The seats and the count are pushed no more often than this when nothing else moves.</summary>
    public static readonly TimeSpan SeatsEvery = TimeSpan.FromSeconds(1);

    /// <summary>While no round plays, the table is read this often instead of four times a second.</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(2);

    /// <summary>Players whose balances one read after a settlement asks for.</summary>
    private const int BalancesARead = 1_000;

    private readonly LogThrottle _failures = new(time, TimeSpan.FromSeconds(10));
    private readonly CancellationTokenSource _stop = new();
    private SicboView? _view;
    private SicboTableFacts? _facts;
    private long _factsRoundId;
    private SicboPhase _factsPhase;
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

    private readonly Platform.GameHost.Tables.GameSwitchCache _switch = new(switches, [options.GameId], time, logger);

    /// <summary>The table as it is told now; null before the first round was read. Any thread.</summary>
    public SicboView? Current => Volatile.Read(ref _view);

    /// <summary>The game is closed and its last round is out: a join is answered 0099 with no database read. Any thread.</summary>
    public bool Closed => Volatile.Read(ref _closed) == 1;

    /// <summary>The paytable the server pushes, which this bundle holds none of (contract §6, the <c>mxa</c>/<c>gr</c>/<c>er</c>/<c>pov</c> fields).</summary>
    public static SicboDragonPaytable PaytableOf(SicboTableFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return new SicboDragonPaytable(facts.GateLimits, facts.GateRates, facts.SingleFaceRates, PayoutVersion, facts.Chips);
    }

    /// <summary>What the help popup prints after "Version: " (HelpPopupController3998.js:176); the bundle's own label says 1.0.0.</summary>
    public const string PayoutVersion = "1.0.0";

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        _loop = NarrateAsync(_stop.Token);
        _switching = _switch.RunAsync(_stop.Token);
        _supervised = BackgroundLoops.SuperviseAsync("Sicbo Dragon's narrator", _stop.Token, _loop, _switching);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Tells the table until the host is disposed: the sockets still open through the drain still play.</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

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

    /// <summary>The table frame of a view: its seats and count as the room holds them now, under <paramref name="version"/>.</summary>
    public SicboDragonTable TableState(SicboView view, long version, IReadOnlyList<SicboDragonBets>? newBets = null)
    {
        ArgumentNullException.ThrowIfNull(view);
        SicboDragonResult? result = view.ResultShown ? ResultOf(view) : null;
        return new SicboDragonTable
        {
            TableId = room.TableId,
            Version = version,
            GameNumber = view.Round.Gn,
            Phase = (int)view.Phase,
            PhaseStartsMilliseconds = view.StartsMilliseconds,
            PhaseEndMilliseconds = view.EndMilliseconds,
            Seated = [.. room.Seats().Select(SeatOf)],
            PlayerCount = PlayerCount(),
            GateTotals = view.GateTotals,
            ResultHistory = view.Facts.ResultHistory,
            // The newest result SHOWN, which before this round's reveal is the round before's (SicboNarration.Facts): the
            // tail of rh, read by a client that joins mid-round.
            LastShownResult = view.Facts.LastResult is { } shown
                ? new SicboDragonResult(shown.Die1, shown.Die2, shown.Die3, shown.ResultType) : null,
            Result = result,
            WinningGates = result is null ? null : Gates.Winning(view.Round.Draw.Dice),
            Paytable = PaytableOf(view.Facts),
            Commitment = CommitmentOf(view),
            NewBets = newBets,
        };
    }

    /// <summary>
    /// A player's own frame of a view. At phase 4 of a settled round it carries the whole finish, because that is where the
    /// client reads it; before that it carries the player's stakes and its wallet alone.
    /// </summary>
    public static SicboDragonPlayer PlayerState(SicboView view, long version, long playerId, string displayName, string avatar, long gold, IReadOnlyDictionary<int, long> stakes, string? commandId)
    {
        ArgumentNullException.ThrowIfNull(view);
        var player = new SicboDragonPlayer
        {
            PlayerId = playerId,
            Version = version,
            GameNumber = view.Round.Gn,
            Phase = (int)view.Phase,
            Me = new SicboDragonSeat(playerId, displayName, avatar, gold),
            Stakes = stakes,
            CommandId = commandId,
        };
        if (view.Phase != SicboPhase.Finish || view.Wins is not { } wins)
        {
            return player;
        }

        var mine = wins.Players.GetValueOrDefault(playerId);
        return player with
        {
            PhaseStartsMilliseconds = view.StartsMilliseconds,
            PhaseEndMilliseconds = view.EndMilliseconds,
            Result = ResultOf(view),
            WinningGates = wins.WinningGates,
            GateReturns = mine is null
                ? new Dictionary<int, long>()
                : mine.Gates.Where(gate => gate.Returned > 0).ToDictionary(gate => gate.Gate, gate => gate.Returned),
            TableReturns = wins.Players.Where(paid => paid.Value.Returned > 0).ToDictionary(paid => paid.Key, paid => paid.Value.Returned),
            Won = mine?.Returned ?? 0,
        };
    }

    /// <summary>The dice as the client reads them, with the type its board colours by (3 Tài, 4 Xỉu, 11 Bão).</summary>
    public static SicboDragonResult ResultOf(SicboView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        var dice = view.Round.Draw.Dice;
        return new SicboDragonResult(dice.First, dice.Second, dice.Third, SicboNarration.ResultType(dice));
    }

    /// <summary>
    /// The commitment: the published hash while the round runs, both halves once the result is out. 🔴 <c>keyR</c> is the
    /// round's STORED visible half — the dice in brackets, as this version draws them
    /// (<see cref="SicboVariant.BracketedKeyR"/>), and NOT the dice the board shows, which an admin lever may have steered —
    /// and <c>key</c> carries the separator (<see cref="SicboDragonFrames.WireKey"/>), so the copy button's
    /// <c>keyR + key</c> is exactly the string the family's CHECK hashed (contract §7.3). A round with no commitment shows
    /// none.
    /// </summary>
    public static SicboDragonCommitment? CommitmentOf(SicboView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (view.Round.Md5 is not { Length: > 0 } md5)
        {
            return null;
        }

        return view.ResultShown
            ? new SicboDragonCommitment(md5, view.Round.Draw.KeyR, SicboDragonFrames.WireKey(view.Round.Draw.Key))
            : new SicboDragonCommitment(md5, null, null);
    }

    private static SicboDragonSeat SeatOf(Cc30TableSeat seat) => new(seat.PlayerId, seat.DisplayName, seat.Avatar, seat.Money);

    private async Task NarrateAsync(CancellationToken stop)
    {
        using var ticks = new PeriodicTimer(Tick, time);
        try
        {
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

        var playing = round.IsLive || seen.Clock <= round.Times.Ends + SicboDragonSession.StoppedAfter;
        var (phase, starts, end) = SicboNarration.Shown(round, options.Schedule, seen.Clock);
        var previous = _view;
        var newRound = previous is null || previous.Round.Id != round.Id;
        if (!newRound && previous!.Phase == phase)
        {
            return await SamePhaseAsync(round, phase, starts, end, previous, playing, stop);
        }

        await RefreshFactsAsync(round, phase, newRound, stop);
        if (newRound)
        {
            Volatile.Write(ref _closed, 0);
            await SeatAsync(round, stop);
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
            var bets = await database.BackgroundAsync(token => store.ReadRoundBetsAsync(round.Id, token), stop);
            wins = SicboNarration.Wins(round, bets, [.. room.Seats().Select(seat => seat.PlayerId)], shown.Bets(round.Id));

            // 🔴 Before the finish frame, not after it: that frame carries the wallet the client then believes
            // (`playerState.mn` becomes `_lastWalletWhenBet`, gameState3998.js:365-366, and gates the next round's chips at
            // GS:1185) — told from the table's own copy it would be the money as it stood before the round was paid. Read here,
            // where nothing has been told yet, so a read that fails leaves the whole finish to the next tick.
            await RereadBalancesAsync(stop);
        }

        var next = new SicboView(round, phase, starts, end, gateTotals, _facts!, wins);
        var state = TableState(next, clock.NextVersion());
        next = next with { TableVersion = state.Version };
        Volatile.Write(ref _view, next);
        if (phase == SicboPhase.Betting)
        {
            _lastBettingAt = time.GetTimestamp();
        }

        Broadcast(SicboDragonFrames.Table(state));
        if (wins is not null)
        {
            TellFinish(next);
            chatter.Finished(round.Id, wins);
            shown.Paid(round);
        }
        else if (phase == SicboPhase.Finish && round.Status is SicboRoundStatus.Voiding or SicboRoundStatus.Voided)
        {
            shown.Refunded(round.Id);
        }

        _seatsText = SeatsText(state);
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
        SicboRoundRecord round, SicboPhase phase, DateTimeOffset starts, DateTimeOffset end, SicboView previous, bool playing, CancellationToken stop)
    {
        var view = previous with { Round = round, Starts = starts, End = end };
        if (phase == SicboPhase.Betting && time.GetElapsedTime(_lastBettingAt) >= BettingEvery)
        {
            _lastBettingAt = time.GetTimestamp();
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
                var state = TableState(view, clock.NextVersion(), NewBetsOf(newBets));
                view = view with { TableVersion = state.Version };
                Broadcast(SicboDragonFrames.Table(state));
                _seatsText = SeatsText(state);
                _lastSeatsAt = time.GetTimestamp();
            }

            chatter.Betting(round.Id, newBets);
        }

        Volatile.Write(ref _view, view);
        TellSeats(view);
        if (playing)
        {
            chatter.Tick(round.Id);
        }

        MaybeClose(round, phase);
        return playing;
    }

    /// <summary>
    /// <c>le.lbds</c>: the bets placed since the last push, each under its bettor's eui. The crowd's go under no id the
    /// client knows, so the client flies them from the standing crowd (GL:450-473 sends an unknown eui to totalPlayers).
    /// </summary>
    private static List<SicboDragonBets>? NewBetsOf(SicboNewBets bets)
    {
        if (bets.IsEmpty)
        {
            return null;
        }

        var list = new List<SicboDragonBets>(bets.Seated.Count + 1);
        list.AddRange(bets.Seated.Select(bettor => new SicboDragonBets(bettor.PlayerId, bettor.Gates)));
        if (bets.Others.Count > 0)
        {
            list.Add(new SicboDragonBets(CrowdBettor, bets.Others));
        }

        return list;
    }

    /// <summary>Whose the crowd's chips are on the wire: no player's id, so the client flies them from the crowd.</summary>
    private const long CrowdBettor = 0;

    /// <summary>Phase 4 of a settled round: each socket its own finish frame (GS:671-697 draws the result from it).</summary>
    private void TellFinish(SicboView view)
    {
        foreach (var session in room.Sessions())
        {
            if (session is not SicboDragonSession dragon)
            {
                continue;
            }

            var stakes = view.Wins!.Players.TryGetValue(dragon.PlayerId, out var mine)
                ? mine.Gates.ToDictionary(gate => gate.Gate, gate => gate.Stake)
                : [];
            var gold = room.GoldOf(dragon.PlayerId) ?? 0;
            dragon.SendPlayerVersioned(version => PlayerState(view, version, dragon.PlayerId, dragon.DisplayName, dragon.Avatar, gold, stakes, null));
        }
    }

    /// <summary>The seats or the count changed: the table again, at most every <see cref="SeatsEvery"/>.</summary>
    private void TellSeats(SicboView view)
    {
        if (time.GetElapsedTime(_lastSeatsAt) < SeatsEvery)
        {
            return;
        }

        _lastSeatsAt = time.GetTimestamp();
        var state = TableState(view, clock.NextVersion());
        if (SeatsText(state) == _seatsText)
        {
            return;
        }

        _seatsText = SeatsText(state);
        Volatile.Write(ref _view, view with { TableVersion = state.Version });
        Broadcast(SicboDragonFrames.Table(state));
    }

    /// <summary>
    /// <c>cps</c>: the players with a socket here and the virtual table's guests — everybody the table has a name for, and nobody else.
    /// Unlike Tài Phú's room count it leaves out the nameless audience: the table draws the standing as <c>cps</c> less the rows of <c>ps</c>
    /// (GL:402-407) and the player list pages over exactly these people (getTablePlayers, SicboRoom.Everybody), so an audience on top would
    /// be people the list can never show. The day's curve is still in it — the guests are drawn by it (SicboCrowd.FullnessAt). Any thread.
    /// </summary>
    private int PlayerCount() => room.PlayerCount + room.GuestCount;

    private async Task RefreshFactsAsync(SicboRoundRecord round, SicboPhase phase, bool newRound, CancellationToken stop)
    {
        if (_facts is not null && !newRound && !(phase >= SicboPhase.ShowResult && _factsPhase < SicboPhase.ShowResult && _factsRoundId == round.Id))
        {
            return;
        }

        var past = await database.BackgroundAsync(token => store.ReadShownRoundsAsync(SicboNarration.BonusLookBack, token), stop);
        _facts = SicboNarration.Facts(options, past, round.Gn);
        _factsRoundId = round.Id;
        _factsPhase = phase;
    }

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

    /// <summary>
    /// The game closed from the operator switch, its last round out: the seated sockets are pushed <c>error-pushed</c> 0099,
    /// which this bundle reads as maintenance (GS:752). Told once a round, only when a real player is seated.
    /// </summary>
    private void MaybeClose(SicboRoundRecord round, SicboPhase phase)
    {
        if (phase != SicboPhase.Finish || round.Status is not (SicboRoundStatus.Settled or SicboRoundStatus.Voided)
            || _closedToldFor == round.Id || room.PlayerCount == 0 || !_switch.ReadClosed(options.GameId))
        {
            return;
        }

        _closedToldFor = round.Id;
        Volatile.Write(ref _closed, 1);
        foreach (var session in room.Sessions())
        {
            session.SendPrivate(SicboDragonWire.Error, KtekTableFrames.Error(SicboDragonWire.ServerMaintain, null), room.ServiceId);
        }
    }

    /// <summary>
    /// One table frame to the table's channel: <c>state-updated</c>, NESTED under the table's id (GS:766), encoded once and
    /// queued to every socket at the table that opened the channel.
    /// </summary>
    private void Broadcast(JsonObject table)
    {
        var json = Cc30Envelope.ServerMessageJson(new Cc30ServerMessage(
            Cc30Session.NewId(),
            SicboDragonWire.StateUpdated,
            SicboDragonWire.Presence,
            clock.NowMilliseconds,
            room.ServiceId,
            Cc30Session.NewId(),
            KtekTableFrames.Pushed(room.TableId, table),
            Cc30Session.MessageVersion));
        Cc30WireMessage[] group = [.. Cc30Envelope.EncodePlusOne(room.TableNamespace, json)];
        foreach (var session in room.Sessions())
        {
            session.SendTable(group);
        }
    }

    /// <summary>What a push of the seats would say: the rows and the count, so an unchanged table is not pushed again.</summary>
    private static string SeatsText(SicboDragonTable table) =>
        SicboDragonFrames.Seats(table.Seated) + "|" + table.PlayerCount.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static bool SameTotals(IReadOnlyDictionary<int, long> a, IReadOnlyDictionary<int, long> b) =>
        a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out var other) && other == pair.Value);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Sicbo Dragon's narrator could not read the table; it tries again at the next tick ({HeldBack} more failures since the last line)")]
        public static partial void StepFailed(ILogger logger, Exception exception, long heldBack);
    }
}
