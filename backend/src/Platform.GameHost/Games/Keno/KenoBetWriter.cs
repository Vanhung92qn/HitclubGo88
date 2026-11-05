using System.Globalization;
using System.Threading.Channels;
using Games.Keno;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Keno;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Persistence;

namespace Platform.GameHost.Games.Keno;

/// <summary>What became of one side bet request: its answer (taken, already taken, refused), or none — the host is busy.</summary>
/// <param name="MayBeTaken">
/// No answer, and the request MAY be in the round: the writer stopped while a COMMIT of its batch had no answer. Never the same as
/// <see cref="Busy"/>, which says it is not.
/// </param>
/// <param name="AfterItsRound">The answer was read once the round was no longer open (the batch's fate), not posted.</param>
internal readonly record struct KenoBetPlacement(KenoBetAnswer? Answer, bool MayBeTaken = false, bool AfterItsRound = false)
{
    /// <summary>
    /// Not taken, for no reason the player can act on: the queue was full, the batch failed with nothing applied, the writer stopped before
    /// any attempt of the batch could have applied it.
    /// </summary>
    public static readonly KenoBetPlacement Busy = new(null);

    /// <summary>Taken or not, nobody here knows: the writer stopped while a COMMIT of the batch had no answer.</summary>
    public static readonly KenoBetPlacement Unknown = new(null, MayBeTaken: true);

    /// <summary>Refused: another request of the player is under its number (idx), with other stakes.</summary>
    public static readonly KenoBetPlacement AnotherUnderItsNumber =
        new(new KenoBetAnswer(KenoBetFate.Refused, BetRefusal.Malformed, new Dictionary<int, long>()));

    /// <summary>The outcome tag of keno.bets.</summary>
    public string Outcome => Answer switch
    {
        { Fate: KenoBetFate.Taken } => AfterItsRound ? "taken-after-round" : "taken",
        { Fate: KenoBetFate.AlreadyTaken } => "already-taken",
        { Fate: KenoBetFate.Refused, Refusal: { } refusal } => "refused-" + refusal.ToString().ToLowerInvariant(),
        { Fate: KenoBetFate.Refused } => "not-in-round",
        _ => MayBeTaken ? "unknown" : "busy",
    };
}

/// <summary>What became of one ticket order: its outcome, or none — the host is busy, or nobody here knows.</summary>
/// <param name="MayBeBought">
/// No outcome, and the tickets MAY be bought: the writer stopped while a COMMIT of the order had no answer. Nothing is told the client then:
/// its three seconds run out, it goes to panic and asks the state, which the database answers (GameState3995.ts:167-175).
/// </param>
internal readonly record struct KenoTicketPlacement(KenoTicketOutcome? Outcome, bool MayBeBought = false)
{
    /// <summary>Not bought, for no reason the player can act on: the queue was full, the order failed with nothing applied.</summary>
    public static readonly KenoTicketPlacement Busy = new(null);

    /// <summary>Bought or not, nobody here knows.</summary>
    public static readonly KenoTicketPlacement Unknown = new(null, MayBeBought: true);

    /// <summary>The outcome tag of keno.tickets.</summary>
    public string Tag => Outcome switch
    {
        { Verdict: TicketVerdict.Buy } => "bought",
        { Verdict: TicketVerdict.Replay } => "replayed",
        { Refusal: { } refusal } => "refused-" + refusal.ToString().ToLowerInvariant(),
        not null => "refused",
        _ => MayBeBought ? "unknown" : "busy",
    };
}

/// <summary>
/// Turns this host's Keno side bet requests into ledger batches — Roulette's writer for Keno's store (docs/THIET-KE-KENO.md §4.5): ONE batch in
/// flight at a time, every request that arrives meanwhile in the next one, up to <see cref="MaxBatch"/>; only requests of one round share a
/// batch. 🔴 Without Roulette's remains rule: Keno's client never takes an answered request out of its remains (GameState3995.ts:218-263), so
/// they name every request of the round, and nothing is refused for naming one. A ticket order (<see cref="BuyAsync"/>, §4.6) goes through the
/// SAME queue, in its order among the bets, alone in a transaction of its own — as Roulette's cancel.
/// </summary>
/// <remarks>
/// <para>A batch that failed in a way that passes is sent again — the SAME batch under the SAME key (CLAUDE.md rule 10). Before every resend the
/// round is asked (<see cref="IKenoRoundStore.ReadBetBatchFateAsync"/>): open, the batch goes again; no longer open, nothing can apply it any
/// more, and what the database holds of it is its fate — read, never guessed, never posted again.</para>
/// <para>Whether a failure ends a batch or an order depends on whether the ledger ever said it MAY BE APPLIED (a COMMIT without an answer, or its
/// key found applied): never — a failure that will not pass ends it, answered busy, which is true; once — only an answer ends it, never a
/// failure. An order is sent again under its SAME request id: the store reads back what an earlier attempt bought.</para>
/// <para>A request whose (player, idx) is already in the batch being formed is never posted beside it (the store refuses a batch that names a
/// (player, idx) twice): from the same socket with the same stakes — the client sent it again — it gets the first one's answer; from the same
/// socket with other stakes it is refused; from another socket (another tab of the player, numbering on its own) it waits for the next batch,
/// with every later request of that socket, in order.</para>
/// <para>It serves the sockets through the drain and stops when the host is disposed; requests still queued then are answered busy, a batch or
/// an order that may be applied <see cref="KenoBetPlacement.Unknown"/> / <see cref="KenoTicketPlacement.Unknown"/>. Its loop ending before that
/// fails the host (<see cref="BackgroundLoops"/>).</para>
/// </remarks>
internal sealed partial class KenoBetWriter : BackgroundService, IAsyncDisposable
{
    /// <summary>Requests waiting at most; one more is answered busy at once.</summary>
    public const int Capacity = 10_000;

    /// <summary>Requests in one ledger transaction at most.</summary>
    public const int MaxBatch = 256;

    /// <summary>Nominal pauses before resending a batch or an order; the last repeats. Spread by the host's jitter.</summary>
    private static readonly TimeSpan[] Pauses =
        [TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8)];

    private readonly Func<KenoBetBatch, CancellationToken, Task<KenoBetBatchOutcome>> _post;
    private readonly Func<KenoBetBatch, CancellationToken, Task<KenoBetBatchOutcome?>> _fate;
    private readonly Func<KenoTicketRequest, CancellationToken, Task<KenoTicketOutcome>> _buy;
    private readonly RetryJitter _jitter;
    private readonly TimeProvider _time;
    private readonly KenoMetrics _metrics;
    private readonly ILogger _logger;
    private readonly Channel<Item> _queue = Channel.CreateBounded<Item>(
        new BoundedChannelOptions(Capacity) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });

    // One per process start: a batch key is never reused, even by a container that restarts with the same name.
    private readonly string _instance = Guid.NewGuid().ToString("N");
    private readonly CancellationTokenSource _stop = new();
    private long _batches;
    private int _disposed;
    private Task? _loop;
    private Task? _supervised;

    public KenoBetWriter(IKenoRoundStore store, KenoOptions options, RetryJitter jitter, TimeProvider time, KenoMetrics metrics, ILogger<KenoBetWriter> logger)
        : this(
            (batch, token) => (store ?? throw new ArgumentNullException(nameof(store))).PostBetBatchAsync(batch, options.Limits, token),
            (batch, token) => store.ReadBetBatchFateAsync(batch, token),
            (order, token) => store.BuyTicketsAsync(order, options.Limits, token),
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
    /// <param name="buy">Buys an order of tickets: the store's in the host, the tests' own here.</param>
    internal KenoBetWriter(
        Func<KenoBetBatch, CancellationToken, Task<KenoBetBatchOutcome>> post,
        Func<KenoBetBatch, CancellationToken, Task<KenoBetBatchOutcome?>> fate,
        Func<KenoTicketRequest, CancellationToken, Task<KenoTicketOutcome>> buy,
        RetryJitter jitter,
        TimeProvider time,
        KenoMetrics metrics,
        ILogger logger)
    {
        _post = post;
        _fate = fate;
        _buy = buy;
        _jitter = jitter;
        _time = time;
        _metrics = metrics;
        _logger = logger;
    }

    /// <summary>
    /// Queues a side bet request of <paramref name="socket"/> on <paramref name="roundId"/>; completes when its batch's fate is known. Never
    /// faults: a full queue answers busy at once.
    /// </summary>
    public Task<KenoBetPlacement> PlaceAsync(long roundId, Guid socket, BetRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var pending = new Pending(roundId, socket, request, new TaskCompletionSource<KenoBetPlacement>(TaskCreationOptions.RunContinuationsAsynchronously));
        if (_queue.Writer.TryWrite(pending))
        {
            return pending.Placed.Task;
        }

        _metrics.Bet(KenoBetPlacement.Busy.Outcome);
        return Task.FromResult(KenoBetPlacement.Busy);
    }

    /// <summary>
    /// Queues a ticket order, behind every bet of its socket already queued; completes when its outcome is known, or known to be unknown.
    /// Never faults: a full queue answers busy at once.
    /// </summary>
    public Task<KenoTicketPlacement> BuyAsync(KenoTicketRequest order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var pending = new PendingOrder(order.RoundId, order, new TaskCompletionSource<KenoTicketPlacement>(TaskCreationOptions.RunContinuationsAsynchronously));
        if (_queue.Writer.TryWrite(pending))
        {
            return pending.Done.Task;
        }

        _metrics.Ticket(KenoTicketPlacement.Busy.Tag);
        return Task.FromResult(KenoTicketPlacement.Busy);
    }

    /// <summary>Writing and supervised from HERE, before the host serves: since .NET 10 ExecuteAsync starts later.</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var stop = _stop.Token;
        _loop = WriteAsync(stop);
        _supervised = BackgroundLoops.SuperviseAsync("Keno's bet writer", stop, _loop);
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
        var held = new HashSet<(long PlayerId, Guid Socket)>();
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
                if (taken is PendingOrder order)
                {
                    await BuyOneAsync(order, stop);
                    continue;
                }

                var first = (Pending)taken;
                batch.Add(first);
                byRequest[(first.Request.PlayerId, first.Request.Index)] = first;
                while (batch.Count < MaxBatch && (waiting.TryDequeue(out queued) || _queue.Reader.TryRead(out queued)))
                {
                    // An order closes the batch: whatever comes after it is decided after it.
                    if (queued is not Pending next || next.RoundId != first.RoundId)
                    {
                        setAside.Add(queued);
                        break;
                    }

                    var socket = (next.Request.PlayerId, next.Socket);
                    if (held.Contains(socket))
                    {
                        setAside.Add(next);
                        continue;
                    }

                    if (byRequest.TryGetValue((next.Request.PlayerId, next.Request.Index), out var earlier))
                    {
                        if (next.Socket != earlier.Socket)
                        {
                            // Another tab of the player under the same number: decided in the next batch, on its own — and so is every later
                            // request of its socket, in order. The batch fills on with everybody else's.
                            held.Add(socket);
                            setAside.Add(next);
                            continue;
                        }

                        // The same request again: it shares the first one's answer, and is never posted beside it. Another request of the
                        // socket under the same number is refused: it is not that one.
                        if (next.Request.HasTheStakesOf(earlier.Request.Stakes))
                        {
                            earlier.Followers.Add(next);
                        }
                        else
                        {
                            Answer(next, KenoBetPlacement.AnotherUnderItsNumber);
                        }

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
        var sent = new KenoBetBatch(batch[0].RoundId, $"{_instance}:{number.ToString(CultureInfo.InvariantCulture)}", batch.Select(p => p.Request).ToList());

        // Why the batch MAY BE APPLIED; null while no attempt was told so (then nothing of it is applied). Once set, only an answer takes it
        // back.
        string? mayBeApplied = null;
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                KenoBetBatchOutcome? outcome = null;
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
                        Answer(pending, KenoBetPlacement.Busy);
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
                        ? new KenoBetPlacement(answer, AfterItsRound: read)
                        : KenoBetPlacement.Busy);
                }

                return;
            }
        }
        catch (OperationCanceledException) when (mayBeApplied is not null && stop.IsCancellationRequested)
        {
            Log.StoppedUnknown(_logger, sent.Key, sent.RoundId, sent.Requests.Count, mayBeApplied);
            foreach (var pending in batch)
            {
                Answer(pending, KenoBetPlacement.Unknown);
            }

            throw;
        }
    }

    /// <summary>
    /// One ticket order, its own transaction. A failure that passes is sent again under the SAME request id (CLAUDE.md rule 10): the store finds
    /// an order already bought under it and reads it back, and once the round has closed refuses one that was not. So only an answer ends it once
    /// the ledger said it MAY BE APPLIED; before that, a failure that will not pass is answered busy, true.
    /// </summary>
    private async Task BuyOneAsync(PendingOrder pending, CancellationToken stop)
    {
        string? mayBeBought = null;
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    Answer(pending, new KenoTicketPlacement(await _buy(pending.Order, stop)));
                    return;
                }
                catch (Exception ex) when (Passes(ex))
                {
                    if (MayHaveApplied(ex))
                    {
                        mayBeBought = DatabaseErrors.Describe(ex);
                    }

                    stop.ThrowIfCancellationRequested();
                    Log.OrderResending(_logger, pending.RoundId, DatabaseErrors.Describe(ex));
                }
                catch (Exception ex) when (mayBeBought is not null)
                {
                    // Says nothing about an order an earlier attempt may have bought: asked again, until it is answered.
                    stop.ThrowIfCancellationRequested();
                    Log.OrderFailedMaybeBought(_logger, ex, pending.RoundId);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
                {
                    Log.OrderFailed(_logger, ex, pending.RoundId);
                    Answer(pending, KenoTicketPlacement.Busy);
                    return;
                }

                await Task.Delay(_jitter.Spread(Pauses[Math.Min(attempt, Pauses.Length - 1)]), _time, stop);
            }
        }
        catch (OperationCanceledException) when (mayBeBought is not null && stop.IsCancellationRequested)
        {
            Log.OrderStoppedUnknown(_logger, pending.RoundId, mayBeBought);
            Answer(pending, KenoTicketPlacement.Unknown);
            throw;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            Answer(pending, KenoTicketPlacement.Busy);
            throw;
        }
    }

    /// <summary>A failure that passes: the database could not be used just now, or the outcome is not known.</summary>
    private static bool Passes(Exception exception) =>
        exception is LedgerOutcomeUnknownException or LedgerUnavailableException || DatabaseErrors.IsTransient(exception);

    /// <summary>The ledger says the key MAY be applied, or IS (see <see cref="TaiXiu.BetWriter"/>).</summary>
    private static bool MayHaveApplied(Exception exception) =>
        exception is LedgerOutcomeUnknownException { Cause: not UnknownOutcomeCause.KeyHeldByAnotherAttempt };

    /// <summary>The request's answer, once — and its followers' (the same request sent again), counted.</summary>
    private void Answer(Pending pending, KenoBetPlacement placement)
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

    private void Answer(PendingOrder pending, KenoTicketPlacement placement)
    {
        if (pending.Done.TrySetResult(placement))
        {
            _metrics.Ticket(placement.Tag);
        }
    }

    private void AnswerBusy(Item item)
    {
        switch (item)
        {
            case Pending pending:
                Answer(pending, KenoBetPlacement.Busy);
                break;
            case PendingOrder order:
                Answer(order, KenoTicketPlacement.Busy);
                break;
        }
    }

    /// <summary>What the queue carries, in the order it came.</summary>
    private abstract record Item(long RoundId);

    private sealed record PendingOrder(long RoundId, KenoTicketRequest Order, TaskCompletionSource<KenoTicketPlacement> Done) : Item(RoundId);

    /// <param name="Socket">The socket that sent it: its client numbers its requests (idx) on its own.</param>
    private sealed record Pending(long RoundId, Guid Socket, BetRequest Request, TaskCompletionSource<KenoBetPlacement> Placed) : Item(RoundId)
    {
        /// <summary>The same (player, idx) sent again while this one was waiting: answered with it. The writer's loop only.</summary>
        public List<Pending> Followers { get; } = [];
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A ticket order in Keno round {RoundId} got no answer ({Reason}); sending it again under the same request id")]
        public static partial void OrderResending(ILogger logger, long roundId, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "A ticket order in Keno round {RoundId} failed after a COMMIT without an answer: it may be bought, and is asked again until it is answered")]
        public static partial void OrderFailedMaybeBought(ILogger logger, Exception exception, long roundId);

        [LoggerMessage(Level = LogLevel.Error, Message = "A ticket order in Keno round {RoundId} failed with nothing applied; answered busy")]
        public static partial void OrderFailed(ILogger logger, Exception exception, long roundId);

        [LoggerMessage(Level = LogLevel.Error, Message = "A ticket order in Keno round {RoundId}: the writer stopped before its outcome was known ({Reason}); the database holds what it came to")]
        public static partial void OrderStoppedUnknown(ILogger logger, long roundId, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Keno bet batch {Key} of round {RoundId} ({Requests} requests) was not applied ({Reason}); sending it again while its round is open")]
        public static partial void ResendingUnapplied(ILogger logger, string key, long roundId, int requests, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Keno bet batch {Key} of round {RoundId} ({Requests} requests) may be applied — its outcome is not known ({Reason}); sending it again while its round is open, then reading its fate")]
        public static partial void ResendingMaybeApplied(ILogger logger, string key, long roundId, int requests, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "Keno bet batch {Key} of round {RoundId} ({Requests} requests) failed; its requests are answered busy")]
        public static partial void Failed(ILogger logger, Exception exception, string key, long roundId, int requests);

        [LoggerMessage(Level = LogLevel.Error, Message = "Keno bet batch {Key} of round {RoundId} ({Requests} requests) failed after a COMMIT without an answer: it may be applied, and is asked again until its fate is read")]
        public static partial void FailedMaybeApplied(ILogger logger, Exception exception, string key, long roundId, int requests);

        [LoggerMessage(Level = LogLevel.Error, Message = "Keno bet batch {Key} of round {RoundId} ({Requests} requests): the writer stopped before its outcome was known ({Reason}); its requests may be in the round, and are settled or refunded with it if they are")]
        public static partial void StoppedUnknown(ILogger logger, string key, long roundId, int requests, string reason);
    }
}
