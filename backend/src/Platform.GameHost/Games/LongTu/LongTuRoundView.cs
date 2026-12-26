using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.LongTu;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Games.LongTu;

/// <summary>
/// Long Tu's round as this host sees it, as Tam Hoa's TamHoaRoundView (of which it is a copy): the game's newest round, read from the database every
/// <see cref="PollInterval"/> on the database door's background lane. Every host has one, whichever drives the rounds — the
/// round is its row, and a host learns it by reading, never from another host (docs/HOP-DONG-DUAL.md L4). Bets ask it for a
/// quick refusal; the narrator follows it read by read.
/// </summary>
/// <remarks>
/// It keeps reading while the host drains — the sockets still open bet on what it shows until they close — and stops when
/// the host is disposed. Its loop ending before that fails the host (<see cref="BackgroundLoops"/>).
/// </remarks>
internal sealed partial class LongTuRoundView(
    ILongTuRoundStore store,
    DatabaseWork database,
    TimeProvider time,
    ILogger<LongTuRoundView> logger) : BackgroundService, IAsyncDisposable
{
    /// <summary>How stale the view may be: the latest a host learns of a new round, a close, a result.</summary>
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
    public LongTuRoundRecord? Current => Volatile.Read(ref _reading)?.Round;

    /// <summary>
    /// The database's clock NOW as this host reckons it: what it said in the newest read, plus the time passed here since
    /// (monotonic). A round's phases are the database's instants: never this host's wall clock against them (Tài Xỉu, review
    /// P5.6 round 2, NC-4). Null before the first read.
    /// </summary>
    public DateTimeOffset? DatabaseNow => Volatile.Read(ref _reading) is { } reading ? reading.SeenAt + time.GetElapsedTime(reading.Stamp) : null;

    /// <summary>Completes once the view has read again, whatever it found: the narrator's tick, without a poll of its own.</summary>
    public Task NextReadAsync(CancellationToken cancellationToken) => Volatile.Read(ref _read).Task.WaitAsync(cancellationToken);

    /// <summary>
    /// The round taking bets now, by the database's clock as this host reckons it; null otherwise. A quick refusal only:
    /// whether a request is taken is decided in its own transaction, on the database's own clock (LongTuRoundStore.PlaceBetAsync).
    /// </summary>
    public LongTuRoundRecord? BettingRound() =>
        Current is { Status: LongTuRoundStatus.Open } round && DatabaseNow is { } now && LongTuClock.TakesBets(round, now) ? round : null;

    /// <summary>
    /// The round taking bets now and the turn it is in (0..2), by the database's clock as this host reckons it; null otherwise. A tap
    /// names its turn, and the client sends none for a turn it is not on (LTC:827-840), so a stale tap is refused here.
    /// </summary>
    public (LongTuRoundRecord Round, int Turn)? BettingTurn() =>
        BettingRound() is { } round && DatabaseNow is { } now ? (round, LongTuClock.TurnAt(round, now)) : null;

    /// <summary>Reading and supervised from HERE, before the host serves: since .NET 10 ExecuteAsync starts later.</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var stop = _stop.Token;
        _loop = ReadAsync(stop);
        _supervised = BackgroundLoops.SuperviseAsync("Long Tu's round view", stop, _loop);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Nothing: the view serves the sockets through the drain, and ends with the host (<see cref="DisposeAsync"/>).</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Once: the container disposes the view under both its registrations.</summary>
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
        Dispose();
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => _supervised ?? Task.CompletedTask;

    private async Task ReadAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var latest = await database.BackgroundAsync(store.ReadLatestRoundSeenAsync, stop);
                Volatile.Write(ref _reading, new Reading(latest.Round, latest.Clock, time.GetTimestamp()));
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // The view stays as it was: a request on a round it no longer shows is refused by its transaction anyway.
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
    private sealed record Reading(LongTuRoundRecord? Round, DateTimeOffset SeenAt, long Stamp);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Long Tu's round could not be read: {Reason}; {HeldBack} more such failures since the last line")]
        public static partial void ReadUnavailable(ILogger logger, string reason, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Long Tu's round could not be read; {HeldBack} more such failures since the last line")]
        public static partial void ReadFailed(ILogger logger, Exception exception, long heldBack);
    }
}
