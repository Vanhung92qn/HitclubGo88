using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>
/// The round as this host sees it: the game's newest round, read from the database every <see cref="PollInterval"/> on the
/// database door's background lane (docs/THIET-KE-P5.md §4.9). Every host has one, whichever drives the rounds: the
/// round is its row, and a host learns it by reading — never from another host. Bets ask it for a quick refusal; the
/// round's narrator (<see cref="TaiXiuNarrator"/>) follows it read by read.
/// </summary>
/// <remarks>
/// <para>It keeps reading while the host drains: the sockets still open bet on what it shows until they close (§4.8). It
/// stops when the host is disposed, after the drain.</para>
/// <para>Its loop runs until then. Ended before — a fault no path of it expected — it fails the view at once, and with it
/// the host (<see cref="BackgroundLoops"/>, as P4's loops): never a host that judges bets against a round that no longer
/// moves, with nothing said.</para>
/// </remarks>
internal sealed partial class TaiXiuRoundView(
    ITaiXiuRoundStore store,
    DatabaseWork database,
    TimeProvider time,
    ILogger<TaiXiuRoundView> logger) : BackgroundService, IAsyncDisposable
{
    /// <summary>How stale the view may be: the latest a host learns of a new round or a close (§4.3: 0.5 s is allowed for).</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    private static readonly TimeSpan LogWindow = TimeSpan.FromSeconds(10);

    private readonly CancellationTokenSource _stop = new();
    private readonly LogThrottle _failures = new(time, LogWindow);

    // The newest read: the round, the database's clock in that read, and this host's monotonic clock when it came back.
    private Reading? _reading;
    private TaskCompletionSource _read = NewRead();
    private int _disposed;
    private Task? _loop;
    private Task? _supervised;

    /// <summary>The newest round read; null before the first read, or before the game's first round.</summary>
    public RoundRecord? Current => Volatile.Read(ref _reading)?.Round;

    /// <summary>
    /// How long ago <paramref name="stamped"/> — a time the DATABASE stamped: a round's opening, its close, its refund — was,
    /// on the database's own clock: what that clock said in the newest read, plus the time that has passed HERE since
    /// (monotonic). Never this host's wall clock against the database's stamps: the two are one clock only while they are
    /// one machine, and a second between them made every close "late", or none (review P5.6 round 2, NC-4; P5-R9). The
    /// answer's way back from the database is not counted: a few milliseconds, on the side of "in time".
    /// </summary>
    public TimeSpan Since(DateTimeOffset stamped)
    {
        var reading = Volatile.Read(ref _reading) ?? throw new InvalidOperationException("The round view has read nothing yet.");
        return reading.SeenAt - stamped + time.GetElapsedTime(reading.Stamp);
    }

    /// <summary>Completes once the view has read again, whatever it found: the narrator's tick, without a poll of its own.</summary>
    public Task NextReadAsync(CancellationToken cancellationToken) => Volatile.Read(ref _read).Task.WaitAsync(cancellationToken);

    /// <summary>
    /// Completes once this view SHOWS that round <paramref name="roundId"/> is no longer open: it has read it with
    /// another status, or reads another round as the game's newest (a round opens only once the one before it was
    /// settled or refunded). At a read of the view, never by a poll of its own — and never before: what the bet writer
    /// waits for to read the fate of a batch the moment its round is sealed (review P5.6 round 3, M3-2).
    /// </summary>
    public async Task LeftOpenAsync(long roundId, CancellationToken cancellationToken)
    {
        while (true)
        {
            // The tick first, then the look: a read that lands between the two is not missed.
            var next = Volatile.Read(ref _read).Task;
            if (Current is { } current && (current.Id != roundId || current.Status != RoundStatus.Open))
            {
                return;
            }

            await next.WaitAsync(cancellationToken);
        }
    }

    /// <summary>
    /// The round taking bets under <paramref name="sid"/>, by this host's clock; null otherwise. A quick refusal only:
    /// whether a bet is taken is decided in its batch, on the database's clock (§4.5).
    /// </summary>
    public RoundRecord? BettingRound(long sid) =>
        Current is { Status: RoundStatus.Open } round && round.Sid == sid && time.GetUtcNow() < round.ClosesAt ? round : null;

    /// <summary>Reading and supervised from HERE, before the host serves: since .NET 10 ExecuteAsync starts later, on the thread pool.</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var stop = _stop.Token;
        _loop = ReadAsync(stop);
        _supervised = BackgroundLoops.SuperviseAsync("Tài Xỉu's round view", stop, _loop);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Nothing: the view serves the sockets through the drain, and ends with the host (<see cref="DisposeAsync"/>).</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Once: the container disposes the view under both its registrations (the service and the hosted service), so a
    /// second call does nothing.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        await _stop.CancelAsync();
        if (_loop is { } loop)
        {
            // Only its end is waited for: a fault it ended with is its supervision's to tell the host (ExecuteAsync), not
            // the disposal's to throw.
            await loop.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        _stop.Dispose();
        Dispose();
    }

    /// <summary>What the host awaits, and stops on when it fails: the loop, supervised since <see cref="StartAsync"/>.</summary>
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => _supervised ?? Task.CompletedTask;

    private async Task ReadAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var latest = await database.BackgroundAsync(store.ReadLatestRoundSeenAsync, stop);
                Volatile.Write(ref _reading, new Reading(latest.Round, latest.SeenAt, time.GetTimestamp()));
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // The view stays as it was: bets on a round it no longer shows are refused by their batch anyway.
                if (_failures.TryWrite(out var heldBack))
                {
                    if (DatabaseWork.IsTransient(ex))
                    {
                        Log.ReadUnavailable(logger, DatabaseWork.Describe(ex), heldBack);
                    }
                    else
                    {
                        Log.ReadFailed(logger, ex, heldBack);
                    }
                }
            }

            Interlocked.Exchange(ref _read, NewRead()).TrySetResult();

            try
            {
                await Task.Delay(PollInterval, time, stop);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private static TaskCompletionSource NewRead() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <param name="SeenAt">The database's clock in the read.</param>
    /// <param name="Stamp">This host's monotonic clock when the read came back.</param>
    private sealed record Reading(RoundRecord? Round, DateTimeOffset SeenAt, long Stamp);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu's round could not be read: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void ReadUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Tài Xỉu's round could not be read; {HeldBack} more such failures since the last line")]
        public static partial void ReadFailed(ILogger logger, Exception exception, long heldBack);
    }
}
