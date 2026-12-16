using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.BauCua;
using Platform.Core.Ledger;
using Platform.GameHost.Games.House;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.BauCua;
using Platform.Protocol.BauCua.FourReels;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.BauCua.FourReels;

/// <summary>
/// Tells the sockets in the generation-B Bầu Cua's room what happens to its rounds, on EVERY host — the classic version's narrator
/// (BauCuaClassicNarrator), copied for the generation-B client's frames (docs/cong/go88/HOP-DONG-BAU-CUA.md §4–§11): it follows the
/// round as this host reads it (<see cref="BauCuaRoundView"/>) and the database — never another host — and offers each moment to
/// the watchers of this host's sockets bound to the room (<see cref="BauCuaFourReelsWatcher"/>). Client source: BCC =
/// subgames/baucua/scripts/T008/BauCuaController.ts.
/// </summary>
/// <remarks>
/// <para>A round is told as the client plays it: 1404 as it opens — the client shakes 3.3 s, then counts the bets down from 20 s
/// (BCC:740-803); 1401 as new bets come, every <see cref="BetsTold"/>: the gates' totals and, for each bettor listed, what it holds
/// IN ALL on each gate (BCC:1235-1287); 1407 once the round is settled — its dice, its payments, its four cells and its jackpot in ONE
/// frame (BCC:844-946), every gold read from the ledger after the settlement. A round refunded tells each of its bettors here why;
/// its gold comes as the ledger moves it (317).</para>
/// <para>The room lists the players in it here and the round's bettors: no virtual table (the lead, 2026-12-16, as 2009) —
/// <c>tTU</c> counts those listed.</para>
/// <para>🔴 The dice and the four cells are drawn at the open and stored on the round's row (§13): nothing of them leaves before the
/// round's 1407. The soi cầu (<c>tr</c>) holds rounds already finished; <c>jSRs</c>, outside betting only, the cells of the last
/// round finished; the jackpot's <c>jpa</c> changes with a 1407.</para>
/// <para>A socket joining, or one that fell behind, gets the room as it stands (<see cref="RoomAsync"/>), its player's own bets read
/// by key. What it tells is published before the version that tells it: a room read at a version shows every moment told up to
/// it, so what waits up to that version is dropped when it is shown.</para>
/// </remarks>
internal sealed partial class BauCuaFourReelsNarrator(
    [FromKeyedServices(BauCuaFourReelsOptions.GameId)] BauCuaRoundView view,
    [FromKeyedServices(BauCuaFourReelsOptions.GameId)] IBauCuaRoundStore store,
    [FromKeyedServices(BauCuaFourReelsOptions.GameId)] BauCuaHistoryStore history,
    DatabaseWork database,
    IGameSwitches switches,
    BalanceReader balances,
    [FromKeyedServices(BauCuaFourReelsOptions.GameId)] BauCuaJackpot jackpot,
    RetryJitter jitter,
    TimeProvider time,
    [FromKeyedServices(BauCuaFourReelsOptions.GameId)] BauCuaMetrics metrics,
    ILogger<BauCuaFourReelsNarrator> logger) : BackgroundService, IAsyncDisposable
{
    /// <summary>The round's bettors listed in the room, its largest stakes first — beside the players in it here. The classic version's number.</summary>
    public const int BettorsShown = 50;

    /// <summary>How often new bets are told: the classic version's — the client drops a 1401 within 200 ms of the last (BCC:332-341).</summary>
    public static readonly TimeSpan BetsTold = TimeSpan.FromMilliseconds(400);

    /// <summary>A moment — a round opening, its finish — told to a socket later than this after it happened is not told: a room is.</summary>
    public static readonly TimeSpan ToldLateAfter = TimeSpan.FromSeconds(1);

    /// <summary>The pause before a room that could not be read is read again.</summary>
    private static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);

    private static readonly ImmutableArray<long> NoBets = [0, 0, 0, 0, 0, 0];

    private readonly ConcurrentDictionary<BauCuaFourReelsWatcher, byte> _watchers = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly LogThrottle _failures = new(time, LogWindow);
    private readonly LogThrottle _roomFailures = new(time, LogWindow);

    // The game's switch as this host last read it, refreshed every couple of seconds OFF the narration loop. Open until the first
    // read, so a host that just started never closes a live room on a stale snapshot; a failed read keeps the last answer.
    private readonly Platform.GameHost.Tables.GameSwitchCache _switch = new(switches, [BauCuaFourReelsOptions.GameId], time, logger);

    // What has been told, as rooms read it: swapped whole.
    private Told? _told;
    private long _version;
    private int _disposed;
    private Task? _loop;
    private Task? _switching;
    private Task? _supervised;

    // The narration loop's own.
    private long _roundId;
    private Moment _moment;
    private long _betCursor;
    private long _betsToldAt;
    private bool _betsFlushed;
    private long _closingToldFor;

    /// <summary>The narrator's monotonic clock: the deadlines of the moments it offers.</summary>
    public long Timestamp => time.GetTimestamp();

    /// <summary>The players in the room on this host: the lobby row's <c>uC</c>.</summary>
    public long PlayersHere => _watchers.Keys.Select(watcher => watcher.PlayerId).Distinct().LongCount();

    /// <summary>
    /// A socket joined the room (<see cref="BauCuaFourReelsGame"/>): a watcher for its binding, told everything from now on. Its first
    /// turn, once <see cref="BauCuaFourReelsWatcher.Start"/> queues it, is the room.
    /// </summary>
    public BauCuaFourReelsWatcher Watch(long playerId, string displayName, IHouseRoomSocket socket)
    {
        ArgumentNullException.ThrowIfNull(socket);
        var watcher = new BauCuaFourReelsWatcher(this, socket, playerId, displayName);
        _watchers[watcher] = 0;
        return watcher;
    }

    /// <summary>A watcher disposed: its binding ended — the socket left, closed, logged out, or bound elsewhere.</summary>
    public void Leave(BauCuaFourReelsWatcher watcher) => _watchers.TryRemove(watcher, out _);

    /// <summary>
    /// The room as it stands, for one socket (202), in its codec: the player itself — its bets and gold read by key —, the other
    /// players in the room here and the round's bettors with their golds read, the totals and results as last told, the last
    /// finished round's cells outside betting, the jackpot as last told. Before the narrator has a round to tell — the game's
    /// first, or a host just started — the players here alone, waiting: the first round's telling brings every socket a new one.
    /// </summary>
    public async Task<Outgoing[]> RoomAsync(BauCuaFourReelsWatcher watcher, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        var version = Volatile.Read(ref _version);
        var told = Volatile.Read(ref _told) ?? Told.Nothing;
        var round = view.Current;
        // Taking bets by the database's clock as this host reckons it: how long they still are.
        TimeSpan? closesIn = round is { Status: BauCuaRoundStatus.Open } && view.DatabaseNow is { } now && now < round.Times.Closes
            ? round.Times.Closes - now
            : null;
        // Chips lie on the table while the round is played: a refunded or settled round's are taken off by the next start.
        var playing = round is { Status: BauCuaRoundStatus.Open or BauCuaRoundStatus.Closed } ? round : null;
        var thisRound = round is not null && told.RoundId == round.Id;

        // The players in the room: this one, the others here, the round's bettors as last told — once each.
        var others = new Dictionary<long, string>();
        foreach (var other in _watchers.Keys)
        {
            if (other.PlayerId != watcher.PlayerId)
            {
                others.TryAdd(other.PlayerId, other.DisplayName);
            }
        }

        foreach (var bettor in thisRound ? told.Bettors : [])
        {
            if (bettor.PlayerId != watcher.PlayerId)
            {
                others[bettor.PlayerId] = bettor.DisplayName;
            }
        }

        long[] listed = [watcher.PlayerId, .. others.Keys];
        IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>> stakes = new Dictionary<long, IReadOnlyDictionary<int, long>>();
        if (playing is { } played)
        {
            stakes = await database.BoundedAsync(token => store.ReadPlayerStakesAsync(played.Id, listed, token), cancellationToken);
        }

        var golds = await Task.WhenAll(listed.Select(playerId => balances.AskAsync(playerId, cancellationToken)));
        var players = new List<BauCuaFourReelsPlayer>(listed.Length);
        for (var i = 0; i < listed.Length; i++)
        {
            var name = i == 0 ? watcher.DisplayName : others[listed[i]];
            players.Add(new BauCuaFourReelsPlayer(listed[i], name, golds[i].Gold, Avatars.UrlFor(listed[i]), Stakes(stakes.GetValueOrDefault(listed[i]))));
        }

        var room = new BauCuaFourReelsTable(
            closesIn is null ? BauCuaFourReelsPhase.Waiting : BauCuaFourReelsPhase.Betting,
            closesIn is { } left ? (long)Math.Max(0, left.TotalMilliseconds) : 0,
            players,
            players.Count,
            playing is not null && thisRound ? told.Totals : NoBets,
            told.Results,
            // 🔴 §13: the cells of a round finished, never while a round takes bets.
            closesIn is null ? told.Cells : null,
            told.Pot);

        watcher.Shown(version);
        return Encode(watcher.Codec, BauCuaFourReelsFrames.JoinTableInfo(room));
    }

    /// <summary>
    /// A chat line of the room (<see cref="BauCuaFourReelsChatCommand"/>), told under its writer's uid and name to every socket in it
    /// here — its writer's too: the client shows a line only when it comes back. Any thread. Kept nowhere: a room carries no chat.
    /// </summary>
    public void TellChat(long writerId, string displayName, string line) =>
        OfferAll([BauCuaFourReelsFrames.Chat(writerId, line, displayName)]);

    /// <summary>A socket took a room in place of what was told it.</summary>
    public void FellBehind(string why) => metrics.Behind(why);

    public void RoomFailed(Exception exception)
    {
        if (_roomFailures.TryWrite(out var heldBack))
        {
            if (DatabaseWork.IsTransient(exception))
            {
                Log.RoomUnavailable(logger, DatabaseWork.Describe(exception), heldBack);
            }
            else
            {
                Log.RoomFailed(logger, exception, heldBack);
            }
        }
    }

    /// <summary>A socket's room could not be read: its turn comes again after a pause, once at a time.</summary>
    public void RetryRoom(BauCuaFourReelsWatcher watcher)
    {
        if (watcher.TryBeginRetry())
        {
            _ = RetryLaterAsync(watcher);
        }
    }

    /// <summary>Narrating and supervised from HERE, before the host serves: since .NET 10 ExecuteAsync starts later.</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var stop = _stop.Token;
        _loop = NarrateAsync(stop);
        _switching = _switch.RunAsync(stop);
        _supervised = BackgroundLoops.SuperviseAsync("Bau Cua FourReels' narrator", stop, _loop, _switching);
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
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await view.NextReadAsync(stop);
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
                        Log.NarrationUnavailable(logger, DatabaseWork.Describe(ex), heldBack);
                    }
                    else
                    {
                        Log.NarrationFailed(logger, ex, heldBack);
                    }
                }
            }
        }
    }

    /// <summary>One look at the round, after a read of the view: what happened since the last is told, in order.</summary>
    private async Task StepAsync(CancellationToken stop)
    {
        if (view.Current is not { } round || view.DatabaseNow is not { } now)
        {
            return;
        }

        if (round.Id != _roundId)
        {
            await NewRoundAsync(round, stop);
        }

        switch (round.Status)
        {
            case BauCuaRoundStatus.Open:
                if (_moment == Moment.None)
                {
                    TellStart(round, now);
                }

                if (now >= round.Times.Betting && time.GetElapsedTime(_betsToldAt) >= BetsTold)
                {
                    await TellBetsAsync(round, stop);
                }

                break;

            case BauCuaRoundStatus.Closed or BauCuaRoundStatus.Settled:
                if (!_betsFlushed)
                {
                    // The bets of its last moments, told before its finish: the totals the room shows hold every bet.
                    await TellBetsAsync(round, stop);
                    _betsFlushed = true;
                }

                if (round.Status == BauCuaRoundStatus.Settled && _moment < Moment.Finished)
                {
                    await TellFinishAsync(round, stop);
                }

                break;

            case BauCuaRoundStatus.Voided:
                if (_moment < Moment.Refunded)
                {
                    await TellRefundAsync(round, stop);
                }

                break;

            // Voiding: the bets are frozen and the refund comes; nothing to tell yet.
        }

        // The game closed from the operator's switch (§11): once this round has shown its result and its time is over — when the
        // next 1404 would have come, so the result plays out first — the sockets in the room are told the room is closed, and
        // the client goes back to the lobby. Told once per round; a new round — which opens only while the switch is open — clears
        // it by its id. The switch is read OFF this loop (GameSwitchCache, ~2 s).
        if (_moment is Moment.Finished or Moment.Refunded && _closingToldFor != round.Id && now >= round.Times.Ends
            && !_watchers.IsEmpty && _switch.ReadClosed(BauCuaFourReelsOptions.GameId))
        {
            _closingToldFor = round.Id;
            TellClosed();
        }
    }

    /// <summary>
    /// A round this narrator has not followed yet: the results and the last finished round's cells read again — the one before
    /// may have been finished while it looked away —, the jackpot read, and, when the round before was not told to its end, every
    /// socket gets the room as it stands.
    /// </summary>
    private async Task NewRoundAsync(BauCuaRoundRecord round, CancellationToken stop)
    {
        var first = _roundId == 0;
        var unfinished = !first && _moment is not (Moment.Finished or Moment.Refunded);
        var (results, cells) = await ReadResultsAsync(round, stop);
        // Never holds the round up: not read in time, the jackpot as last told (BauCuaJackpot.ReadBudget).
        var pot = await jackpot.PotAsync(Volatile.Read(ref _told)?.Pot, stop);

        _roundId = round.Id;
        _betCursor = 0;
        _betsToldAt = 0;
        _betsFlushed = false;
        Publish(new Told(round.Id, results, cells, NoBets, [], pot));

        // First seen mid-way (the host just started): nothing of what already happened is told — a socket's room shows it.
        _moment = first ? MomentOf(round) : Moment.None;
        if (first || unfinished)
        {
            StaleAll();
        }
    }

    /// <summary>What of <paramref name="round"/> had happened, for a narrator that saw none of it: its finish is told only once it is settled.</summary>
    private static Moment MomentOf(BauCuaRoundRecord round) => round.Status switch
    {
        BauCuaRoundStatus.Settled => Moment.Finished,
        BauCuaRoundStatus.Voided => Moment.Refunded,
        _ => Moment.Opened,
    };

    /// <summary>1404, unless seen too late to count down with: the client counts 20 s from the frame, not from the open.</summary>
    private void TellStart(BauCuaRoundRecord round, DateTimeOffset now)
    {
        _moment = Moment.Opened;
        var late = now - round.Times.Opens;
        if (late > ToldLateAfter || now >= round.Times.Closes)
        {
            StaleAll();
            return;
        }

        OfferAll([BauCuaFourReelsFrames.StartGame()], staleAfter: Deadline(ToldLateAfter - late));
    }

    /// <summary>
    /// The bets put down since the last telling (1401): every gate's total, and each bettor listed who bet since, with what it holds
    /// IN ALL on each gate and its gold after — read from the ledger. Nothing when none came.
    /// </summary>
    private async Task TellBetsAsync(BauCuaRoundRecord round, CancellationToken stop)
    {
        _betsToldAt = time.GetTimestamp();
        var bets = await database.BackgroundAsync(token => store.ReadBetsAfterAsync(round.Id, _betCursor, token), stop);
        if (bets.Count == 0)
        {
            return;
        }

        var read = await database.BackgroundAsync(token => store.ReadGateTotalsAsync(round.Id, token), stop);
        var bettors = await BettorsAsync(round.Id, stop);
        var golds = await GoldsAsync([.. bettors.Select(bettor => bettor.PlayerId)], stop);

        // Nothing awaited from here.
        _betCursor = bets[^1].BetId;
        var totals = Totals(read);
        Publish(Volatile.Read(ref _told)! with { Totals = totals, Bettors = bettors });

        var listed = bettors.ToDictionary(bettor => bettor.PlayerId);
        var changed = new List<BauCuaFourReelsBettor>();
        foreach (var playerId in bets.Select(bet => bet.PlayerId).Distinct())
        {
            if (listed.TryGetValue(playerId, out var bettor))
            {
                changed.Add(new BauCuaFourReelsBettor(playerId, golds[playerId], bettor.Bets));
            }
        }

        OfferAll([BauCuaFourReelsFrames.OthersBet(totals, changed, People(bettors))]);
    }

    /// <summary>
    /// 1407 once the round is settled — its result published first, so a room read from now on shows it: its dice, its bettors
    /// listed paid, and to each player here who bet and is not listed, its own payment beside theirs — every gold read from the
    /// ledger after the settlement, what each got back from the round's dice and stakes by the game's own rule —, its four cells,
    /// and its jackpot: the pop and its shares, or the pool after the round; while the jackpot is off, 0 and nobody (L-B5). A
    /// socket whose turn comes later than <see cref="ToldLateAfter"/> after it gets a room instead, which carries the result.
    /// </summary>
    private async Task TellFinishAsync(BauCuaRoundRecord round, CancellationToken stop)
    {
        var cells = CellsOf(round);
        var bettors = await BettorsAsync(round.Id, stop);
        var listedGolds = await GoldsAsync([.. bettors.Select(bettor => bettor.PlayerId)], stop);
        var watchers = _watchers.Keys.ToList();
        var watching = watchers.Select(watcher => watcher.PlayerId).Where(id => bettors.All(bettor => bettor.PlayerId != id)).Distinct().ToList();
        var stakes = watching.Count == 0
            ? new Dictionary<long, IReadOnlyDictionary<int, long>>()
            : await database.BackgroundAsync(token => store.ReadPlayerStakesAsync(round.Id, watching, token), stop);
        var golds = stakes.Count == 0 ? new Dictionary<long, long>() : await GoldsAsync([.. stakes.Keys], stop);
        var popped = await jackpot.PoppedAsync(round.Id, stop);
        var pot = popped?.PotAfter ?? await jackpot.PotAsync(Volatile.Read(ref _told)?.Pot, stop);

        // Nothing awaited from here.
        _moment = Moment.Finished;
        var dice = Wire(round.Dice);
        var told = Volatile.Read(ref _told)!;
        var results = told.Results.Add(dice);
        Publish(told with
        {
            Results = results.Length > BauCuaFourReelsWire.ResultsShown ? results.RemoveAt(0) : results,
            Cells = cells,
            Bettors = bettors,
            Pot = pot,
        });

        var shown = pot is not { } amount
            ? BauCuaFourReelsJackpot.Off(cells)
            : popped is { } pop
                ? new BauCuaFourReelsJackpot(cells, true, amount, pop.Winners)
                : new BauCuaFourReelsJackpot(cells, false, amount, []);
        var payees = bettors.Select(bettor => new BauCuaFourReelsPayee(bettor.PlayerId, listedGolds[bettor.PlayerId], Returned(bettor.Bets, round.Dice))).ToList();
        var version = Interlocked.Increment(ref _version);
        var staleAfter = Deadline(ToldLateAfter);
        var shared = new Encoded([BauCuaFourReelsFrames.FinishGame(dice, payees, shown)]);
        foreach (var watcher in watchers)
        {
            if (stakes.TryGetValue(watcher.PlayerId, out var own) && Stakes(own) is { Count: > 0 } mine)
            {
                // Its own payment beside the others': the client finds it by its uid.
                var me = new BauCuaFourReelsPayee(watcher.PlayerId, golds[watcher.PlayerId], Returned(mine, round.Dice));
                watcher.Offer(version, Encode(watcher.Codec, BauCuaFourReelsFrames.FinishGame(dice, [.. payees, me], shown)), staleAfter: staleAfter);
            }
            else
            {
                watcher.Offer(version, shared.For(watcher.Codec), staleAfter: staleAfter);
            }
        }
    }

    /// <summary>
    /// A round refunded whole: each player here who bet in it is told why (E8-i) — kept through any room, for no room shows a
    /// refund; its gold comes as the ledger moves it (317). The next round's start takes the round's chips off every table.
    /// </summary>
    private async Task TellRefundAsync(BauCuaRoundRecord round, CancellationToken stop)
    {
        var watchers = _watchers.Keys.ToList();
        var watching = watchers.Select(watcher => watcher.PlayerId).Distinct().ToList();
        var stakes = watching.Count == 0
            ? new Dictionary<long, IReadOnlyDictionary<int, long>>()
            : await database.BackgroundAsync(token => store.ReadPlayerStakesAsync(round.Id, watching, token), stop);
        _moment = Moment.Refunded;

        var version = Interlocked.Increment(ref _version);
        var refunded = new Encoded([BauCuaFourReelsFrames.Error(BauCuaMessages.Voided(round.Gn))]);
        foreach (var watcher in watchers)
        {
            if (stakes.TryGetValue(watcher.PlayerId, out var own) && own.Values.Any(amount => amount > 0))
            {
                watcher.Offer(version, refunded.For(watcher.Codec), kept: true);
            }
        }
    }

    /// <summary>The room closed (§11): every socket in it is told so, once, and nothing after — the page goes back to the lobby.</summary>
    private void TellClosed()
    {
        var version = Interlocked.Increment(ref _version);
        var closed = new Encoded([BauCuaFourReelsFrames.Closed(BauCuaFourReelsGame.NotServed)]);
        foreach (var watcher in _watchers.Keys)
        {
            watcher.End(version, closed.For(watcher.Codec));
            _watchers.TryRemove(watcher, out _);
        }
    }

    /// <summary>
    /// The round's bettors listed in the room: its largest stakes (test accounts and the crowd left out), each with what it holds on
    /// each gate — never a gold the narrator made up: golds are read where they are told.
    /// </summary>
    private async Task<ImmutableArray<BauCuaFourReelsPlayer>> BettorsAsync(long roundId, CancellationToken stop)
    {
        var top = await database.BackgroundAsync(token => history.ReadTopBettorsAsync(roundId, BettorsShown, token), stop);
        if (top.Count == 0)
        {
            return [];
        }

        var ids = top.Select(player => player.PlayerId).ToList();
        var stakes = await database.BackgroundAsync(token => store.ReadPlayerStakesAsync(roundId, ids, token), stop);
        return [.. top.Select(player => new BauCuaFourReelsPlayer(player.PlayerId, player.DisplayName, 0, Avatars.UrlFor(player.PlayerId), Stakes(stakes.GetValueOrDefault(player.PlayerId))))];
    }

    /// <summary>Everyone the room lists: the players here and the bettors listed, once each (<c>tTU</c>).</summary>
    private long People(IEnumerable<BauCuaFourReelsPlayer> bettors) =>
        _watchers.Keys.Select(watcher => watcher.PlayerId).Concat(bettors.Select(bettor => bettor.PlayerId)).Distinct().LongCount();

    /// <summary>Each player's gold, read together; a player without a balance is a fault, never shown as 0 (CLAUDE.md rule 20).</summary>
    private async Task<Dictionary<long, long>> GoldsAsync(IReadOnlyCollection<long> playerIds, CancellationToken stop)
    {
        if (playerIds.Count == 0)
        {
            return [];
        }

        var read = (await database.BackgroundBalancesAsync(playerIds, stop)).ToDictionary(balance => balance.PlayerId, balance => balance.Gold);
        foreach (var playerId in playerIds)
        {
            if (!read.ContainsKey(playerId))
            {
                throw new InvalidOperationException($"No balance was read for player {playerId}.");
            }
        }

        return read;
    }

    /// <summary>The results and the newest finished round's cells a room shows while this narrator follows <paramref name="round"/> (<see cref="Shown"/>).</summary>
    private async Task<(ImmutableArray<BauCuaDice> Results, IReadOnlyList<int>? Cells)> ReadResultsAsync(BauCuaRoundRecord round, CancellationToken stop)
    {
        var newestFirst = await database.BackgroundAsync(token => history.ReadLastResultsAsync(BauCuaFourReelsWire.ResultsShown + 1, token), stop);
        return Shown(newestFirst, round.Gn, round.Status == BauCuaRoundStatus.Settled);
    }

    /// <summary>
    /// Of <paramref name="newestFirst"/> — the history's rounds past their reveal, newest first —, the results a room shows while the
    /// round of <paramref name="roundGn"/> is followed, oldest first, at most the soi cầu's, and the newest one's four cells. That round's
    /// own only once <paramref name="settled"/>: 🔴 the database shows a result from its reveal, the client from its 1407 (§13) — a host
    /// that starts while the round is locked must not show it.
    /// </summary>
    internal static (ImmutableArray<BauCuaDice> Results, IReadOnlyList<int>? Cells) Shown(IReadOnlyList<BauCuaResultRecord> newestFirst, long roundGn, bool settled)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        var finished = newestFirst
            .Where(result => result.Gn != roundGn || settled)
            .Take(BauCuaFourReelsWire.ResultsShown)
            .ToList();
        IReadOnlyList<int>? cells = finished.Count > 0 && finished[0].Reels is { } reels ? Cells(reels) : null;
        return ([.. Enumerable.Reverse(finished).Select(result => Wire(result.Dice))], cells);
    }

    /// <summary>What a player's stakes get back from <paramref name="dice"/>: the game's own rule (Paytable), stake included.</summary>
    private static long Returned(IReadOnlyList<BauCuaStake> stakes, Dice dice) =>
        stakes.Sum(stake => stake.Amount * Paytable.ReturnMultiple((Animal)stake.Gate, dice));

    /// <summary>The round's four cells: always four on a round of 2012 (V640's CHECK).</summary>
    private static IReadOnlyList<int> CellsOf(BauCuaRoundRecord round) =>
        round.Reels is { } reels && Cells(reels) is { } cells
            ? cells
            : throw new InvalidOperationException($"Round {round.Id} of game {BauCuaFourReelsOptions.GameId} has no four cells.");

    private static IReadOnlyList<int>? Cells(BauCuaReels reels) =>
        reels is { Third: { } third, Fourth: { } fourth } ? [(int)reels.First, (int)reels.Second, (int)third, (int)fourth] : null;

    private void OfferAll(JsonArray[] frames, long staleAfter = BauCuaFourReelsWatcher.Never, bool kept = false)
    {
        var version = Interlocked.Increment(ref _version);
        var encoded = new Encoded(frames);
        foreach (var watcher in _watchers.Keys)
        {
            watcher.Offer(version, encoded.For(watcher.Codec), kept: kept, staleAfter: staleAfter);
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

    /// <summary>Published before the version that tells it is taken (<see cref="RoomAsync"/> reads the version first).</summary>
    private void Publish(Told told) => Volatile.Write(ref _told, told);

    /// <summary>The narrator's monotonic instant <paramref name="left"/> from now.</summary>
    private long Deadline(TimeSpan left) => time.GetTimestamp() + (long)(Math.Max(0, left.TotalSeconds) * time.TimestampFrequency);

    private async Task RetryLaterAsync(BauCuaFourReelsWatcher watcher)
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

    private static ImmutableArray<long> Totals(IReadOnlyDictionary<int, long> read) =>
        [.. Enumerable.Range(0, Gates.Count).Select(gate => read.GetValueOrDefault(gate))];

    private static IReadOnlyList<BauCuaStake> Stakes(IReadOnlyDictionary<int, long>? held) =>
        held is null ? [] : [.. held.Where(gate => gate.Value > 0).OrderBy(gate => gate.Key).Select(gate => new BauCuaStake(gate.Key, gate.Value))];

    /// <summary>The three dice as family gates (0..5): the frames name each by its generation-B eid.</summary>
    private static BauCuaDice Wire(Dice dice) => new((int)dice.First, (int)dice.Second, (int)dice.Third);

    /// <summary>What of the round being narrated has been told.</summary>
    private enum Moment
    {
        None,
        Opened,
        Finished,
        Refunded,
    }

    /// <param name="Results">The results shown, oldest first, at most <see cref="BauCuaFourReelsWire.ResultsShown"/>: rounds finished.</param>
    /// <param name="Cells">The four cells of the last round finished (family gates); null for none.</param>
    /// <param name="Totals">The gates' totals of round <paramref name="RoundId"/>, by family gate, as last told.</param>
    /// <param name="Bettors">Its bettors listed, as last told — their golds read where they are shown.</param>
    /// <param name="Pot">The jackpot's pool as last told (none: the jackpot is off).</param>
    private sealed record Told(long RoundId, ImmutableArray<BauCuaDice> Results, IReadOnlyList<int>? Cells, ImmutableArray<long> Totals, ImmutableArray<BauCuaFourReelsPlayer> Bettors, long? Pot)
    {
        /// <summary>Before the first round this narrator saw: no round, no result, nobody but the players here.</summary>
        public static Told Nothing { get; } = new(0, [], null, NoBets, [], null);
    }

    /// <summary>Frames, encoded once per frame type, for every socket of that type.</summary>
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
        [LoggerMessage(Level = LogLevel.Warning, Message = "Bau Cua FourReels' narration could not read the database: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void NarrationUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Bau Cua FourReels' narration failed; {HeldBack} more such failures since the last line")]
        public static partial void NarrationFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A Bau Cua FourReels room could not be read: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void RoomUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "A Bau Cua FourReels room could not be read; {HeldBack} more such failures since the last line")]
        public static partial void RoomFailed(ILogger logger, Exception exception, long heldBack);
    }
}
