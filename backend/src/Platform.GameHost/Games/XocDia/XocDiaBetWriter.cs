using System.Globalization;
using System.Threading.Channels;
using Games.XocDia;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.XocDia;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Persistence;

namespace Platform.GameHost.Games.XocDia;

/// <summary>What became of one betting request: its answer (taken, refused), or none — the host is busy.</summary>
/// <param name="MayBeTaken">
/// No answer, and the request MAY be in the round: the writer stopped while a COMMIT of its batch had no answer. Never the
/// same as <see cref="Busy"/>, which says it is not.
/// </param>
/// <param name="AfterItsRound">The answer was read once the round was no longer open (the batch's fate), not posted.</param>
internal readonly record struct XocDiaBetPlacement(XocDiaBetAnswer? Answer, bool MayBeTaken = false, bool AfterItsRound = false)
{
    /// <summary>
    /// Not taken, for no reason the player can act on: the queue was full, the batch failed with nothing applied, the writer
    /// stopped before any attempt of the batch could have applied it.
    /// </summary>
    public static readonly XocDiaBetPlacement Busy = new(null);

    /// <summary>Taken or not, nobody here knows: the writer stopped while a COMMIT of the batch had no answer.</summary>
    public static readonly XocDiaBetPlacement Unknown = new(null, MayBeTaken: true);

    /// <summary>The outcome tag of xocdia.bets.</summary>
    public string Outcome => Answer switch
    {
        { Fate: XocDiaBetFate.Taken } => AfterItsRound ? "taken-after-round" : "taken",
        { Fate: XocDiaBetFate.Refused, Refusal: { } refusal } => "refused-" + refusal.ToString().ToLowerInvariant(),
        { Fate: XocDiaBetFate.Refused } => "not-in-round",
        _ => MayBeTaken ? "unknown" : "busy",
    };
}

/// <summary>
/// Turns this host's Xóc Đĩa betting requests into ledger batches, as Sicbo's <see cref="Sicbo.SicboBetWriter"/> and Tài Xỉu's
/// <see cref="TaiXiu.BetWriter"/> do (docs/THIET-KE-XOC-DIA.md §4.5): ONE batch in flight at a time, every request that
/// arrives meanwhile in the next one, up to <see cref="MaxBatch"/>; only requests of one round share a batch. A player's
/// requests keep their order inside a batch: the store charges an earlier one first, and it counts for the next.
/// </summary>
/// <remarks>
/// <para>Simpler than Sicbo's, by what the client sends: a request is an INCREMENT the host numbered when it arrived (its
/// <c>RequestId</c>) — no client number, no totals, no remains (XocDiaTuLinhNetworkHandler.ts:66-85) — so no request can name
/// another, and two requests of a player are two increments, both posted.</para>
/// <para>A batch that failed in a way that passes is sent again — the SAME batch under the SAME key (CLAUDE.md rule 10).
/// Before every resend the round is asked (<see cref="IXocDiaRoundStore.ReadBetBatchFateAsync"/>): open, the batch goes
/// again; no longer open, nothing can apply it any more, and what the database holds of it is its fate — read, never
/// guessed, never posted again.</para>
/// <para>Whether a failure ends a batch depends on whether the ledger ever said it MAY BE APPLIED (a COMMIT without an
/// answer, or its key found applied): never — a failure that will not pass ends it, its requests answered busy, which is
/// true; once — only an answer ends it (a resend's, or the fate read), never a failure.</para>
/// <para>It serves the sockets through the drain and stops when the host is disposed; requests still queued then are
/// answered busy, a batch that may be applied <see cref="XocDiaBetPlacement.Unknown"/>. Its loop ending before that fails
/// the host (<see cref="BackgroundLoops"/>).</para>
/// </remarks>
internal sealed partial class XocDiaBetWriter : BackgroundService, IAsyncDisposable
{
    /// <summary>Requests waiting at most; one more is answered busy at once.</summary>
    public const int Capacity = 10_000;

    /// <summary>Requests in one ledger transaction at most.</summary>
    public const int MaxBatch = 256;

    /// <summary>Nominal pauses before resending a batch; the last repeats. Spread by the host's jitter.</summary>
    private static readonly TimeSpan[] Pauses =
        [TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8)];

    private readonly Func<XocDiaBetBatch, CancellationToken, Task<XocDiaBetBatchOutcome>> _post;
    private readonly Func<XocDiaBetBatch, CancellationToken, Task<XocDiaBetBatchOutcome?>> _fate;
    private readonly RetryJitter _jitter;
    private readonly TimeProvider _time;
    private readonly XocDiaMetrics _metrics;
    private readonly ILogger _logger;
    private readonly Channel<Pending> _queue = Channel.CreateBounded<Pending>(
        new BoundedChannelOptions(Capacity) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });

    // One per process start: a batch key is never reused, even by a container that restarts with the same name.
    private readonly string _instance = Guid.NewGuid().ToString("N");
    private readonly CancellationTokenSource _stop = new();
    private long _batches;
    private int _disposed;
    private Task? _loop;
    private Task? _supervised;

    public XocDiaBetWriter(IXocDiaRoundStore store, RetryJitter jitter, TimeProvider time, XocDiaMetrics metrics, ILogger<XocDiaBetWriter> logger)
        : this(
            (store ?? throw new ArgumentNullException(nameof(store))).GameId,
            (batch, token) => store.PostBetBatchAsync(batch, token),
            (batch, token) => store.ReadBetBatchFateAsync(batch, token),
            jitter,
            time,
            metrics,
            logger)
    {
        ArgumentNullException.ThrowIfNull(store);
    }

    /// <param name="gameId">The version whose rounds the batches name: its store's game.</param>
    /// <param name="post">Posts one batch — the store's in the host, the tests' own here.</param>
    /// <param name="fate">What became of a batch once its round is no longer open; null while it is: asked before every resend.</param>
    internal XocDiaBetWriter(
        short gameId,
        Func<XocDiaBetBatch, CancellationToken, Task<XocDiaBetBatchOutcome>> post,
        Func<XocDiaBetBatch, CancellationToken, Task<XocDiaBetBatchOutcome?>> fate,
        RetryJitter jitter,
        TimeProvider time,
        XocDiaMetrics metrics,
        ILogger logger)
    {
        GameId = gameId;
        _post = post;
        _fate = fate;
        _jitter = jitter;
        _time = time;
        _metrics = metrics;
        _logger = logger;
    }

    /// <summary>The version whose rounds its batches name (its store's game): one writer a version (XocDiaHosting).</summary>
    public short GameId { get; }

    /// <summary>Queues a request on <paramref name="roundId"/>; completes when its batch's fate is known. Never faults: a full queue answers busy at once.</summary>
    public Task<XocDiaBetPlacement> PlaceAsync(long roundId, BetRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var pending = new Pending(roundId, request, new TaskCompletionSource<XocDiaBetPlacement>(TaskCreationOptions.RunContinuationsAsynchronously));
        if (_queue.Writer.TryWrite(pending))
        {
            return pending.Placed.Task;
        }

        _metrics.Bet(XocDiaBetPlacement.Busy.Outcome);
        return Task.FromResult(XocDiaBetPlacement.Busy);
    }

    /// <summary>Writing and supervised from HERE, before the host serves: since .NET 10 ExecuteAsync starts later.</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var stop = _stop.Token;
        _loop = WriteAsync(stop);
        _supervised = BackgroundLoops.SuperviseAsync("Xóc Đĩa's bet writer", stop, _loop);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Nothing: the writer serves the sockets through the drain, and ends with the host (<see cref="DisposeAsync"/>).</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Once: the container disposes the writer under both its registrations.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        // The stop first, then the queue: the loop takes a closed queue for the end only once the stop is set.
        await _stop.CancelAsync();
        _queue.Writer.TryComplete();
        if (_loop is { } loop)
        {
            await loop.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        while (_queue.Reader.TryRead(out var left))
        {
            Answer(left, XocDiaBetPlacement.Busy);
        }

        _stop.Dispose();
        Dispose();
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => _supervised ?? Task.CompletedTask;

    private async Task WriteAsync(CancellationToken stop)
    {
        // A request of another round the last batch stopped at: the next batch begins with it, in its place in the queue.
        Pending? carried = null;
        var batch = new List<Pending>(MaxBatch);
        try
        {
            while (true)
            {
                var first = carried ?? await _queue.Reader.ReadAsync(stop);
                carried = null;
                batch.Clear();
                batch.Add(first);
                while (batch.Count < MaxBatch && _queue.Reader.TryRead(out var next))
                {
                    if (next.RoundId != first.RoundId)
                    {
                        carried = next;
                        break;
                    }

                    batch.Add(next);
                }

                await PostAsync(batch, stop);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ChannelClosedException && stop.IsCancellationRequested)
        {
            foreach (var pending in carried is null ? batch : batch.Append(carried))
            {
                Answer(pending, XocDiaBetPlacement.Busy);
            }
        }
    }

    private async Task PostAsync(List<Pending> batch, CancellationToken stop)
    {
        var number = Interlocked.Increment(ref _batches);
        var sent = new XocDiaBetBatch(batch[0].RoundId, $"{_instance}:{number.ToString(CultureInfo.InvariantCulture)}", batch.Select(p => p.Request).ToList());

        // Why the batch MAY BE APPLIED; null while no attempt was told so (then nothing of it is applied). Once set, only an
        // answer takes it back.
        string? mayBeApplied = null;
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                XocDiaBetBatchOutcome? outcome = null;
                var read = false;
                try
                {
                    if (attempt > 0 && await _fate(sent, stop) is { } fate)
                    {
                        outcome = fate;
                        read = true;
                    }
                    else
                    {
                        outcome = await _post(sent, stop);
                    }
                }
                catch (Exception ex) when (Passes(ex))
                {
                    if (MayHaveApplied(ex))
                    {
                        mayBeApplied = DatabaseErrors.Describe(ex);
                    }

                    stop.ThrowIfCancellationRequested();
                    if (mayBeApplied is null)
                    {
                        Log.ResendingUnapplied(_logger, sent.Key, sent.RoundId, sent.Requests.Count, DatabaseErrors.Describe(ex));
                    }
                    else
                    {
                        Log.ResendingMaybeApplied(_logger, sent.Key, sent.RoundId, sent.Requests.Count, DatabaseErrors.Describe(ex));
                    }
                }
                catch (Exception ex) when (mayBeApplied is not null)
                {
                    // Says nothing about a batch an earlier attempt may have applied: asked again, until its fate is read.
                    stop.ThrowIfCancellationRequested();
                    Log.FailedMaybeApplied(_logger, ex, sent.Key, sent.RoundId, sent.Requests.Count);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
                {
                    // A bug, or a refusal that will not pass, on a batch nothing of which can be applied: answered busy.
                    Log.Failed(_logger, ex, sent.Key, sent.RoundId, sent.Requests.Count);
                    foreach (var pending in batch)
                    {
                        Answer(pending, XocDiaBetPlacement.Busy);
                    }

                    return;
                }

                if (outcome is null)
                {
                    await Task.Delay(_jitter.Spread(Pauses[Math.Min(attempt, Pauses.Length - 1)]), _time, stop);
                    continue;
                }

                foreach (var pending in batch)
                {
                    Answer(pending, outcome.Answers.TryGetValue(pending.Request.RequestId, out var answer)
                        ? new XocDiaBetPlacement(answer, AfterItsRound: read)
                        : XocDiaBetPlacement.Busy);
                }

                return;
            }
        }
        catch (OperationCanceledException) when (mayBeApplied is not null && stop.IsCancellationRequested)
        {
            Log.StoppedUnknown(_logger, sent.Key, sent.RoundId, sent.Requests.Count, mayBeApplied);
            foreach (var pending in batch)
            {
                Answer(pending, XocDiaBetPlacement.Unknown);
            }

            throw;
        }
    }

    /// <summary>A failure that passes: the database could not be used just now, or the outcome is not known.</summary>
    private static bool Passes(Exception exception) =>
        exception is LedgerOutcomeUnknownException or LedgerUnavailableException || DatabaseErrors.IsTransient(exception);

    /// <summary>The ledger says the batch's key MAY be applied, or IS (see <see cref="TaiXiu.BetWriter"/>).</summary>
    private static bool MayHaveApplied(Exception exception) =>
        exception is LedgerOutcomeUnknownException { Cause: not UnknownOutcomeCause.KeyHeldByAnotherAttempt };

    /// <summary>The request's answer, once, counted.</summary>
    private void Answer(Pending pending, XocDiaBetPlacement placement)
    {
        if (pending.Placed.TrySetResult(placement))
        {
            _metrics.Bet(placement.Outcome);
        }
    }

    private sealed record Pending(long RoundId, BetRequest Request, TaskCompletionSource<XocDiaBetPlacement> Placed);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Xóc Đĩa bet batch {Key} of round {RoundId} ({Requests} requests) was not applied ({Reason}); sending it again while its round is open")]
        public static partial void ResendingUnapplied(ILogger logger, string key, long roundId, int requests, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Xóc Đĩa bet batch {Key} of round {RoundId} ({Requests} requests) may be applied — its outcome is not known ({Reason}); sending it again while its round is open, then reading its fate")]
        public static partial void ResendingMaybeApplied(ILogger logger, string key, long roundId, int requests, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "Xóc Đĩa bet batch {Key} of round {RoundId} ({Requests} requests) failed; its requests are answered busy")]
        public static partial void Failed(ILogger logger, Exception exception, string key, long roundId, int requests);

        [LoggerMessage(Level = LogLevel.Error, Message = "Xóc Đĩa bet batch {Key} of round {RoundId} ({Requests} requests) failed after a COMMIT without an answer: it may be applied, and is asked again until its fate is read")]
        public static partial void FailedMaybeApplied(ILogger logger, Exception exception, string key, long roundId, int requests);

        [LoggerMessage(Level = LogLevel.Error, Message = "Xóc Đĩa bet batch {Key} of round {RoundId} ({Requests} requests): the writer stopped before its outcome was known ({Reason}); its requests may be in the round, and are settled or refunded with it if they are")]
        public static partial void StoppedUnknown(ILogger logger, string key, long roundId, int requests, string reason);
    }
}
