using System.Text.Json.Nodes;
using Games.Blackjack;
using Platform.Core.Identity;
using Platform.GameHost.Games.House;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Blackjack;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.Blackjack;

namespace Platform.GameHost.Games.Blackjack;

/// <summary>
/// Tells each table what happens at it (docs/HOP-DONG-BLACKJACK.md). Every game host runs one — whichever host takes a command and whichever
/// drives, the database is the truth — and every <see cref="Tick"/>, or at once when this host has just written (<see cref="Wake"/>), it reads
/// the rooms' numbers and tells the sockets bound to a table on THIS host what was written there since. Everything told is public and
/// committed, so it is one narration for the whole table. It also keeps its watchers' seats alive, and tells the lobby what it last saw.
/// </summary>
internal sealed partial class BlackjackNarrator : BackgroundService, IAsyncDisposable
{
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);

    /// <summary>How often a watched seat is told alive: well within <see cref="BlackjackRoundStore.SeatKept"/>.</summary>
    public static readonly TimeSpan TouchEvery = TimeSpan.FromSeconds(5);

    private readonly BlackjackRoundStore _store;
    private readonly DatabaseWork _database;
    private readonly BalanceReader _balances;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly LogThrottle _failures;
    private readonly LogThrottle _snapshotFailures;
    private readonly GameSwitchCache _switch;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();
    private readonly Dictionary<short, HashSet<BlackjackWatcher>> _watchers = [];
    private readonly Dictionary<short, long> _told = [];
    private readonly SemaphoreSlim _wake = new(0, 1);
    private Dictionary<short, BlackjackRoomLook> _rooms = [];
    private Task? _loop;
    private Task? _switching;
    private Task? _supervised;
    private int _disposed;
    private long _touchDue;

    public BlackjackNarrator(BlackjackRoundStore store, DatabaseWork database, BalanceReader balances, IGameSwitches switches, TimeProvider time, ILogger<BlackjackNarrator> logger)
    {
        _store = store;
        _database = database;
        _balances = balances;
        _time = time;
        _logger = logger;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
        _snapshotFailures = new LogThrottle(time, TimeSpan.FromSeconds(10));
        _switch = new GameSwitchCache(switches, [BlackjackWire.GameId], time, logger);
    }

    /// <summary>Whether game 13's switch is open as this host last read it. The lobby and the joins answer from it; the rounds read the switch themselves.</summary>
    public bool IsOpen => _switch.IsOpen(BlackjackWire.GameId);

    /// <summary>Who the lobby's row counts at a table (<c>uC</c>), as last read.</summary>
    public int SeatsTaken(short room)
    {
        lock (_gate)
        {
            return _rooms.TryGetValue(room, out var look) ? look.SeatsTaken : 0;
        }
    }

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        _loop = NarrateAsync(_stop.Token);
        _switching = _switch.RunAsync(_stop.Token);
        _supervised = BackgroundLoops.SuperviseAsync("Blackjack's narrator", _stop.Token, _loop, _switching);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Tells the tables until the host is disposed: the sockets still open through the drain still play.</summary>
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
        _wake.Dispose();
        Dispose();
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => _supervised ?? Task.CompletedTask;

    /// <summary>Work loop, a join the game accepted: the socket watches the table from now on, its first turn the snapshot — after the join's answer.</summary>
    public BlackjackWatcher Join(short room, Session session, IHouseRoomSocket socket)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(socket);
        var watcher = new BlackjackWatcher(this, socket, room, session.PlayerId);
        lock (_gate)
        {
            if (!_watchers.TryGetValue(room, out var watchers))
            {
                _watchers[room] = watchers = [];
            }

            watchers.Add(watcher);
        }

        watcher.Stale();
        return watcher;
    }

    /// <summary>A watch disposed: its binding ended, and the table forgets it.</summary>
    public void Leave(BlackjackWatcher watcher)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        lock (_gate)
        {
            if (_watchers.TryGetValue(watcher.Room, out var watchers))
            {
                watchers.Remove(watcher);
            }
        }
    }

    /// <summary>This host has just committed something at a table: tell it now, not at the next tick. Never waits or throws.</summary>
    public void Wake()
    {
        try
        {
            if (_wake.CurrentCount == 0)
            {
                _wake.Release();
            }
        }
        catch (Exception ex) when (ex is SemaphoreFullException or ObjectDisposedException)
        {
            // Already woken, or the host is ending: the tick tells it.
        }
    }

    public void SnapshotFailed(Exception exception)
    {
        if (_snapshotFailures.TryWrite(out var heldBack))
        {
            Log.SnapshotFailed(_logger, exception, heldBack);
        }
    }

    public Task PauseAsync(TimeSpan pause) => Task.Delay(pause, _time, _stop.Token);

    /// <summary>
    /// The table's snapshot for a socket: the 202, read in one snapshot of the database — 🔴 which does not read the hole card — and, while
    /// bets are taken, what the client cannot get from a 202 when it has just come (Q10; …FullScreenGameView.ts:986-988): the 1000 that
    /// lets it bet, and the bets already down.
    /// </summary>
    public async Task<BlackjackSnapshot> SnapshotAsync(BlackjackWatcher watcher, TimeSpan quiet, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        var read = await _database.BoundedAsync(token => _store.ReadTableAsync(watcher.Room, token), cancellationToken);
        var golds = (await Task.WhenAll(read.Seats.Select(seat => _balances.AskAsync(seat.PlayerId, cancellationToken))))
            .ToDictionary(balance => balance.PlayerId, balance => balance.Gold);
        var table = BlackjackNarration.Snapshot(read, golds, watcher.PlayerId);
        var betting = BlackjackNarration.BettingAfter(read, golds, quiet);
        return new BlackjackSnapshot(new BlackjackOutgoing(table), new BlackjackOutgoing(betting), read.Seq);
    }

    private async Task NarrateAsync(CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    await TellAsync(stop);
                }
                catch (Exception ex) when (!stop.IsCancellationRequested)
                {
                    if (_failures.TryWrite(out var heldBack))
                    {
                        Log.ReadFailed(_logger, ex, heldBack);
                    }
                }

                await WaitForWakeOrTickAsync(stop);
            }
        }
        catch (Exception) when (stop.IsCancellationRequested)
        {
            // The host is disposed: a read in flight then may throw its own failure, never a fault of the host's.
        }
    }

    private async Task WaitForWakeOrTickAsync(CancellationToken stop)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var tick = Task.Delay(Tick, _time, linked.Token);
        var woken = _wake.WaitAsync(linked.Token);
        await Task.WhenAny(tick, woken);
        await linked.CancelAsync();
        await Task.WhenAll(tick, woken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    private async Task TellAsync(CancellationToken stop)
    {
        var look = await _database.BackgroundAsync(_store.LookAtRoomsAsync, stop);
        List<(short Room, long After)> toRead = [];
        long[] players;
        lock (_gate)
        {
            _rooms = look.Rooms.ToDictionary(room => room.Room);
            foreach (var room in look.Rooms)
            {
                if (!_told.TryGetValue(room.Room, out var told))
                {
                    // A narrator that starts starts here: what was told before it is no news.
                    _told[room.Room] = room.Seq;
                }
                else if (room.Seq > told)
                {
                    if (_watchers.TryGetValue(room.Room, out var watchers) && watchers.Count > 0)
                    {
                        toRead.Add((room.Room, told));
                    }
                    else
                    {
                        _told[room.Room] = room.Seq;
                    }
                }
            }

            players = [.. _watchers.Values.SelectMany(watchers => watchers).Select(watcher => watcher.PlayerId).Distinct()];
        }

        foreach (var (room, after) in toRead)
        {
            var rows = await _database.BackgroundAsync(token => _store.ReadToldAsync(room, after, ReadBound, token), stop);
            Offer(room, rows);
        }

        if (_time.GetTimestamp() >= _touchDue && players.Length > 0)
        {
            await _database.BackgroundAsync(
                async token =>
                {
                    await _store.TouchSeatsAsync(players, token);
                    return true;
                },
                stop);
            _touchDue = _time.GetTimestamp() + (long)(TouchEvery.TotalSeconds * _time.TimestampFrequency);
        }
    }

    private void Offer(short room, IReadOnlyList<BlackjackToldRow> rows)
    {
        foreach (var row in rows)
        {
            BlackjackWatcher[] watchers;
            lock (_gate)
            {
                _told[room] = row.Seq;
                watchers = _watchers.TryGetValue(room, out var bound) ? [.. bound] : [];
            }

            if (row.Told.Kind == BlackjackToldKind.Voided)
            {
                foreach (var watcher in watchers)
                {
                    watcher.Stale();
                }

                continue;
            }

            var frames = new BlackjackOutgoing(BlackjackNarration.FramesOf(row.Told));
            foreach (var watcher in watchers)
            {
                // A dismissal is its player's alone; all the rest is the table's.
                if (row.Told.Kind != BlackjackToldKind.Dismissed || row.Told.PlayerId == watcher.PlayerId)
                {
                    watcher.Offer(row.Seq, frames);
                }
            }
        }
    }

    /// <summary>What one read of a room tells at the most: a socket behind by more takes a snapshot anyway.</summary>
    private const int ReadBound = 256;

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Blackjack's tables could not be read; tried again at the next tick ({HeldBack} held back)")]
        public static partial void ReadFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A Blackjack table's snapshot could not be read; tried again after a pause ({HeldBack} held back)")]
        public static partial void SnapshotFailed(ILogger logger, Exception exception, long heldBack);
    }
}

/// <summary>From what the store keeps to what the client reads: pure, and the one place the two meet.</summary>
internal static class BlackjackNarration
{
    private const long NoTime = 0;

    /// <summary>The frames of one thing told. 🔴 The store keeps the up card alone until the settlement; nothing here could add the other.</summary>
    public static IReadOnlyList<JsonArray> FramesOf(BlackjackTold told)
    {
        ArgumentNullException.ThrowIfNull(told);
        return told.Kind switch
        {
            BlackjackToldKind.BettingOpened => [BlackjackFrames.BettingOpened(told.Milliseconds ?? NoTime)],
            BlackjackToldKind.BetPlaced => [BlackjackFrames.BetPlaced(told.PlayerId!.Value, told.Total!.Value, told.Gold!.Value)],
            BlackjackToldKind.PairPlaced => [BlackjackFrames.PairPlaced(told.PlayerId!.Value, told.TargetId!.Value, told.Total!.Value, told.Gold!.Value, told.Amount!.Value)],
            BlackjackToldKind.Dealt => [BlackjackFrames.Dealt(told.DealerCards![0], [.. told.Entries!.Select(Entry)], told.Milliseconds ?? NoTime)],
            BlackjackToldKind.TurnChanged => [BlackjackFrames.TurnChanged(told.Last is { } last ? Entry(last) : null, told.TurnPlayer!.Value)],
            BlackjackToldKind.EvenMoney => [BlackjackFrames.EvenMoney(told.PlayerId!.Value, told.Gold!.Value, told.Amount!.Value)],
            BlackjackToldKind.InsuranceBought => [BlackjackFrames.InsuranceBought(told.PlayerId!.Value, told.Total!.Value, told.Gold!.Value)],
            BlackjackToldKind.Surrendered => [BlackjackFrames.Surrendered(told.PlayerId!.Value, told.Amount!.Value, told.Net!.Value, told.Gold!.Value)],
            BlackjackToldKind.Hit => [BlackjackFrames.Hit(Entry(told.Entry!))],
            BlackjackToldKind.StoodFirstHand => [BlackjackFrames.StoodFirstHand(told.PlayerId!.Value)],
            BlackjackToldKind.Split => [BlackjackFrames.Split(Entry(told.Entry!))],
            BlackjackToldKind.Doubled => [BlackjackFrames.Doubled(Entry(told.Entry!))],
            BlackjackToldKind.Finished => [BlackjackFrames.Finished(told.DealerCards!, [.. told.Entries!.Select(Entry)], told.Last is { } last ? Entry(last) : null)],
            BlackjackToldKind.PlayerJoined => [BlackjackFrames.PlayerJoined(told.PlayerId!.Value, told.DisplayName!, Avatars.UrlFor(told.PlayerId.Value), told.Gold!.Value, told.Seat!.Value)],
            BlackjackToldKind.PlayerLeft => [BlackjackFrames.PlayerLeft(told.PlayerId!.Value)],
            BlackjackToldKind.Dismissed => [BlackjackFrames.Dismissed(told.Words!)],
            BlackjackToldKind.Chat => [BlackjackFrames.Chat(told.PlayerId!.Value, told.Words!)],
            _ => throw new ArgumentOutOfRangeException(nameof(told), told.Kind, "Nothing the client reads."),
        };
    }

    /// <summary>What a socket is shown as it comes: the 202. While bets are taken, <see cref="BettingAfter"/> follows it.</summary>
    public static IReadOnlyList<JsonArray> Snapshot(BlackjackTableRead read, IReadOnlyDictionary<long, long> golds, long playerId)
    {
        var limits = new TableLimits(read.Stake);
        var phase = read.Status switch
        {
            BlackjackRoundStatus.Betting or BlackjackRoundStatus.Dealing => BlackjackPhase.Betting,
            BlackjackRoundStatus.Checking => BlackjackPhase.Checking,
            BlackjackRoundStatus.Playing or BlackjackRoundStatus.DealerTurn => BlackjackPhase.Playing,
            BlackjackRoundStatus.Settled => BlackjackPhase.Finished,
            _ => BlackjackPhase.Waiting,
        };
        var remaining = phase switch
        {
            BlackjackPhase.Checking => Milliseconds(Least(read.Remaining - TimeSpan.FromSeconds(0.5), BlackjackClock.CheckingBar)),
            BlackjackPhase.Playing => Milliseconds(Least(read.Remaining - BlackjackClock.TurnMargin, BlackjackClock.Turn)),
            BlackjackPhase.Waiting => 0,
            _ => Milliseconds(read.Remaining),
        };

        var seats = new List<BlackjackSeatView>(read.Seats.Count);
        for (var index = 0; index < read.Seats.Count; index++)
        {
            var seat = read.Seats[index];
            var player = read.Players.FirstOrDefault(row => row.PlayerId == seat.PlayerId);
            var inRound = player is { Exit: SeatExit.None };
            var hands = player?.Hands ?? [];

            // Before the deal, the bet stands in an empty hand: the client reads its total from bH (…FullScreenGameView.ts:1024-1031).
            var hand = hands.Count > 0 ? View(hands[0]) : player is not null ? new BlackjackHandView([], player.Bet, false) : null;
            seats.Add(new BlackjackSeatView(
                seat.PlayerId,
                seat.DisplayName,
                Avatars.UrlFor(seat.PlayerId),
                golds.GetValueOrDefault(seat.PlayerId),
                seat.Seat,
                StateOf(read, player),
                inRound,
                hand,
                hands.Count > 1 ? View(hands[1]) : null,
                player?.Insurance ?? 0,
                [.. read.Pairs.Where(pair => pair.BettorId == seat.PlayerId).Select(pair => new BlackjackPairView(pair.TargetId, pair.Amount))]));
        }

        var resume = read.Players.Any(row => row.PlayerId == playerId && row.Exit == SeatExit.None);
        return
        [
            BlackjackFrames.JoinTableInfo(new BlackjackTableView(
                read.Stake,
                phase,
                remaining,
                limits.MaximumBet,
                Milliseconds(BlackjackClock.Turn),
                resume,
                read.DealerUp,
                seats)),
        ];
    }

    /// <summary>
    /// While bets are taken, what lets a socket that just came bet at once, <paramref name="quiet"/> from now (Q10): the 202 cannot put the client in its betting
    /// state (…FullScreenGameView.ts:986-988), a 1000 does. Too little time left to be worth a bet: nothing, and the deal's frames follow.
    /// </summary>
    public static IReadOnlyList<JsonArray> BettingAfter(BlackjackTableRead read, IReadOnlyDictionary<long, long> golds, TimeSpan quiet)
    {
        var left = read.Remaining - quiet;
        if (read.Status != BlackjackRoundStatus.Betting || left < TimeSpan.FromMilliseconds(500))
        {
            return [];
        }

        List<JsonArray> frames = [BlackjackFrames.BettingOpened(Milliseconds(left))];
        foreach (var player in read.Players)
        {
            frames.Add(BlackjackFrames.BetPlaced(player.PlayerId, player.Bet, golds.GetValueOrDefault(player.PlayerId)));
        }

        foreach (var pair in read.Pairs)
        {
            frames.Add(BlackjackFrames.PairPlaced(
                pair.BettorId,
                pair.TargetId,
                read.Pairs.Where(other => other.TargetId == pair.TargetId).Sum(other => other.Amount),
                golds.GetValueOrDefault(pair.BettorId),
                pair.Amount));
        }

        return frames;
    }

    private static BlackjackPlayerState StateOf(BlackjackTableRead read, BlackjackPlayerRow? player) =>
        player switch
        {
            { Exit: SeatExit.Surrendered } => BlackjackPlayerState.Surrender,
            { Exit: SeatExit.EvenMoney } => BlackjackPlayerState.TakeEvenMoney,

            // Only the seat on its turn is told a state of a turn: the client starts the clock of every seat that has one (…FullScreenGameView.ts:1042-1045).
            not null when read.TurnSeat is { } turn && turn < read.Players.Count && read.Players[turn].PlayerId == player.PlayerId => BlackjackPlayerState.InTurn,
            _ => BlackjackPlayerState.None,
        };

    private static BlackjackEntry Entry(BlackjackToldEntry entry) => new(entry.PlayerId)
    {
        Gold = entry.Gold,
        Hand = entry.Hand is { } hand ? View(hand) : null,
        SecondHand = entry.SecondHand is { } second ? View(second) : null,
        State = entry.State is { } state ? (BlackjackPlayerState)state : null,
        Returned = entry.Returned,
        Net = entry.Net,
        Result = entry.Result,
        WonPairsOn = entry.WonPairsOn,
        PairWinnings = entry.PairWinnings,
    };

    private static BlackjackHandView View(BlackjackToldHand hand) => new(hand.Cards, hand.Bet, hand.Done);

    private static BlackjackHandView View(BlackjackHandRow hand) => new(hand.Cards, hand.Bet, hand.Done);

    private static TimeSpan Least(TimeSpan span, TimeSpan most) => span < most ? span : most;

    private static long Milliseconds(TimeSpan span) => span <= TimeSpan.Zero ? 0 : (long)span.TotalMilliseconds;
}
