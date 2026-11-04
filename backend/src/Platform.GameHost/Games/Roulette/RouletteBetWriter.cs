using System.Globalization;
using System.Threading.Channels;
using Games.Roulette;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Roulette;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Persistence;

namespace Platform.GameHost.Games.Roulette;

/// <summary>What became of one betting request: its answer (taken, already taken, refused), or none — the host is busy.</summary>
/// <param name="MayBeTaken">
/// No answer, and the request MAY be in the round: the writer stopped while a COMMIT of its batch had no answer. Never the
/// same as <see cref="Busy"/>, which says it is not.
/// </param>
/// <param name="AfterItsRound">The answer was read once the round was no longer open (the batch's fate), not posted.</param>
internal readonly record struct RouletteBetPlacement(RouletteBetAnswer? Answer, bool MayBeTaken = false, bool AfterItsRound = false)
{
    /// <summary>
    /// Not taken, for no reason the player can act on: the queue was full, the batch failed with nothing applied, the writer
    /// stopped before any attempt of the batch could have applied it.
    /// </summary>
    public static readonly RouletteBetPlacement Busy = new(null);

    /// <summary>Taken or not, nobody here knows: the writer stopped while a COMMIT of the batch had no answer.</summary>
    public static readonly RouletteBetPlacement Unknown = new(null, MayBeTaken: true);

    /// <summary>Refused: another request of the player is under its number (idx), with other stakes.</summary>
    public static readonly RouletteBetPlacement AnotherUnderItsNumber =
        new(new RouletteBetAnswer(RouletteBetFate.Refused, BetRefusal.Malformed, new Dictionary<int, long>()));

    /// <summary>Refused: it names a request of its socket this round refused, by its own number or in its remains (<see cref="BetRefusal.NamesARefusedRequest"/>).</summary>
    public static readonly RouletteBetPlacement NamesARefusedRequest =
        new(new RouletteBetAnswer(RouletteBetFate.Refused, BetRefusal.NamesARefusedRequest, new Dictionary<int, long>()));

    /// <summary>The outcome tag of roulette.bets.</summary>
    public string Outcome => Answer switch
    {
        { Fate: RouletteBetFate.Taken } => AfterItsRound ? "taken-after-round" : "taken",
        { Fate: RouletteBetFate.AlreadyTaken } => "already-taken",
        { Fate: RouletteBetFate.Refused, Refusal: { } refusal } => "refused-" + refusal.ToString().ToLowerInvariant(),
        { Fate: RouletteBetFate.Refused } => "not-in-round",
        _ => MayBeTaken ? "unknown" : "busy",
    };
}

/// <summary>What became of one cancel: its answer, or none — the host is busy, or nobody here knows.</summary>
/// <param name="MayBeDone">
/// No answer, and the money MAY be back: the writer stopped while a COMMIT of the cancel had no answer. Nothing is told the client
/// then: its three seconds run out, it goes to panic and asks the state, which the database answers (GameState3959.ts:211-220).
/// </param>
internal readonly record struct RouletteCancelPlacement(RouletteCancelOutcome? Answer, bool MayBeDone = false)
{
    /// <summary>Not done, for no reason the player can act on: the queue was full, the cancel failed with nothing applied.</summary>
    public static readonly RouletteCancelPlacement Busy = new(null);

    /// <summary>Done or not, nobody here knows.</summary>
    public static readonly RouletteCancelPlacement Unknown = new(null, MayBeDone: true);

    /// <summary>The outcome tag of roulette.cancels.</summary>
    public string Outcome => Answer switch
    {
        { Refusal: { } refusal } => "refused-" + refusal.ToString().ToLowerInvariant(),
        not null => "done",
        _ => MayBeDone ? "unknown" : "busy",
    };
}

/// <summary>
/// Turns this host's Roulette betting requests into ledger batches — Sicbo's writer for Roulette's store, by design
/// (docs/THIET-KE-ROULETTE.md §4.5; the same cc30 betting path, three rounds of fixes on production went into it): ONE batch in flight at a time, every request that arrives
/// meanwhile in the next one, up to <see cref="MaxBatch"/>; only requests of one round share a batch. 🔴 A cancel
/// (<see cref="CancelAsync"/>, docs/THIET-KE-ROULETTE.md §4.6) goes through the SAME queue, in its order among the bets, alone in a
/// transaction of its own: a bet that came before it is in the round when it runs, a bet that came after it is decided against what
/// it left.
/// </summary>
/// <remarks>
/// <para>A batch that failed in a way that passes is sent again — the SAME batch under the SAME key (CLAUDE.md rule 10).
/// Before every resend the round is asked (<see cref="IRouletteRoundStore.ReadBetBatchFateAsync"/>): open, the batch goes
/// again; no longer open, nothing can apply it any more, and what the database holds of it is its fate — read, never
/// guessed, never posted again.</para>
/// <para>Whether a failure ends a batch depends on whether the ledger ever said it MAY BE APPLIED (a COMMIT without an
/// answer, or its key found applied): never — a failure that will not pass ends it, its requests answered busy, which is
/// true; once — only an answer ends it (a resend's, or the fate read), never a failure.</para>
/// <para>A request whose (player, idx) is already in the batch being formed is never posted beside it (the store refuses a
/// batch that names a (player, idx) twice): from the same socket with the same stakes — the client sent it again — it gets
/// the first one's answer; from the same socket with other stakes it is refused; from another socket (another tab of the
/// player, numbering on its own) it waits for the next batch, decided there on its own against what the round holds then —
/// never given an answer about another socket's request, which the remains of its socket's next ones know nothing of. Every
/// later request of that socket waits with it, in order (one may name it in its remains); the batch fills on with
/// everybody else's, so two tabs sending the same numbers never cut a batch short.</para>
/// <para>A request that names a request of its socket this round answered NOT taken — refused, busy, unknown, or refused
/// before it reached the writer (<see cref="NoteRefused"/>) — is refused before it is posted
/// (<see cref="BetRefusal.NamesARefusedRequest"/>): in its remains, its totals hold that one's chips, which the client took
/// back; by its own number, it is a copy of that one the client resent (game-network.ts CommandManager.onCannotSendMessage:
/// the same command again after ~1.5 s without its ack), whose command was answered refused. Every answer is known before
/// the next batch is formed, and a batch holds one request of a socket under a number, so a request answered refused is
/// never named by a later one in vain.</para>
/// <para>It serves the sockets through the drain and stops when the host is disposed; requests still queued then are
/// answered busy, a batch that may be applied <see cref="RouletteBetPlacement.Unknown"/>. Its loop ending before that fails
/// the host (<see cref="BackgroundLoops"/>).</para>
/// </remarks>
internal sealed partial class RouletteBetWriter : BackgroundService, IAsyncDisposable
{
    /// <summary>Requests waiting at most; one more is answered busy at once.</summary>
    public const int Capacity = 10_000;

    /// <summary>Requests in one ledger transaction at most.</summary>
    public const int MaxBatch = 256;

    /// <summary>Nominal pauses before resending a batch; the last repeats. Spread by the host's jitter.</summary>
    private static readonly TimeSpan[] Pauses =
        [TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8)];

    private readonly Func<RouletteBetBatch, CancellationToken, Task<RouletteBetBatchOutcome>> _post;
    private readonly Func<RouletteBetBatch, CancellationToken, Task<RouletteBetBatchOutcome?>> _fate;
    private readonly Func<RouletteCancelRequest, CancellationToken, Task<RouletteCancelOutcome>> _cancel;
    private readonly RetryJitter _jitter;
    private readonly TimeProvider _time;
    private readonly RouletteMetrics _metrics;
    private readonly ILogger _logger;
    private readonly Channel<Item> _queue = Channel.CreateBounded<Item>(
        new BoundedChannelOptions(Capacity) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });

    // One per process start: a batch key is never reused, even by a container that restarts with the same name.
    private readonly string _instance = Guid.NewGuid().ToString("N");
    private readonly CancellationTokenSource _stop = new();

    // The requests of the newest round answered NOT taken, by (socket, idx): what a later request's remains may not name.
    private readonly Lock _refusedLock = new();
    private readonly HashSet<(Guid Socket, long Index)> _refused = [];
    private long _refusedRound;
    private long _batches;
    private int _disposed;
    private Task? _loop;
    private Task? _supervised;

    public RouletteBetWriter(IRouletteRoundStore store, RouletteOptions options, RetryJitter jitter, TimeProvider time, RouletteMetrics metrics, ILogger<RouletteBetWriter> logger)
        : this(
            (batch, token) => (store ?? throw new ArgumentNullException(nameof(store))).PostBetBatchAsync(batch, options.Limits, token),
            (batch, token) => store.ReadBetBatchFateAsync(batch, token),
            (request, token) => store.CancelBetsAsync(request, token),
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
    /// <param name="cancel">Takes back what a player holds in a round: the store's in the host, the tests' own here.</param>
    internal RouletteBetWriter(
        Func<RouletteBetBatch, CancellationToken, Task<RouletteBetBatchOutcome>> post,
        Func<RouletteBetBatch, CancellationToken, Task<RouletteBetBatchOutcome?>> fate,
        Func<RouletteCancelRequest, CancellationToken, Task<RouletteCancelOutcome>> cancel,
        RetryJitter jitter,
        TimeProvider time,
        RouletteMetrics metrics,
        ILogger logger)
    {
        _post = post;
        _fate = fate;
        _cancel = cancel;
        _jitter = jitter;
        _time = time;
        _metrics = metrics;
        _logger = logger;
    }

    /// <summary>Queues a request on <paramref name="roundId"/>; completes when its batch's fate is known. Never faults: a full queue answers busy at once.</summary>
    public Task<RouletteBetPlacement> PlaceAsync(long roundId, BetRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var pending = new Pending(roundId, request, new TaskCompletionSource<RouletteBetPlacement>(TaskCreationOptions.RunContinuationsAsynchronously));
        if (_queue.Writer.TryWrite(pending))
        {
            return pending.Placed.Task;
        }

        _metrics.Bet(RouletteBetPlacement.Busy.Outcome);
        Note(roundId, request);
        return Task.FromResult(RouletteBetPlacement.Busy);
    }

    /// <summary>
    /// Queues a cancel, behind every bet of its socket already queued; completes when its outcome is known, or known to be unknown.
    /// Never faults: a full queue answers busy at once.
    /// </summary>
    public Task<RouletteCancelPlacement> CancelAsync(RouletteCancelRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var pending = new PendingCancel(request.RoundId, request, new TaskCompletionSource<RouletteCancelPlacement>(TaskCreationOptions.RunContinuationsAsynchronously));
        if (_queue.Writer.TryWrite(pending))
        {
            return pending.Done.Task;
        }

        _metrics.Cancel(RouletteCancelPlacement.Busy.Outcome);
        return Task.FromResult(RouletteCancelPlacement.Busy);
    }

    /// <summary>
    /// A request of <paramref name="socket"/> refused before it reached the writer (the session's own checks): a later
    /// request of the socket naming it in its remains is refused. Any thread.
    /// </summary>
    public void NoteRefused(long roundId, Guid socket, long index)
    {
        lock (_refusedLock)
        {
            if (roundId > _refusedRound)
            {
                // A new round: the last one's requests can no longer be named by a request that is taken.
                _refused.Clear();
                _refusedRound = roundId;
            }

            if (roundId == _refusedRound)
            {
                _refused.Add((socket, index));
            }
        }
    }

    private void Note(long roundId, BetRequest request)
    {
        if (request.Socket is { } socket)
        {
            NoteRefused(roundId, socket, request.Index);
        }
    }

    /// <summary>The request names a request of its socket this round answered not taken: by its own number, or in its remains.</summary>
    private bool NamesARefused(Pending pending)
    {
        if (pending.Request.Socket is not { } socket)
        {
            return false;
        }

        lock (_refusedLock)
        {
            return pending.RoundId == _refusedRound
                && (_refused.Contains((socket, pending.Request.Index)) || pending.Request.Remains.Any(index => _refused.Contains((socket, index))));
        }
    }

    /// <summary>Writing and supervised from HERE, before the host serves: since .NET 10 ExecuteAsync starts later.</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var stop = _stop.Token;
        _loop = WriteAsync(stop);
        _supervised = BackgroundLoops.SuperviseAsync("Roulette's bet writer", stop, _loop);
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
            AnswerBusy(left);
        }

        _stop.Dispose();
        Dispose();
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => _supervised ?? Task.CompletedTask;

    private async Task WriteAsync(CancellationToken stop)
    {
        // Requests a batch set aside, in their order: the next batch takes them before the queue's.
        var waiting = new Queue<Item>();
        var setAside = new List<Item>();
        // Sockets the batch being formed holds back: one of their requests was set aside, so every later one is too.
        var held = new HashSet<(long PlayerId, Guid? Socket)>();
        var batch = new List<Pending>(MaxBatch);
        var byRequest = new Dictionary<(long PlayerId, long Index), Pending>(MaxBatch);
        try
        {
            while (true)
            {
                var taken = waiting.TryDequeue(out var queued) ? queued : await _queue.Reader.ReadAsync(stop);
                batch.Clear();
                byRequest.Clear();
                held.Clear();
                if (taken is PendingCancel cancel)
                {
                    await CancelOneAsync(cancel, stop);
                    continue;
                }

                var first = (Pending)taken;
                if (NamesARefused(first))
                {
                    Answer(first, RouletteBetPlacement.NamesARefusedRequest);
                    continue;
                }

                batch.Add(first);
                byRequest[(first.Request.PlayerId, first.Request.Index)] = first;
                while (batch.Count < MaxBatch && (waiting.TryDequeue(out queued) || _queue.Reader.TryRead(out queued)))
                {
                    // A cancel closes the batch: whatever comes after it is decided after it.
                    if (queued is not Pending next || next.RoundId != first.RoundId)
                    {
                        setAside.Add(queued);
                        break;
                    }

                    var socket = (next.Request.PlayerId, next.Request.Socket);
                    if (held.Contains(socket))
                    {
                        setAside.Add(next);
                        continue;
                    }

                    if (byRequest.TryGetValue((next.Request.PlayerId, next.Request.Index), out var earlier))
                    {
                        if (next.Request.Socket != earlier.Request.Socket)
                        {
                            // Another tab of the player under the same number: decided in the next batch, on its own — and
                            // so is every later request of its socket, whose remains may name it: none is taken before its
                            // fate is known. The batch fills on with everybody else's.
                            held.Add(socket);
                            setAside.Add(next);
                            continue;
                        }

                        // The same request again: it shares the first one's answer, and is never posted beside it. Another
                        // request of the socket under the same number is refused: it is not that one.
                        if (next.Request.HasTheStakesOf(earlier.Request.Stakes))
                        {
                            earlier.Followers.Add(next);
                        }
                        else
                        {
                            Answer(next, RouletteBetPlacement.AnotherUnderItsNumber);
                        }

                        continue;
                    }

                    // After the resends: one shares its first's answer, whatever was refused since.
                    if (NamesARefused(next))
                    {
                        Answer(next, RouletteBetPlacement.NamesARefusedRequest);
                        continue;
                    }

                    byRequest[(next.Request.PlayerId, next.Request.Index)] = next;
                    batch.Add(next);
                }

                if (setAside.Count > 0)
                {
                    // Set aside by this batch, then those it never reached: every socket's requests stay in their order.
                    setAside.AddRange(waiting);
                    waiting = new Queue<Item>(setAside);
                    setAside.Clear();
                }

                await PostAsync(batch, stop);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ChannelClosedException && stop.IsCancellationRequested)
        {
            foreach (var pending in batch.Concat<Item>(waiting))
            {
                AnswerBusy(pending);
            }
        }
    }

    private async Task PostAsync(List<Pending> batch, CancellationToken stop)
    {
        var number = Interlocked.Increment(ref _batches);
        var sent = new RouletteBetBatch(batch[0].RoundId, $"{_instance}:{number.ToString(CultureInfo.InvariantCulture)}", batch.Select(p => p.Request).ToList());

        // Why the batch MAY BE APPLIED; null while no attempt was told so (then nothing of it is applied). Once set, only an
        // answer takes it back.
        string? mayBeApplied = null;
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                RouletteBetBatchOutcome? outcome = null;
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
                        Answer(pending, RouletteBetPlacement.Busy);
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
                        ? new RouletteBetPlacement(answer, AfterItsRound: read)
                        : RouletteBetPlacement.Busy);
                }

                return;
            }
        }
        catch (OperationCanceledException) when (mayBeApplied is not null && stop.IsCancellationRequested)
        {
            Log.StoppedUnknown(_logger, sent.Key, sent.RoundId, sent.Requests.Count, mayBeApplied);
            foreach (var pending in batch)
            {
                Answer(pending, RouletteBetPlacement.Unknown);
            }

            throw;
        }
    }

    /// <summary>
    /// One cancel, its own transaction. A failure that passes is sent again under the SAME request id (CLAUDE.md rule 10): the store
    /// finds a cancel already done by it and answers from it, and once the round has closed refuses one that was not. So only an answer
    /// ends it — as a batch's, once the ledger said it MAY BE APPLIED; before that, a failure that will not pass is answered busy, true.
    /// </summary>
    private async Task CancelOneAsync(PendingCancel pending, CancellationToken stop)
    {
        string? mayBeDone = null;
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    Answer(pending, new RouletteCancelPlacement(await _cancel(pending.Request, stop)));
                    return;
                }
                catch (Exception ex) when (Passes(ex))
                {
                    if (MayHaveApplied(ex))
                    {
                        mayBeDone = DatabaseErrors.Describe(ex);
                    }

                    stop.ThrowIfCancellationRequested();
                    Log.CancelResending(_logger, pending.RoundId, DatabaseErrors.Describe(ex));
                }
                catch (Exception ex) when (mayBeDone is not null)
                {
                    // Says nothing about a cancel an earlier attempt may have done: asked again, until it is answered.
                    stop.ThrowIfCancellationRequested();
                    Log.CancelFailedMaybeDone(_logger, ex, pending.RoundId);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
                {
                    Log.CancelFailed(_logger, ex, pending.RoundId);
                    Answer(pending, RouletteCancelPlacement.Busy);
                    return;
                }

                await Task.Delay(_jitter.Spread(Pauses[Math.Min(attempt, Pauses.Length - 1)]), _time, stop);
            }
        }
        catch (OperationCanceledException) when (mayBeDone is not null && stop.IsCancellationRequested)
        {
            Log.CancelStoppedUnknown(_logger, pending.RoundId, mayBeDone);
            Answer(pending, RouletteCancelPlacement.Unknown);
            throw;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            Answer(pending, RouletteCancelPlacement.Busy);
            throw;
        }
    }

    /// <summary>A failure that passes: the database could not be used just now, or the outcome is not known.</summary>
    private static bool Passes(Exception exception) =>
        exception is LedgerOutcomeUnknownException or LedgerUnavailableException || DatabaseErrors.IsTransient(exception);

    /// <summary>The ledger says the batch's key MAY be applied, or IS (see <see cref="TaiXiu.BetWriter"/>).</summary>
    private static bool MayHaveApplied(Exception exception) =>
        exception is LedgerOutcomeUnknownException { Cause: not UnknownOutcomeCause.KeyHeldByAnotherAttempt };

    /// <summary>
    /// The request's answer, once — and its followers' (the same request sent again), counted. One not taken is noted
    /// before the next batch is formed: the client takes its chips back (an <c>ep 0031</c>, RouletteSession.PlaceAsync).
    /// </summary>
    private void Answer(Pending pending, RouletteBetPlacement placement)
    {
        if (pending.Placed.TrySetResult(placement))
        {
            _metrics.Bet(placement.Outcome);
            if (placement.Answer is not { Fate: RouletteBetFate.Taken or RouletteBetFate.AlreadyTaken })
            {
                Note(pending.RoundId, pending.Request);
            }
        }

        foreach (var follower in pending.Followers)
        {
            Answer(follower, placement);
        }
    }

    private void Answer(PendingCancel pending, RouletteCancelPlacement placement)
    {
        if (pending.Done.TrySetResult(placement))
        {
            _metrics.Cancel(placement.Outcome);
        }
    }

    private void AnswerBusy(Item item)
    {
        switch (item)
        {
            case Pending pending:
                Answer(pending, RouletteBetPlacement.Busy);
                break;
            case PendingCancel cancel:
                Answer(cancel, RouletteCancelPlacement.Busy);
                break;
        }
    }

    /// <summary>What the queue carries, in the order it came.</summary>
    private abstract record Item(long RoundId);

    private sealed record PendingCancel(long RoundId, RouletteCancelRequest Request, TaskCompletionSource<RouletteCancelPlacement> Done) : Item(RoundId);

    private sealed record Pending(long RoundId, BetRequest Request, TaskCompletionSource<RouletteBetPlacement> Placed) : Item(RoundId)
    {
        /// <summary>The same (player, idx) sent again while this one was waiting: answered with it. The writer's loop only.</summary>
        public List<Pending> Followers { get; } = [];
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A cancel in Roulette round {RoundId} got no answer ({Reason}); sending it again under the same request id")]
        public static partial void CancelResending(ILogger logger, long roundId, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "A cancel in Roulette round {RoundId} failed after a COMMIT without an answer: it may be done, and is asked again until it is answered")]
        public static partial void CancelFailedMaybeDone(ILogger logger, Exception exception, long roundId);

        [LoggerMessage(Level = LogLevel.Error, Message = "A cancel in Roulette round {RoundId} failed with nothing applied; answered busy")]
        public static partial void CancelFailed(ILogger logger, Exception exception, long roundId);

        [LoggerMessage(Level = LogLevel.Error, Message = "A cancel in Roulette round {RoundId}: the writer stopped before its outcome was known ({Reason}); the database holds what it came to")]
        public static partial void CancelStoppedUnknown(ILogger logger, long roundId, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Roulette bet batch {Key} of round {RoundId} ({Requests} requests) was not applied ({Reason}); sending it again while its round is open")]
        public static partial void ResendingUnapplied(ILogger logger, string key, long roundId, int requests, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Roulette bet batch {Key} of round {RoundId} ({Requests} requests) may be applied — its outcome is not known ({Reason}); sending it again while its round is open, then reading its fate")]
        public static partial void ResendingMaybeApplied(ILogger logger, string key, long roundId, int requests, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "Roulette bet batch {Key} of round {RoundId} ({Requests} requests) failed; its requests are answered busy")]
        public static partial void Failed(ILogger logger, Exception exception, string key, long roundId, int requests);

        [LoggerMessage(Level = LogLevel.Error, Message = "Roulette bet batch {Key} of round {RoundId} ({Requests} requests) failed after a COMMIT without an answer: it may be applied, and is asked again until its fate is read")]
        public static partial void FailedMaybeApplied(ILogger logger, Exception exception, string key, long roundId, int requests);

        [LoggerMessage(Level = LogLevel.Error, Message = "Roulette bet batch {Key} of round {RoundId} ({Requests} requests): the writer stopped before its outcome was known ({Reason}); its requests may be in the round, and are settled or refunded with it if they are")]
        public static partial void StoppedUnknown(ILogger logger, string key, long roundId, int requests, string reason);
    }
}
