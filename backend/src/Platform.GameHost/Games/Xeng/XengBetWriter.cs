using System.Globalization;
using System.Threading.Channels;
using Games.Xeng;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Xeng;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Persistence;

namespace Platform.GameHost.Games.Xeng;

/// <summary>What became of one betting request: its answer (taken, already taken, refused), or none — the host is busy, or nobody knows.</summary>
/// <param name="MayBeTaken">
/// No answer, and the request MAY be in the round: the writer stopped while a COMMIT of its batch had no answer. Never the same as
/// <see cref="Busy"/>, which says it is not. 🔴 Nothing is told the client then (docs/THIET-KE-XENG.md §4.5): its three seconds run
/// out, it goes to panic and asks the state, which the database answers (GameState3985.ts:304-313; CLAUDE.md rules 10, 19).
/// </param>
/// <param name="AfterItsRound">The answer was read once the round was no longer open (the batch's fate), not posted.</param>
internal readonly record struct XengBetPlacement(XengBetAnswer? Answer, bool MayBeTaken = false, bool AfterItsRound = false)
{
    /// <summary>
    /// Not taken, for no reason the player can act on: the queue was full, the batch failed with nothing applied, the writer stopped
    /// before any attempt of the batch could have applied it.
    /// </summary>
    public static readonly XengBetPlacement Busy = new(null);

    /// <summary>Taken or not, nobody here knows: the writer stopped while a COMMIT of the batch had no answer.</summary>
    public static readonly XengBetPlacement Unknown = new(null, MayBeTaken: true);

    /// <summary>Refused: another request of the player is under its command id, with other totals — not that request again.</summary>
    public static readonly XengBetPlacement AnotherUnderItsCommandId =
        new(new XengBetAnswer(XengBetFate.Refused, BetRefusal.Malformed, new Dictionary<int, long>()));

    /// <summary>The outcome tag of xeng.bets.</summary>
    public string Outcome => Answer switch
    {
        { Fate: XengBetFate.Taken } => AfterItsRound ? "taken-after-round" : "taken",
        { Fate: XengBetFate.AlreadyTaken } => "already-taken",
        { Fate: XengBetFate.Refused, Refusal: { } refusal } => "refused-" + refusal.ToString().ToLowerInvariant(),
        { Fate: XengBetFate.Refused } => "not-in-round",
        _ => MayBeTaken ? "unknown" : "busy",
    };
}

/// <summary>
/// Turns this host's Xèng betting requests into ledger batches — Roulette's writer for Xèng's store (docs/THIET-KE-XENG.md §4.5): ONE
/// batch in flight at a time, every request that arrives meanwhile in the next one, up to <see cref="MaxBatch"/>; only requests of one
/// round share a batch. What differs is the request's identity: Xèng's client numbers no request (no <c>idx</c>, no <c>remains</c>,
/// GameState3985.ts:291-314), so a request is its (player, command id) — the client's id, kept when its network layer resends.
/// </summary>
/// <remarks>
/// <para>A batch that failed in a way that passes is sent again — the SAME batch under the SAME key (CLAUDE.md rule 10). Before every
/// resend the round is asked (<see cref="IXengRoundStore.ReadBetBatchFateAsync"/>): open, the batch goes again; no longer open,
/// nothing can apply it any more, and what the database holds of it is its fate — read, never guessed, never posted again.</para>
/// <para>Whether a failure ends a batch depends on whether the ledger ever said it MAY BE APPLIED (a COMMIT without an answer, or its
/// key found applied): never — a failure that will not pass ends it, its requests answered busy, which is true; once — only an
/// answer ends it (a resend's, or the fate read), never a failure.</para>
/// <para>A request whose (player, command id) is already in the batch being formed is never posted beside it (the store refuses a
/// batch that names one twice): with the same totals — the client sent it again, on this socket or on the next after a reconnection —
/// it gets the first one's answer; with other totals it is refused: it is another request under that id, which the client never
/// makes. One that comes after its first's batch was posted meets the round's rows: answered as already taken, or refused.</para>
/// <para>It serves the sockets through the drain and stops when the host is disposed; requests still queued then are answered busy,
/// a batch that may be applied <see cref="XengBetPlacement.Unknown"/>. Its loop ending before that fails the host
/// (<see cref="BackgroundLoops"/>).</para>
/// </remarks>
internal sealed partial class XengBetWriter : BackgroundService, IAsyncDisposable
{
    /// <summary>Requests waiting at most; one more is answered busy at once.</summary>
    public const int Capacity = 10_000;

    /// <summary>Requests in one ledger transaction at most.</summary>
    public const int MaxBatch = 256;

    /// <summary>Nominal pauses before resending a batch; the last repeats. Spread by the host's jitter.</summary>
    private static readonly TimeSpan[] Pauses =
        [TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8)];

    private readonly Func<XengBetBatch, CancellationToken, Task<XengBetBatchOutcome>> _post;
    private readonly Func<XengBetBatch, CancellationToken, Task<XengBetBatchOutcome?>> _fate;
    private readonly RetryJitter _jitter;
    private readonly TimeProvider _time;
    private readonly XengMetrics _metrics;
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

    public XengBetWriter(IXengRoundStore store, XengOptions options, RetryJitter jitter, TimeProvider time, XengMetrics metrics, ILogger<XengBetWriter> logger)
        : this(
            (batch, token) => (store ?? throw new ArgumentNullException(nameof(store))).PostBetBatchAsync(batch, options.Limits, token),
            (batch, token) => store.ReadBetBatchFateAsync(batch, token),
            jitter,
            time,
            metrics,
            logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(options);
    }

    /// <param name="post">Posts one batch — the store's in the host, the tests' own here.</param>
    /// <param name="fate">What became of a batch once its round is no longer open; null while it is: asked before every resend.</param>
    internal XengBetWriter(
        Func<XengBetBatch, CancellationToken, Task<XengBetBatchOutcome>> post,
        Func<XengBetBatch, CancellationToken, Task<XengBetBatchOutcome?>> fate,
        RetryJitter jitter,
        TimeProvider time,
        XengMetrics metrics,
        ILogger logger)
    {
        _post = post;
        _fate = fate;
        _jitter = jitter;
        _time = time;
        _metrics = metrics;
        _logger = logger;
    }

    /// <summary>Queues a request on <paramref name="roundId"/>; completes when its batch's fate is known. Never faults: a full queue answers busy at once.</summary>
    public Task<XengBetPlacement> PlaceAsync(long roundId, BetRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var pending = new Pending(roundId, request, new TaskCompletionSource<XengBetPlacement>(TaskCreationOptions.RunContinuationsAsynchronously));
        if (_queue.Writer.TryWrite(pending))
        {
            return pending.Placed.Task;
        }

        _metrics.Bet(XengBetPlacement.Busy.Outcome);
        return Task.FromResult(XengBetPlacement.Busy);
    }

    /// <summary>Writing and supervised from HERE, before the host serves: since .NET 10 ExecuteAsync starts later.</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var stop = _stop.Token;
        _loop = WriteAsync(stop);
        _supervised = BackgroundLoops.SuperviseAsync("Xeng's bet writer", stop, _loop);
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
            Answer(left, XengBetPlacement.Busy);
        }

        _stop.Dispose();
        Dispose();
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => _supervised ?? Task.CompletedTask;

    private async Task WriteAsync(CancellationToken stop)
    {
        // Requests of a later round a batch set aside, in their order: the next batch takes them before the queue's.
        var waiting = new Queue<Pending>();
        var batch = new List<Pending>(MaxBatch);
        var byRequest = new Dictionary<(long PlayerId, string CommandId), Pending>(MaxBatch);
        try
        {
            while (true)
            {
                var first = waiting.TryDequeue(out var queued) ? queued : await _queue.Reader.ReadAsync(stop);
                batch.Clear();
                byRequest.Clear();
                batch.Add(first);
                byRequest[(first.Request.PlayerId, first.Request.CommandId)] = first;
                while (batch.Count < MaxBatch && (waiting.TryDequeue(out queued) || _queue.Reader.TryRead(out queued)))
                {
                    if (queued.RoundId != first.RoundId)
                    {
                        // Another round's: it opens the next batch, and every request behind it keeps its place.
                        waiting = new Queue<Pending>([queued, .. waiting]);
                        break;
                    }

                    if (byRequest.TryGetValue((queued.Request.PlayerId, queued.Request.CommandId), out var earlier))
                    {
                        // The same request again shares the first one's answer, and is never posted beside it. Another request
                        // under its command id is refused: it is not that one.
                        if (queued.Request.HasTheStakesOf(earlier.Request.Stakes))
                        {
                            earlier.Followers.Add(queued);
                        }
                        else
                        {
                            Answer(queued, XengBetPlacement.AnotherUnderItsCommandId);
                        }

                        continue;
                    }

                    byRequest[(queued.Request.PlayerId, queued.Request.CommandId)] = queued;
                    batch.Add(queued);
                }

                await PostAsync(batch, stop);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ChannelClosedException && stop.IsCancellationRequested)
        {
            foreach (var pending in batch.Concat(waiting))
            {
                Answer(pending, XengBetPlacement.Busy);
            }
        }
    }

    private async Task PostAsync(List<Pending> batch, CancellationToken stop)
    {
        var number = Interlocked.Increment(ref _batches);
        var sent = new XengBetBatch(batch[0].RoundId, $"{_instance}:{number.ToString(CultureInfo.InvariantCulture)}", batch.Select(p => p.Request).ToList());

        // Why the batch MAY BE APPLIED; null while no attempt was told so (then nothing of it is applied). Once set, only an
        // answer takes it back.
        string? mayBeApplied = null;
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                XengBetBatchOutcome? outcome = null;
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
                        Answer(pending, XengBetPlacement.Busy);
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
                        ? new XengBetPlacement(answer, AfterItsRound: read)
                        : XengBetPlacement.Busy);
                }

                return;
            }
        }
        catch (OperationCanceledException) when (mayBeApplied is not null && stop.IsCancellationRequested)
        {
            Log.StoppedUnknown(_logger, sent.Key, sent.RoundId, sent.Requests.Count, mayBeApplied);
            foreach (var pending in batch)
            {
                Answer(pending, XengBetPlacement.Unknown);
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

    /// <summary>The request's answer, once — and its followers' (the same request sent again), counted.</summary>
    private void Answer(Pending pending, XengBetPlacement placement)
    {
        if (pending.Placed.TrySetResult(placement))
        {
            _metrics.Bet(placement.Outcome);
        }

        foreach (var follower in pending.Followers)
        {
            Answer(follower, placement);
        }
    }

    private sealed record Pending(long RoundId, BetRequest Request, TaskCompletionSource<XengBetPlacement> Placed)
    {
        /// <summary>The same (player, command id) sent again while this one was waiting: answered with it. The writer's loop only.</summary>
        public List<Pending> Followers { get; } = [];
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Xeng bet batch {Key} of round {RoundId} ({Requests} requests) was not applied ({Reason}); sending it again while its round is open")]
        public static partial void ResendingUnapplied(ILogger logger, string key, long roundId, int requests, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Xeng bet batch {Key} of round {RoundId} ({Requests} requests) may be applied — its outcome is not known ({Reason}); sending it again while its round is open, then reading its fate")]
        public static partial void ResendingMaybeApplied(ILogger logger, string key, long roundId, int requests, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "Xeng bet batch {Key} of round {RoundId} ({Requests} requests) failed; its requests are answered busy")]
        public static partial void Failed(ILogger logger, Exception exception, string key, long roundId, int requests);

        [LoggerMessage(Level = LogLevel.Error, Message = "Xeng bet batch {Key} of round {RoundId} ({Requests} requests) failed after a COMMIT without an answer: it may be applied, and is asked again until its fate is read")]
        public static partial void FailedMaybeApplied(ILogger logger, Exception exception, string key, long roundId, int requests);

        [LoggerMessage(Level = LogLevel.Error, Message = "Xeng bet batch {Key} of round {RoundId} ({Requests} requests): the writer stopped before its outcome was known ({Reason}); its requests may be in the round, and are settled or refunded with it if they are")]
        public static partial void StoppedUnknown(ILogger logger, string key, long roundId, int requests, string reason);
    }
}
