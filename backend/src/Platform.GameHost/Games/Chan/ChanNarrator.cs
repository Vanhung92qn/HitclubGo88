using System.Text.Json.Nodes;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Chan;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.Chan;

namespace Platform.GameHost.Games.Chan;

/// <summary>
/// Tells each socket at a Chắn table what it sees there (docs/THIET-KE-CHAN.md §2, §7): every game host runs one — whichever host took a
/// command and whichever drives, the database is the truth. Every <see cref="Tick"/>, or at once when this host has just written
/// (<see cref="Wake"/>), it reads the counters of the tables its sockets watch; a table whose counter moved, or whose next phase by the
/// clock has come (the opening's end, each result phase), is read whole and each of its sockets is told its own frames. A socket whose
/// player no longer sits there is told why (a kick's code) and taken back to the lobby. It also keeps its watchers' seats alive.
/// </summary>
internal sealed partial class ChanNarrator : BackgroundService, IAsyncDisposable
{
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);

    /// <summary>How often a watched seat is told alive: well within <see cref="ChanDriver.SeatKept"/>.</summary>
    public static readonly TimeSpan TouchEvery = TimeSpan.FromSeconds(10);

    private readonly ChanRoundStore _store;
    private readonly ILedgerAccounts _ledger;
    private readonly DatabaseWork _database;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly LogThrottle _failures;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();
    private readonly Dictionary<long, HashSet<ChanWatch>> _watches = [];
    private readonly Dictionary<long, long> _seq = [];
    private readonly Dictionary<long, long> _next = [];
    private readonly SemaphoreSlim _wake = new(0, 1);
    private Task? _loop;
    private Task? _supervised;
    private int _disposed;
    private long _touchDue;

    public ChanNarrator(ChanRoundStore store, ILedgerAccounts ledger, DatabaseWork database, TimeProvider time, ILogger<ChanNarrator> logger)
    {
        _store = store;
        _ledger = ledger;
        _database = database;
        _time = time;
        _logger = logger;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        _loop = NarrateAsync(_stop.Token);
        _supervised = BackgroundLoops.SuperviseAsync("Chan's narrator", _stop.Token, _loop);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Tells the tables until the host is disposed: the sockets still open through the drain still play.</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        await _stop.CancelAsync();
        if (_loop is { } loop)
        {
            await loop.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        _stop.Dispose();
        _wake.Dispose();
        Dispose();
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => _supervised ?? Task.CompletedTask;

    /// <summary>A socket watches a table from now on; it was sent its first state with the answer that seated it.</summary>
    public void Watch(ChanWatch watch)
    {
        ArgumentNullException.ThrowIfNull(watch);
        lock (_gate)
        {
            if (!_watches.TryGetValue(watch.TableId, out var watches))
            {
                _watches[watch.TableId] = watches = [];
            }

            watches.Add(watch);
        }
    }

    /// <summary>The socket left the table, or ended.</summary>
    public void Unwatch(ChanWatch watch)
    {
        ArgumentNullException.ThrowIfNull(watch);
        lock (_gate)
        {
            if (_watches.TryGetValue(watch.TableId, out var watches) && watches.Remove(watch) && watches.Count == 0)
            {
                _watches.Remove(watch.TableId);
                _seq.Remove(watch.TableId);
                _next.Remove(watch.TableId);
            }
        }
    }

    /// <summary>A player's balances moved: the tables where it sits are read again (their lines show the wallets).</summary>
    public void Offer(PlayerBalances balances)
    {
        lock (_gate)
        {
            foreach (var (table, watches) in _watches)
            {
                if (watches.Any(watch => watch.PlayerId == balances.PlayerId))
                {
                    _seq.Remove(table);
                }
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
                        if (DatabaseWork.IsTransient(ex))
                        {
                            Log.Unavailable(_logger, DatabaseWork.Describe(ex), heldBack);
                        }
                        else
                        {
                            Log.TellFailed(_logger, ex, heldBack);
                        }
                    }
                }

                await WaitForWakeOrTickAsync(stop);
            }
        }
        catch (Exception) when (stop.IsCancellationRequested)
        {
            // The host ends.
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

    /// <summary>One look at the watched tables: each one moved or due is read whole and told to its sockets.</summary>
    internal async Task TellAsync(CancellationToken stop)
    {
        long[] tables;
        lock (_gate)
        {
            tables = [.. _watches.Keys];
        }

        if (tables.Length == 0)
        {
            return;
        }

        var seqs = await _database.BackgroundAsync(token => _store.ReadSeqsAsync(tables, token), stop);
        var now = _time.GetUtcNow().ToUnixTimeMilliseconds();
        foreach (var table in tables)
        {
            bool due;
            lock (_gate)
            {
                due = !seqs.TryGetValue(table, out var seq) || !_seq.TryGetValue(table, out var told) || told != seq
                      || (_next.TryGetValue(table, out var next) && next <= now);
            }

            if (due)
            {
                try
                {
                    await TellTableAsync(table, stop);
                }
                catch (Exception ex) when (!stop.IsCancellationRequested && ex is not OperationCanceledException)
                {
                    // One table that cannot be told (a round its moves no longer replay, until an operator voids it) never stops the others.
                    if (DatabaseWork.IsTransient(ex))
                    {
                        Log.TableNotToldTransient(_logger, ex, table);
                    }
                    else
                    {
                        Log.TableNotTold(_logger, ex, table);
                    }
                }
            }
        }

        if (_time.GetTimestamp() >= _touchDue)
        {
            _touchDue = _time.GetTimestamp() + (long)(TouchEvery.TotalSeconds * _time.TimestampFrequency);
            long[] players;
            lock (_gate)
            {
                players = [.. _watches.Values.SelectMany(watches => watches).Select(watch => watch.PlayerId).Distinct()];
            }

            await _database.BackgroundAsync(
                async token =>
                {
                    await _store.TouchAsync(players, token);
                    return true;
                },
                stop);
        }
    }

    /// <summary>Reads the table and tells every socket watching it its own frames; remembers when the clock moves it next.</summary>
    internal async Task TellTableAsync(long tableId, CancellationToken stop)
    {
        var read = await _database.BackgroundAsync(token => _store.ReadTableAsync(tableId, token), stop);
        ChanWatch[] watches;
        lock (_gate)
        {
            watches = _watches.TryGetValue(tableId, out var found) ? [.. found] : [];
        }

        if (read is null)
        {
            return;
        }

        var nowMs = read.Clock.ToUnixTimeMilliseconds();
        lock (_gate)
        {
            _seq[tableId] = read.Table.Seq;
            if (ChanTimeline.Shown(read, nowMs) is { } shown && ChanTimeline.Now(shown, nowMs) is { Phase: ChanTimeline.Init or >= ChanTimeline.Verify } phase)
            {
                _next[tableId] = phase.Ends;
            }
            else
            {
                _next.Remove(tableId);
            }
        }

        var wallets = await WalletsAsync(read, stop);
        foreach (var watch in watches)
        {
            if (read.Seats.Any(seat => seat.PlayerId == watch.PlayerId))
            {
                watch.Tell(read, nowMs, wallets);
                continue;
            }

            await GoneAsync(watch, read, stop);
        }
    }

    /// <summary>
    /// The watch's player sits there no more — the game ended its seat, or it left from another socket: told the kick's code if there was
    /// one (words only, PopupMessage7992.ts:94-121), then <c>ltb</c> with the lobby, which takes the client out of the table (BBS:184-195).
    /// </summary>
    private async Task GoneAsync(ChanWatch watch, ChanTableRead read, CancellationToken stop)
    {
        watch.Gone = true;
        Unwatch(watch);
        var reason = await _database.BackgroundAsync(token => _store.ReadLeftReasonAsync(read.Table.Id, watch.PlayerId, token), stop);
        if (reason is { } code)
        {
            watch.Socket.SendPrivate(ChanWire.Error, ChanWire.ErrorFrame(ChanWire.KickCode(code), null), ChanWire.ServiceId);
        }

        var lobby = await LobbyAsync(stop);
        watch.Socket.SendPrivate(ChanWire.LeaveTableResult, new JsonObject { [ChanWire.ServiceId] = ChanLobby.Room(lobby) }, ChanWire.ServiceId);
    }

    /// <summary>The lobby as it is now.</summary>
    internal async Task<ChanLobbyRead> LobbyAsync(CancellationToken stop)
    {
        var halls = await _database.BackgroundAsync(token => _store.ReadHallsAsync(token), stop);
        var groups = await _database.BackgroundAsync(token => _store.ReadGroupsAsync(token), stop);
        var tables = await _database.BackgroundAsync(token => _store.ReadOpenTablesAsync(token), stop);
        return new ChanLobbyRead(halls, groups, tables);
    }

    /// <summary>The wallets of everyone at a table and in its round, as one read saw them (their lines show them).</summary>
    internal async Task<IReadOnlyDictionary<long, long>> WalletsAsync(ChanTableRead read, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(read);
        var players = read.Seats.Select(seat => seat.PlayerId).Concat(read.Round?.PlayerIds ?? []).Distinct().ToArray();
        if (players.Length == 0)
        {
            return new Dictionary<long, long>();
        }

        var balances = await _database.BackgroundAsync(token => _ledger.ReadPlayerBalancesAsync(players, token), stop);
        return balances.ToDictionary(balance => balance.PlayerId, balance => balance.Gold);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Chan's narrator could not reach the database: {Reason}; it looks again at the next tick ({HeldBack} held back)")]
        public static partial void Unavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Chan's narrator failed to tell a table; it looks again at the next tick ({HeldBack} held back)")]
        public static partial void TellFailed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Chan's narrator could not tell table {TableId} (the database, for now); the other tables go on")]
        public static partial void TableNotToldTransient(ILogger logger, Exception exception, long tableId);

        [LoggerMessage(Level = LogLevel.Error, Message = "Chan's narrator could not tell table {TableId}; the other tables go on")]
        public static partial void TableNotTold(ILogger logger, Exception exception, long tableId);
    }
}
