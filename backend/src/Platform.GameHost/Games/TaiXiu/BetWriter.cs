using System.Globalization;
using System.Threading.Channels;
using Games.TaiXiu;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Persistence;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>What became of one bet: taken (its receipt), refused (why), or neither — the player is told the host is busy.</summary>
/// <param name="MayBeTaken">
/// Neither a receipt nor a refusal, and the bet MAY be in the round: the writer stopped while a COMMIT of its batch had
/// no answer. Never the same as <see cref="Busy"/>, which says the bet is not.
/// </param>
/// <param name="AfterItsRound">
/// Taken — and learnt only once the bet's round was no longer open: its batch's fate, read (review P5.6 round 3, M3-2).
/// Not a fresh acceptance: the frame of one (1000) names no session, and the client paints "bet placed" on whatever
/// round it shows by then. The bet's zone is shown the game as it stands instead (TaiXiuBetCommand).
/// </param>
internal readonly record struct BetPlacement(BetReceipt? Receipt, BetRefusal? Refusal, bool MayBeTaken = false, bool AfterItsRound = false)
{
    /// <summary>
    /// Not taken, for no reason the player can act on: the queue was full, the batch failed with nothing applied, the
    /// writer stopped before any attempt of the batch could have applied it, or the batch's fate was read once its round
    /// was no longer open and this bet is not in it.
    /// </summary>
    public static readonly BetPlacement Busy = new(null, null);

    /// <summary>
    /// Taken or not, nobody here knows: the writer stopped while a COMMIT of the bet's batch had no answer. The player
    /// would read the busy wording — an invitation to bet again on a bet that may be in the round — but reads nothing:
    /// the writer stops only when the host is disposed, after its sockets were closed. The bet, if it is in the round, is
    /// settled or refunded with it like any other. Counted apart from busy.
    /// </summary>
    public static readonly BetPlacement Unknown = new(null, null, MayBeTaken: true);
}

/// <summary>
/// Turns this host's bets into ledger batches (docs/THIET-KE-P5.md §4.5): ONE batch in flight at a time, and every bet that
/// arrives meanwhile goes into the next one — no fixed window: idle, a bet costs one transaction; busy, a transaction
/// carries up to <see cref="MaxBatch"/>. A round's escrow row is touched once per batch, not once per bet.
/// </summary>
/// <remarks>
/// <para>A batch that failed in a way that passes — the database could not be reached, a COMMIT has no answer — is sent
/// again, the SAME batch under the SAME key (CLAUDE.md rule 10); its bets never move to another batch. Meanwhile the
/// bets behind it wait (or find the queue full: busy).</para>
/// <para><b>Every resend ends with the round.</b> Before each one the round is asked
/// (<see cref="ITaiXiuRoundStore.ReadBetBatchFateAsync"/>): open, the batch goes again; no longer open, nothing can
/// apply it any more, so what the database holds of it is its fate — READ, which of its bets are in the round, never
/// guessed and never posted again (review P5.6 round 3, M3-3: whatever the batch — one that cannot have been applied
/// is found with none of its bets in the round, and they are answered busy from that one read). A fate that cannot be
/// read is asked again — one SELECT, at the same pauses — and never replaced by a guess: while it cannot be read the
/// writer stays behind that batch. The pause before a resend ends early, once, when the host's view shows the round no
/// longer open (<see cref="TaiXiuRoundView.LeftOpenAsync"/>): the fate is read when the round is SEEN to be sealed, not
/// up to twelve seconds after. A bet found taken that way is answered as that
/// (<see cref="BetPlacement.AfterItsRound"/>), not as a fresh acceptance.</para>
/// <para>What ELSE ends it depends on ONE fact — whether the ledger ever said the batch MAY BE APPLIED: a COMMIT of it
/// sent without an answer, or its key found applied (<see cref="LedgerOutcomeUnknownException.Cause"/>: anything but
/// "held by another attempt"):</para>
/// <list type="bullet">
/// <item>never: nothing of the batch can be applied (every other failure of the ledger "applied nothing", and this
///   writer alone sends the batch's key). A failure that will NOT pass ends it at once — its bets are answered busy,
///   which is true, and the next batch goes on: nothing here resends what can never pass.</item>
/// <item>once: the batch MAY BE APPLIED, and "busy" would invite the player to bet again on top of a bet that is in the
///   round. From then on only an ANSWER ends it — the ledger's to a resend, or the fate read: no failure does,
///   whatever the attempts in between fail with.</item>
/// </list>
/// <para>Every resend is counted, with the age of its batch (<see cref="TaiXiuMetrics.BatchResent"/>): a writer kept
/// behind one batch shows in the host's metrics line, not only in its log.</para>
/// <para>It keeps working while the host drains — the sockets still open bet until they close — and stops when the host is
/// disposed; bets still queued then are answered busy (their sockets are gone). It does NOT wait for the batch in flight:
/// that attempt is cancelled (never a COMMIT already sent). A batch that cannot be applied is answered busy; one that
/// may be is answered <see cref="BetPlacement.Unknown"/> — said and counted as that.</para>
/// <para>Its loop runs until then. Ended before — a fault no path of it expected — it fails the writer at once, and with
/// it the host (<see cref="BackgroundLoops"/>, as P4's loops): never a host whose bets wait in a queue nobody reads, with
/// nothing said.</para>
/// </remarks>
internal sealed partial class BetWriter : BackgroundService, IAsyncDisposable
{
    /// <summary>Bets waiting at most; one more is answered busy at once.</summary>
    public const int Capacity = 10_000;

    /// <summary>Bets in one ledger transaction at most.</summary>
    public const int MaxBatch = 256;

    /// <summary>Nominal pauses before resending a batch; the last repeats. Spread by the host's jitter.</summary>
    private static readonly TimeSpan[] Pauses =
        [TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8)];

    private readonly Func<BetBatch, CancellationToken, Task<BetBatchOutcome>> _post;
    private readonly Func<BetBatch, CancellationToken, Task<BetBatchOutcome?>> _fate;
    private readonly Func<long, CancellationToken, Task>? _leftOpen;
    private readonly RetryJitter _jitter;
    private readonly TimeProvider _time;
    private readonly TaiXiuMetrics _metrics;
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

    /// <summary>
    /// Told every bet taken WHILE ITS ROUND WAS OPEN — its round's id, the bet, its receipt — where its batch's outcome is
    /// handed out: before the bet's own answer, and whether or not anybody still waits for that answer (a socket that
    /// ended while the batch was in flight). In the host, the narrator
    /// (<see cref="TaiXiuNarrator.BetTaken(long, BetRequest, BetReceipt)"/>). Never a bet learnt after its round
    /// (<see cref="BetPlacement.AfterItsRound"/>): that round is sealed in the database, and what is read of it holds
    /// the bet with what its close made of it — a stake told then would have none of that. It runs on the writer's
    /// loop: quick, and never throwing.
    /// </summary>
    public Action<long, BetRequest, BetReceipt>? Taken { get; init; }

    public BetWriter(ITaiXiuRoundStore store, TaiXiuRoundView view, RetryJitter jitter, TimeProvider time, TaiXiuMetrics metrics, ILogger<BetWriter> logger)
        : this(
            (store ?? throw new ArgumentNullException(nameof(store))).PostBetBatchAsync,
            store.ReadBetBatchFateAsync,
            jitter,
            time,
            metrics,
            logger,
            (view ?? throw new ArgumentNullException(nameof(view))).LeftOpenAsync)
    {
    }

    /// <param name="post">Posts one batch — the store's in the host, the tests' own here.</param>
    /// <param name="fate">
    /// Reads what became of a batch once its round is no longer open; null while it is: asked before every resend. The
    /// store's, or the tests' own.
    /// </param>
    /// <param name="leftOpen">
    /// Completes once the host SEES the round of that id no longer open — its view of the round, read by read — and not
    /// before: what cuts a batch's pause short. Null where nothing watches the round (tests): a pause runs its length.
    /// </param>
    internal BetWriter(
        Func<BetBatch, CancellationToken, Task<BetBatchOutcome>> post,
        Func<BetBatch, CancellationToken, Task<BetBatchOutcome?>> fate,
        RetryJitter jitter,
        TimeProvider time,
        TaiXiuMetrics metrics,
        ILogger logger,
        Func<long, CancellationToken, Task>? leftOpen = null)
    {
        _post = post;
        _fate = fate;
        _leftOpen = leftOpen;
        _jitter = jitter;
        _time = time;
        _metrics = metrics;
        _logger = logger;
    }

    /// <summary>
    /// Queues a bet on <paramref name="roundId"/>; completes when its batch's fate is known. Never faults and never
    /// throws: a full queue answers <see cref="BetPlacement.Busy"/> at once.
    /// </summary>
    public Task<BetPlacement> PlaceAsync(long roundId, BetRequest bet)
    {
        var pending = new Pending(roundId, bet, new TaskCompletionSource<BetPlacement>(TaskCreationOptions.RunContinuationsAsynchronously), _time.GetTimestamp());
        if (_queue.Writer.TryWrite(pending))
        {
            return pending.Placed.Task;
        }

        _metrics.Bet(BetPlacement.Busy, TimeSpan.Zero);
        return Task.FromResult(BetPlacement.Busy);
    }

    /// <summary>Writing and supervised from HERE, before the host serves: since .NET 10 ExecuteAsync starts later, on the thread pool.</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var stop = _stop.Token;
        _loop = WriteAsync(stop);
        _supervised = BackgroundLoops.SuperviseAsync("Tài Xỉu's bet writer", stop, _loop);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Nothing: the writer serves the sockets through the drain, and ends with the host (<see cref="DisposeAsync"/>).</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Once: the container disposes the writer under both its registrations (the service and the hosted service), so a
    /// second call does nothing.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        // The stop first, then the queue: the loop takes a closed queue for the end only once the stop is set. Closed first,
        // the loop could wake on it before the stop was set, take that for a fault, and the host's disposal threw.
        await _stop.CancelAsync();
        _queue.Writer.TryComplete();
        if (_loop is { } loop)
        {
            // Only its end is waited for: a fault it ended with is its supervision's to tell the host (ExecuteAsync), not
            // the disposal's to throw.
            await loop.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        while (_queue.Reader.TryRead(out var left))
        {
            Answer(left, BetPlacement.Busy);
        }

        _stop.Dispose();
        Dispose();
    }

    /// <summary>What the host awaits, and stops on when it fails: the loop, supervised since <see cref="StartAsync"/>.</summary>
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => _supervised ?? Task.CompletedTask;

    private async Task WriteAsync(CancellationToken stop)
    {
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
                // Only bets of one round share a batch: the next round's first bet starts the next batch.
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
            // Disposed: the bets still waiting are answered busy.
            if (carried is not null)
            {
                Answer(carried, BetPlacement.Busy);
            }

            foreach (var pending in batch)
            {
                Answer(pending, BetPlacement.Busy);
            }
        }
    }

    private async Task PostAsync(List<Pending> batch, CancellationToken stop)
    {
        var started = _time.GetTimestamp();
        var number = Interlocked.Increment(ref _batches);
        var sent = new BetBatch(batch[0].RoundId, $"{_instance}:{number.ToString(CultureInfo.InvariantCulture)}", batch.Select(p => p.Bet).ToList());

        // Why the batch MAY BE APPLIED: the attempt whose COMMIT was sent and has no answer — or the one the ledger told
        // that the key IS applied (MayHaveApplied). Null while no attempt was told either — then nothing of the batch is
        // applied: every other failure of the ledger says that its own call applied nothing, and no other call exists
        // (the key is this writer's, one attempt after the other). Once set, only an answer takes it back: no failure does.
        string? mayBeApplied = null;

        // The host's view has shown the round no longer open: it says so once, and a pause after that runs its length.
        var seenLeft = false;
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                BetBatchOutcome? outcome = null;

                // The outcome is the batch's FATE, read once its round was no longer open — not the ledger's answer.
                var read = false;
                try
                {
                    // Before every RESEND the round is asked first, whatever the batch (null while it is open). Open,
                    // the batch goes again. No longer open, nothing can apply it any more: what the database holds of
                    // it is its fate — read, not posted.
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
                    // The SAME batch again, under the SAME key — never a new one. Unless the writer is stopping: then
                    // nothing is sent again, and the batch ends as what it is (below, or in the loop's own catch).
                    if (MayHaveApplied(ex))
                    {
                        mayBeApplied = DatabaseErrors.Describe(ex);
                    }

                    stop.ThrowIfCancellationRequested();
                    if (mayBeApplied is null)
                    {
                        Log.ResendingUnapplied(_logger, sent.Key, sent.RoundId, sent.Bets.Count, DatabaseErrors.Describe(ex));
                    }
                    else
                    {
                        Log.ResendingMaybeApplied(_logger, sent.Key, sent.RoundId, sent.Bets.Count, DatabaseErrors.Describe(ex));
                    }
                }
                catch (Exception ex) when (mayBeApplied is not null)
                {
                    // A failure that will not pass, on a batch an earlier attempt may have applied: it says nothing about
                    // that (ILedger: anything but an answer "says NOTHING about the key, which an earlier attempt may have
                    // applied"). Never "busy" on it. Asked again — until the round is no longer open and its fate is read.
                    stop.ThrowIfCancellationRequested();
                    Log.FailedMaybeApplied(_logger, ex, sent.Key, sent.RoundId, sent.Bets.Count);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
                {
                    // A bug, or a refusal that will not pass, on a batch nothing of which can be applied: this attempt
                    // applied nothing (the ledger rolled it back), no earlier one sent a COMMIT, and the batch ends here —
                    // its bets are answered busy, the next batch goes on.
                    Log.Failed(_logger, ex, sent.Key, sent.RoundId, sent.Bets.Count);
                    _metrics.Batch(batch.Count, _time.GetElapsedTime(started));
                    foreach (var pending in batch)
                    {
                        Answer(pending, BetPlacement.Busy);
                    }

                    return;
                }

                if (outcome is null)
                {
                    seenLeft = await PauseAsync(attempt, sent.RoundId, seenLeft, stop);
                    _metrics.BatchResent(_time.GetElapsedTime(started));
                    continue;
                }

                _metrics.Batch(batch.Count, _time.GetElapsedTime(started));
                foreach (var pending in batch)
                {
                    var id = pending.Bet.RequestId;
                    Answer(pending, outcome.Taken.TryGetValue(id, out var receipt)
                        ? new BetPlacement(receipt, null, AfterItsRound: read)
                        : outcome.Refused.TryGetValue(id, out var refusal) && refusal is { } why
                            ? new BetPlacement(null, why)
                            : BetPlacement.Busy);
                }

                return;
            }
        }
        catch (OperationCanceledException) when (mayBeApplied is not null && stop.IsCancellationRequested)
        {
            // The writer stops, and nothing says whether this batch was applied. Its bets are answered as that — never as
            // busy — before the loop ends on this same stop: what of them is in the round is settled or refunded with it.
            Log.StoppedUnknown(_logger, sent.Key, sent.RoundId, sent.Bets.Count, mayBeApplied);
            foreach (var pending in batch)
            {
                Answer(pending, BetPlacement.Unknown);
            }

            throw;
        }
    }

    /// <summary>The pause before attempt <paramref name="attempt"/> + 1 of a batch, spread by the host's jitter.</summary>
    private TimeSpan Pause(int attempt) => _jitter.Spread(Pauses[Math.Min(attempt, Pauses.Length - 1)]);

    /// <summary>
    /// The pause before a batch goes again — ended early, ONCE, when the host's view shows the batch's round no longer
    /// open: its fate can be read then, and its bets are not kept to the end of a pause (twelve seconds, at the
    /// longest) for an answer that is ready. Returns whether the round has been seen to leave "open"
    /// (<paramref name="seenLeft"/>, or seen in this pause): from then on the view has nothing more to tell, and a
    /// pause runs its length — a fate that cannot be read is asked again a pause later, never in a loop.
    /// </summary>
    private async Task<bool> PauseAsync(int attempt, long roundId, bool seenLeft, CancellationToken stop)
    {
        if (seenLeft || _leftOpen is null)
        {
            await Task.Delay(Pause(attempt), _time, stop);
            return seenLeft;
        }

        using var over = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var pause = Task.Delay(Pause(attempt), _time, over.Token);
        var left = _leftOpen(roundId, over.Token);
        try
        {
            if (await Task.WhenAny(pause, left) == left && left.IsCompletedSuccessfully)
            {
                return true;
            }

            // The pause is over — or the view could not tell (it ended, or failed): then the pause is what is waited for.
            await pause;
            return false;
        }
        finally
        {
            // Whichever of the two still waits ends here, and is seen to: neither is left to fault unobserved.
            await over.CancelAsync();
            await Task.WhenAll(pause, left).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>
    /// A failure that passes: the database could not be used just now and nothing was applied, or the outcome is not
    /// known. Both are answered by the same batch again; only the second can leave the batch applied
    /// (<see cref="MayHaveApplied"/>).
    /// </summary>
    private static bool Passes(Exception exception) =>
        exception is LedgerOutcomeUnknownException or LedgerUnavailableException || DatabaseErrors.IsTransient(exception);

    /// <summary>
    /// The ledger says the batch's key MAY be applied, or IS: this attempt's own COMMIT has no answer, or the key was
    /// found applied (by an attempt of this writer's — nobody else sends it — whatever that attempt was told). The one
    /// unknown outcome that says neither is a wait given up on an attempt that still HELD the key: that one says
    /// nothing new — the attempt it waited for is an earlier one of this writer's, counted when it failed.
    /// </summary>
    private static bool MayHaveApplied(Exception exception) =>
        exception is LedgerOutcomeUnknownException { Cause: not UnknownOutcomeCause.KeyHeldByAnotherAttempt };

    /// <summary>The bet's answer, once — counted with the time it waited.</summary>
    private void Answer(Pending pending, BetPlacement placement)
    {
        if (placement is { Receipt: { } receipt, AfterItsRound: false })
        {
            Taken?.Invoke(pending.RoundId, pending.Bet, receipt);
        }

        if (pending.Placed.TrySetResult(placement))
        {
            _metrics.Bet(placement, _time.GetElapsedTime(pending.QueuedAt));
        }
    }

    /// <param name="QueuedAt">When the bet was queued (a timestamp of the writer's clock).</param>
    private sealed record Pending(long RoundId, BetRequest Bet, TaskCompletionSource<BetPlacement> Placed, long QueuedAt);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Bet batch {Key} of round {RoundId} ({Bets} bets) was not applied ({Reason}); sending it again while its round is open — once it is not, its bets are answered busy")]
        public static partial void ResendingUnapplied(ILogger logger, string key, long roundId, int bets, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Bet batch {Key} of round {RoundId} ({Bets} bets) may be applied — its outcome is not known ({Reason}); sending it again while its round is open — once it is not, its fate is read")]
        public static partial void ResendingMaybeApplied(ILogger logger, string key, long roundId, int bets, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "Bet batch {Key} of round {RoundId} ({Bets} bets) failed; its bets are answered busy")]
        public static partial void Failed(ILogger logger, Exception exception, string key, long roundId, int bets);

        [LoggerMessage(Level = LogLevel.Error, Message = "Bet batch {Key} of round {RoundId} ({Bets} bets) failed after a COMMIT without an answer: it may be applied, and is sent again while its round is open; once it is not, its fate is read")]
        public static partial void FailedMaybeApplied(ILogger logger, Exception exception, string key, long roundId, int bets);

        [LoggerMessage(Level = LogLevel.Error, Message = "Bet batch {Key} of round {RoundId} ({Bets} bets): the writer stopped before its outcome was known (a COMMIT had no answer: {Reason}). Its bets may be in the round; they are answered as unknown, and settled or refunded with the round if they are")]
        public static partial void StoppedUnknown(ILogger logger, string key, long roundId, int bets, string reason);
    }
}
