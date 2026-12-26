using System.Threading.Channels;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Realtime;

/// <summary>
/// Ends the sockets of ended logins (docs/THIET-KE-P4.md §4.5.3-4.5.4). Two paths, the database deciding on both:
/// <list type="bullet">
/// <item><b>Fast — the bus.</b> A login.ended names logins: the database is asked once for the lot (an event is a hint,
///   never the truth), and each that did end is marked in the registry — tombstone, kicks. Asked on this service's own
///   loop, never the bus's: the bus hands events to its subscribers one at a time, and a check awaited there held up every
///   later event — a balance push, the ticker — up to the background lane's budget (review P4.6 round 1). A player.locked,
///   and every (re)connection of the bus, asks for a sweep now.</item>
/// <item><b>Right — the sweep.</b> Every <see cref="RealtimeOptions.SweepInterval"/>, each login with a zone logged in on
///   this process is checked, 1,000 a query by primary key, on the database gate's background lane: an end every event of
///   which was lost reaches its sockets within one interval. Then the live ones have their use recorded (at most hourly),
///   so a player at a table never goes idle, and tombstones past their lifetime are forgotten. A database that fails the
///   checks skips the rest of the round's checks — nobody is kicked because the database did not answer, only because it
///   answered that a login ended; one that fails only the recording holds up no check and no forgetting.</item>
/// </list>
/// Both loops run until the host stops. One that ends before — a fault no path here expected — fails the sweep at once, and
/// with it the host (<see cref="BackgroundLoops"/>): never one path quietly gone, found out only at shutdown (review P4.6
/// round 2).
/// </summary>
internal sealed partial class LoginSweep(
    SocketRegistry registry,
    IIdentityService identity,
    DatabaseWork database,
    IClusterBus bus,
    RealtimeOptions options,
    RealtimeMetrics metrics,
    TimeProvider time,
    ILogger<LoginSweep> logger,
    IEnumerable<ISweptSocketBook> books) : BackgroundService, IClusterSubscriber
{
    // The other books of sockets (Bắn Cá, cc30, the C5 and Volta pages, Lô Đề's chat, Lô Đề MD5's pages): checked in the same rounds
    // (§3.5 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md) — they heard only the bus, which may drop an event.
    private readonly ISweptSocketBook[] _books = [.. books];

    /// <summary>login.ended events waiting for their check; past this many, one is dropped — the sweep finds its logins.</summary>
    public const int EndedQueued = 1_024;

    // Capacity 1, dropped when full: a sweep already asked for covers every later ask.
    private readonly Channel<bool> _sweepNow = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    // The logins of login.ended events, checked in their turn by EndedLoopAsync.
    private readonly Channel<IReadOnlyList<long>> _ended = Channel.CreateBounded<IReadOnlyList<long>>(
        new BoundedChannelOptions(EndedQueued) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
    private IDisposable? _subscription;
    private PeriodicTimer? _timer;

    /// <summary>Subscribed and timed HERE, before the host serves: since .NET 10 ExecuteAsync starts later, on the thread pool.</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        _timer = new PeriodicTimer(options.SweepInterval, time);
        _subscription = bus.Subscribe(this);
        return base.StartAsync(cancellationToken);
    }

    public override void Dispose()
    {
        _subscription?.Dispose();
        _timer?.Dispose();
        base.Dispose();
    }

    public Task OnEventAsync(ClusterEvent clusterEvent, CancellationToken cancellationToken)
    {
        switch (clusterEvent)
        {
            case LoginsEnded ended:
                metrics.BusEvent("login.ended");
                if (!_ended.Writer.TryWrite(ended.LoginIds))
                {
                    // A database too slow for this many: the sweep finds them within one interval.
                    metrics.BusEvent("login.ended.dropped");
                }

                break;

            case PlayerLocked:
                // Which of this process's logins are the player's: the sweep reads them all anyway.
                metrics.BusEvent("player.locked");
                RequestSweep();
                break;
        }

        return Task.CompletedTask;
    }

    public Task OnResyncedAsync(CancellationToken cancellationToken)
    {
        metrics.BusResynced();
        RequestSweep();
        return Task.CompletedTask;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        _timer is null
            ? Task.CompletedTask
            : BackgroundLoops.SuperviseAsync("the login sweep", stoppingToken, SweepLoopAsync(_timer, stoppingToken), EndedLoopAsync(stoppingToken));

    /// <summary>The logins of each login.ended, checked in their turn (EndAsync), off the bus's dispatch loop.</summary>
    private async Task EndedLoopAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var loginIds in _ended.Reader.ReadAllAsync(stoppingToken))
            {
                await EndAsync(loginIds, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping.
        }
    }

    private async Task SweepLoopAsync(PeriodicTimer timer, CancellationToken stoppingToken)
    {
        try
        {
            var tick = timer.WaitForNextTickAsync(stoppingToken).AsTask();
            var asked = _sweepNow.Reader.WaitToReadAsync(stoppingToken).AsTask();
            while (true)
            {
                var woken = await Task.WhenAny(tick, asked);
                if (woken == tick)
                {
                    if (!await tick)
                    {
                        return;
                    }

                    tick = timer.WaitForNextTickAsync(stoppingToken).AsTask();
                }
                else
                {
                    await asked;
                    _sweepNow.Reader.TryRead(out _);
                    asked = _sweepNow.Reader.WaitToReadAsync(stoppingToken).AsTask();
                }

                await SweepAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping.
        }
    }

    private void RequestSweep() => _sweepNow.Writer.TryWrite(true);

    /// <summary>
    /// One round: every login logged in here, checked, the ended ones ended; then the live ones' use recorded, and the
    /// tombstones past their lifetime forgotten. A database failure of a check skips the rest of the checks and the recording
    /// (one line) — the next round tries again. The recording comes after every check and fails alone: done batch by batch
    /// between the checks, one that failed left every later batch unchecked and no tombstone forgotten, round after round
    /// (review P4.6 round 4).
    /// </summary>
    internal async Task SweepAsync(CancellationToken cancellationToken)
    {
        var started = time.GetTimestamp();
        var ended = 0;
        var live = new List<long>();
        var checkedAll = false;
        try
        {
            // The registry's logins and the books', each once (the check refuses a batch over its size before it dedupes), never 0.
            var registered = registry.LoginIds();
            var zone = registered.ToHashSet();
            var all = registered.Concat(_books.SelectMany(BookLoginIds)).Where(id => id > 0).Distinct().ToArray();
            foreach (var batch in all.Chunk(LoginPolicy.CheckBatch))
            {
                var states = await database.BackgroundAsync(token => identity.CheckLoginsAsync(batch, token), cancellationToken);
                var endedHere = new Dictionary<LoginEnd, HashSet<long>>();
                foreach (var (loginId, end) in states)
                {
                    if (end == LoginEnd.None)
                    {
                        // Only the registry's: the use a socket of the zones records, as it always did.
                        if (zone.Contains(loginId))
                        {
                            live.Add(loginId);
                        }
                    }
                    else
                    {
                        if (zone.Contains(loginId))
                        {
                            registry.End(loginId, end);
                            ended++;
                        }

                        (endedHere.TryGetValue(end, out var ids) ? ids : endedHere[end] = []).Add(loginId);
                    }
                }

                EndInBooks(endedHere);
            }

            checkedAll = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // One line for a slow or absent database, as for a LogIn: during an outage it repeats every round.
            if (DatabaseWork.IsTransient(ex))
            {
                Log.SweepUnavailable(logger, DatabaseWork.Describe(ex));
            }
            else
            {
                Log.SweepFailed(logger, ex);
            }
        }

        if (checkedAll)
        {
            await RecordUseAsync(live, cancellationToken);
        }

        var forgotten = registry.PruneTombstones();
        metrics.Swept(checkedAll ? time.GetElapsedTime(started) : null, ended, forgotten);
        if (ended > 0)
        {
            Log.SweepEnded(logger, ended);
        }
    }

    /// <summary>
    /// A book's logins; one that faults is one line and none of its logins this round — never the registry's round with it (review B1
    /// round 1: a book's fault there skipped every zone login's check and use).
    /// </summary>
    private long[] BookLoginIds(ISweptSocketBook book)
    {
        try
        {
            return book.LoginIds();
        }
        catch (Exception ex)
        {
            Log.BookReadFailed(logger, book.GetType().Name, ex);
            metrics.SweepBookFaulted(book.GetType().Name, "list");
            return [];
        }
    }

    /// <summary>
    /// Each book told of the logins that ended, by reason. A book that faults is one line: the others still end theirs, and its sockets are
    /// found again at the next round.
    /// </summary>
    private void EndInBooks(Dictionary<LoginEnd, HashSet<long>> endedHere)
    {
        foreach (var (reason, ids) in endedHere)
        {
            foreach (var book in _books)
            {
                try
                {
                    book.EndLogins(ids, reason);
                }
                catch (Exception ex)
                {
                    Log.BookEndFailed(logger, book.GetType().Name, ex);
                    metrics.SweepBookFaulted(book.GetType().Name, "end");
                }
            }
        }
    }

    /// <summary>The live logins' use, recorded (at most hourly each): bookkeeping that fails is one line, and holds up nothing.</summary>
    private async Task RecordUseAsync(List<long> live, CancellationToken cancellationToken)
    {
        try
        {
            foreach (var batch in live.Chunk(LoginPolicy.CheckBatch))
            {
                await database.BackgroundAsync(token => identity.TouchLoginsAsync(batch, token), cancellationToken);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            if (DatabaseWork.IsTransient(ex))
            {
                Log.UseUnrecorded(logger, DatabaseWork.Describe(ex));
            }
            else
            {
                Log.UseRecordingFailed(logger, ex);
            }
        }
    }

    /// <summary>The logins an event names, checked in the database: each that did end is ended here (tombstone, kicks).</summary>
    private async Task EndAsync(IReadOnlyList<long> loginIds, CancellationToken cancellationToken)
    {
        try
        {
            foreach (var batch in loginIds.Chunk(LoginPolicy.CheckBatch))
            {
                var states = await database.BackgroundAsync(token => identity.CheckLoginsAsync(batch, token), cancellationToken);
                foreach (var (loginId, end) in states)
                {
                    if (end != LoginEnd.None)
                    {
                        registry.End(loginId, end);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // The sweep finds them within one interval.
            if (DatabaseWork.IsTransient(ex))
            {
                Log.EventCheckUnavailable(logger, DatabaseWork.Describe(ex));
            }
            else
            {
                Log.EventCheckFailed(logger, ex);
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "Login sweep: {Book} failed to end its sockets of logins that ended; the next round finds them")]
        public static partial void BookEndFailed(ILogger logger, string book, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "Login sweep: {Book} failed to list its sockets' logins; this round checks the others")]
        public static partial void BookReadFailed(ILogger logger, string book, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Login sweep skipped: the database is unavailable ({Failure}); the next round tries again")]
        public static partial void SweepUnavailable(ILogger logger, string failure);

        [LoggerMessage(Level = LogLevel.Error, Message = "Login sweep failed for a reason other than the database being unavailable")]
        public static partial void SweepFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Information, Message = "Login sweep found {Count} ended login(s) no event had told")]
        public static partial void SweepEnded(ILogger logger, int count);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Login sweep recorded no use: the database is unavailable ({Failure}); the next round records it")]
        public static partial void UseUnrecorded(ILogger logger, string failure);

        [LoggerMessage(Level = LogLevel.Error, Message = "Login sweep failed to record the logins' use for a reason other than the database being unavailable")]
        public static partial void UseRecordingFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Checking the logins of a bus event: the database is unavailable ({Failure}); the sweep finds them")]
        public static partial void EventCheckUnavailable(ILogger logger, string failure);

        [LoggerMessage(Level = LogLevel.Error, Message = "Checking the logins of a bus event failed; the sweep finds them")]
        public static partial void EventCheckFailed(ILogger logger, Exception exception);
    }
}
