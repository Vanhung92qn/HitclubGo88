using System.Collections.Concurrent;
using Games.TaiXiu;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Ledger;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// The bet writer (docs/THIET-KE-P5.md §4.5): one batch in flight, the bets arriving meanwhile together in the next; an
/// unknown outcome answered by the SAME batch under the SAME key; one round per batch; a full queue answered at once. The
/// ledger is replaced by a function the test holds, so every interleaving is set up, not hoped for.
/// </summary>
public sealed class BetWriterTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    /// <summary>Where the clock of a test that moves it starts.</summary>
    private static readonly DateTimeOffset Noon = new(2026, 10, 10, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Bets_that_arrive_while_a_batch_is_in_flight_go_together_in_the_next_one()
    {
        var ledger = new HeldLedger();
        await using var writer = await StartedAsync(ledger);
        var first = writer.PlaceAsync(1, Bet(1));
        await ledger.WaitForBatchesAsync(1);

        var queued = Enumerable.Range(2, 3).Select(i => writer.PlaceAsync(1, Bet(i))).ToList();
        ledger.Release();

        Assert.NotNull((await first.WaitAsync(Patience, Ct)).Receipt);
        Assert.All(await Task.WhenAll(queued).WaitAsync(Patience, Ct), placed => Assert.NotNull(placed.Receipt));
        Assert.Equal([1, 3], ledger.Batches.Select(b => b.Bets.Count));
    }

    [Fact]
    public async Task A_batch_whose_outcome_is_unknown_is_sent_again_under_the_same_key_with_the_same_bets()
    {
        var ledger = new HeldLedger { Failures = new Queue<Exception>([UnknownOutcome(), UnknownOutcome()]) };
        ledger.Release();
        await using var writer = await StartedAsync(ledger);

        var placed = await writer.PlaceAsync(1, Bet(1)).WaitAsync(Patience, Ct);

        Assert.NotNull(placed.Receipt);
        // Answered by the ledger, to a resend, while its round was open: an acceptance like any other.
        Assert.False(placed.AfterItsRound);
        Assert.Equal(3, ledger.Batches.Count);
        Assert.Single(ledger.Batches.Select(b => b.Key).Distinct());
        Assert.All(ledger.Batches, b => Assert.Same(ledger.Batches[0].Bets, b.Bets));
    }

    [Fact]
    public async Task Bets_of_two_rounds_never_share_a_batch()
    {
        var ledger = new HeldLedger();
        await using var writer = await StartedAsync(ledger);
        var inFlight = writer.PlaceAsync(1, Bet(1));
        await ledger.WaitForBatchesAsync(1);

        var queued = new[] { writer.PlaceAsync(1, Bet(2)), writer.PlaceAsync(2, Bet(3)), writer.PlaceAsync(2, Bet(4)), writer.PlaceAsync(1, Bet(5)) };
        ledger.Release();
        await Task.WhenAll(queued.Append(inFlight)).WaitAsync(Patience, Ct);

        Assert.Equal([(1L, 1), (1L, 1), (2L, 2), (1L, 1)], ledger.Batches.Select(b => (b.RoundId, b.Bets.Count)));
        Assert.Equal(4, ledger.Batches.Select(b => b.Key).Distinct().Count());
    }

    [Fact]
    public async Task At_most_a_batch_of_bets_goes_in_one_transaction()
    {
        var ledger = new HeldLedger();
        await using var writer = await StartedAsync(ledger);
        var inFlight = writer.PlaceAsync(1, Bet(0));
        await ledger.WaitForBatchesAsync(1);

        var queued = Enumerable.Range(1, BetWriter.MaxBatch + 44).Select(i => writer.PlaceAsync(1, Bet(i))).ToList();
        ledger.Release();
        await Task.WhenAll(queued.Append(inFlight)).WaitAsync(Patience, Ct);

        Assert.Equal([1, BetWriter.MaxBatch, 44], ledger.Batches.Select(b => b.Bets.Count));
    }

    [Fact]
    public async Task A_full_queue_answers_busy_at_once_and_the_queued_bets_are_answered_busy_when_the_writer_ends()
    {
        // Not started: nothing leaves the queue.
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        var writer = new BetWriter(new HeldLedger().PostAsync, RoundIsOpen, RetryJitter.None, TimeProvider.System, metrics, NullLogger.Instance);
        var queued = Enumerable.Range(0, BetWriter.Capacity).Select(i => writer.PlaceAsync(1, Bet(i))).ToList();

        var overflow = writer.PlaceAsync(1, Bet(-1));

        Assert.True(overflow.IsCompleted);
        Assert.Equal(BetPlacement.Busy, await overflow);
        Assert.Equal(1, recorder.Sum("taixiu.bets", "busy"));
        Assert.DoesNotContain(queued, task => task.IsCompleted);
        await writer.DisposeAsync();
        Assert.All(await Task.WhenAll(queued).WaitAsync(Patience, Ct), placed => Assert.Equal(BetPlacement.Busy, placed));
        Assert.Equal(BetWriter.Capacity + 1, recorder.Sum("taixiu.bets", "busy"));
    }

    [Fact]
    public async Task A_batch_that_fails_answers_its_bets_busy_and_the_next_batch_goes_on()
    {
        var ledger = new HeldLedger { Failures = new Queue<Exception>([new InvalidOperationException("a bug")]) };
        ledger.Release();
        await using var writer = await StartedAsync(ledger);

        var failed = await writer.PlaceAsync(1, Bet(1)).WaitAsync(Patience, Ct);
        var next = await writer.PlaceAsync(1, Bet(2)).WaitAsync(Patience, Ct);

        Assert.Equal(BetPlacement.Busy, failed);
        Assert.NotNull(next.Receipt);
        Assert.Equal(2, ledger.Batches.Count);
        Assert.NotEqual(ledger.Batches[0].Key, ledger.Batches[1].Key);
    }

    /// <summary>
    /// Review P5.6 round 1, M-4. The first attempt COMMITTED and its answer was lost; the second fails in a way that says
    /// nothing about the key (ILedger: "anything else ... says NOTHING about the key, which an earlier attempt may have
    /// applied"). "Busy" tells the player the bet was not taken — it was, and betting again doubles the stake. The
    /// batch is sent again instead, same key and same bets, until an attempt answers: taken, once.
    /// </summary>
    [Fact]
    public async Task A_batch_that_may_be_applied_is_never_answered_busy_by_a_later_failure_but_sent_again_until_it_is_known()
    {
        var ledger = new HeldLedger
        {
            Failures = new Queue<Exception>([UnknownOutcome(), new InvalidOperationException("a failure that says nothing about the key")]),
        };
        ledger.Release();
        await using var writer = await StartedAsync(ledger);

        var placed = await writer.PlaceAsync(1, Bet(1)).WaitAsync(Patience, Ct);

        Assert.NotEqual(BetPlacement.Busy, placed);
        Assert.NotNull(placed.Receipt);
        Assert.Equal(3, ledger.Batches.Count);
        Assert.Single(ledger.Batches.Select(b => b.Key).Distinct());
        Assert.All(ledger.Batches, b => Assert.Same(ledger.Batches[0].Bets, b.Bets));
        // In the round once: by the attempt whose answer was lost.
        Assert.Equal([ledger.Batches[0].Key], ledger.Applied);
    }

    /// <summary>
    /// The writer stops (the host is disposed) while a batch waits to be sent again after a COMMIT without an answer. Its
    /// bets may be in the round: they are answered — the player's wording is still the busy one, the socket is gone — but
    /// never COUNTED as busy nor logged as failed with nothing applied: under a tag and a line of their own.
    /// </summary>
    [Fact]
    public async Task A_writer_that_stops_while_a_batch_may_be_applied_answers_its_bets_as_unknown_never_as_busy()
    {
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        var log = new Lines();
        var ledger = new HeldLedger { Failures = new Queue<Exception>([UnknownOutcome()]) };
        ledger.Release();
        // A clock that never moves: the pause before the second attempt does not end, whatever the machine is doing.
        var clock = new StagedClock(Noon);
        var writer = new BetWriter(ledger.PostAsync, ledger.FateAsync, RetryJitter.None, clock, metrics, log);
        await writer.StartAsync(Ct);
        var bet = writer.PlaceAsync(1, Bet(1));
        await clock.AsleepAsync(1);

        // In the pause before the second attempt.
        await writer.DisposeAsync();

        var placed = await bet.WaitAsync(Patience, Ct);
        Assert.Equal(BetPlacement.Unknown, placed);
        Assert.Null(placed.Receipt);
        Assert.Null(placed.Refusal);
        Assert.NotEqual(BetPlacement.Busy, placed);
        Assert.Equal(0, recorder.Sum("taixiu.bets", "busy"));
        Assert.Equal(1, recorder.Sum("taixiu.bets", "unknown"));
        Assert.Single(log.Written, l => l.Level == LogLevel.Error && l.Message.Contains("stopped before its outcome was known", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Written, l => l.Message.Contains("answered busy", StringComparison.Ordinal));
        Assert.Single(ledger.Batches);
    }

    /// <summary>
    /// Review P5.6 round 1, D-8: the COMMIT of the batch in flight fails as the writer stops — no answer. That was logged
    /// as "failed; its bets are answered busy" under a comment saying nothing was applied. It is the same unknown: said
    /// and counted as that, and nothing claims it is sent again.
    /// </summary>
    [Fact]
    public async Task A_batch_whose_commit_has_no_answer_as_the_writer_stops_is_answered_as_unknown_not_as_failed()
    {
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        var log = new Lines();
        var inFlight = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writer = new BetWriter(
            (_, stop) =>
            {
                // On its way when the writer stops: the stop ends the wait for its answer, not the COMMIT.
                var answer = new TaskCompletionSource<BetBatchOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
                stop.Register(() => answer.TrySetException(UnknownOutcome()));
                inFlight.TrySetResult();
                return answer.Task;
            },
            RoundIsOpen,
            RetryJitter.None,
            TimeProvider.System,
            metrics,
            log);
        await writer.StartAsync(Ct);
        var bet = writer.PlaceAsync(1, Bet(1));
        await inFlight.Task.WaitAsync(Patience, Ct);

        await writer.DisposeAsync();

        var placed = await bet.WaitAsync(Patience, Ct);
        Assert.Equal(BetPlacement.Unknown, placed);
        Assert.Null(placed.Receipt);
        Assert.Null(placed.Refusal);
        Assert.Equal(0, recorder.Sum("taixiu.bets", "busy"));
        Assert.Equal(1, recorder.Sum("taixiu.bets", "unknown"));
        Assert.Single(log.Written, l => l.Level == LogLevel.Error && l.Message.Contains("stopped before its outcome was known", StringComparison.Ordinal));
        Assert.DoesNotContain(
            log.Written,
            l => l.Message.Contains("answered busy", StringComparison.Ordinal) || l.Message.Contains("sending it again", StringComparison.Ordinal));
    }

    /// <summary>
    /// Both at once: an attempt without a known outcome, then one that fails another way AS the writer stops (a pool
    /// already disposed, say). Still unknown — one line says so, and none claims the batch is sent again.
    /// </summary>
    [Fact]
    public async Task A_batch_that_may_be_applied_and_fails_another_way_as_the_writer_stops_is_answered_as_unknown()
    {
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        var log = new Lines();
        var attempts = 0;
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writer = new BetWriter(
            (_, stop) =>
            {
                if (Interlocked.Increment(ref attempts) == 1)
                {
                    throw UnknownOutcome();
                }

                var answer = new TaskCompletionSource<BetBatchOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
                stop.Register(() => answer.TrySetException(new ObjectDisposedException("the pool")));
                second.TrySetResult();
                return answer.Task;
            },
            RoundIsOpen,
            RetryJitter.None,
            TimeProvider.System,
            metrics,
            log);
        await writer.StartAsync(Ct);
        var bet = writer.PlaceAsync(1, Bet(1));
        await second.Task.WaitAsync(Patience, Ct);

        await writer.DisposeAsync();

        var placed = await bet.WaitAsync(Patience, Ct);
        Assert.Equal(BetPlacement.Unknown, placed);
        Assert.Null(placed.Receipt);
        Assert.Null(placed.Refusal);
        Assert.Equal(0, recorder.Sum("taixiu.bets", "busy"));
        Assert.Equal(1, recorder.Sum("taixiu.bets", "unknown"));
        Assert.Single(log.Written, l => l.Level == LogLevel.Error && l.Message.Contains("stopped before its outcome was known", StringComparison.Ordinal));
        Assert.DoesNotContain(
            log.Written,
            l => l.Message.Contains("answered busy", StringComparison.Ordinal) || l.Message.Contains("is sent again", StringComparison.Ordinal));
    }

    /// <summary>
    /// The other side of the line: a batch whose FIRST attempt is cancelled by the writer stopping had no attempt that
    /// could have applied it (the stop never cancels a COMMIT once sent). Nothing of it is in the round: busy, as before.
    /// </summary>
    [Fact]
    public async Task A_batch_cancelled_in_its_first_attempt_by_the_writer_stopping_is_answered_busy()
    {
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        var log = new Lines();
        var ledger = new HeldLedger();
        var writer = new BetWriter(ledger.PostAsync, ledger.FateAsync, RetryJitter.None, TimeProvider.System, metrics, log);
        await writer.StartAsync(Ct);
        var bet = writer.PlaceAsync(1, Bet(1));
        await ledger.WaitForBatchesAsync(1);

        await writer.DisposeAsync();

        Assert.Equal(BetPlacement.Busy, await bet.WaitAsync(Patience, Ct));
        Assert.Equal(1, recorder.Sum("taixiu.bets", "busy"));
        Assert.Equal(0, recorder.Sum("taixiu.bets", "unknown"));
        Assert.Empty(log.Written);
        Assert.Empty(ledger.Applied);
    }

    // ---- Only a COMMIT without an answer makes a batch "may be applied" (review P5.6 round 2, M2-1) ----

    /// <summary>
    /// Review P5.6 round 2, M2-1 (its proof). The first attempt fails in a way that passes and applied NOTHING — the
    /// ledger says so: the database could not be used — and the second in a way that never passes. Nothing of the batch
    /// can be in the round: its bets are answered busy, which is true, and the bet behind it goes in its own batch. The
    /// writer used to take the first failure for "may be applied" and send the batch again for as long as the process
    /// lived, every later bet of the host waiting behind it.
    /// </summary>
    [Fact]
    public async Task A_batch_nothing_of_which_can_be_applied_ends_on_a_failure_that_will_not_pass_and_the_bets_behind_it_go_on()
    {
        var clock = new StagedClock(Noon);
        var log = new TimedLog(clock);
        var ledger = new HeldLedger
        {
            Failing = (batch, attempt) =>
                batch.Bets[0].PlayerId != 1 ? null : attempt == 1 ? NothingApplied() : new InvalidOperationException("a failure that never passes"),
        };
        ledger.Release();
        await using var writer = await StartedAsync(ledger, clock, log: log);
        var first = writer.PlaceAsync(1, Bet(1));
        // In the pause after its first attempt: the second bet waits behind it.
        await clock.AsleepAsync(1);
        var second = writer.PlaceAsync(1, Bet(2));

        clock.Advance(TimeSpan.FromSeconds(0.5));

        Assert.Equal(BetPlacement.Busy, await first.WaitAsync(Patience, Ct));
        Assert.NotNull((await second.WaitAsync(Patience, Ct)).Receipt);
        var keys = ledger.Batches.Select(b => b.Key).ToList();
        Assert.Equal(3, keys.Count);
        Assert.Equal(keys[0], keys[1]);
        Assert.NotEqual(keys[0], keys[2]);
        Assert.Equal([keys[2]], ledger.Applied);
        // Before its one resend the round was asked, and was open (M3-3: asked before EVERY resend, whatever the batch).
        Assert.Equal([false], ledger.Fates);
        var error = Assert.Single(log.Lines, l => l.Level == LogLevel.Error);
        Assert.Contains("failed; its bets are answered busy", error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Review P5.6 round 3, M3-3. A batch nothing of which can be applied — every attempt ends "the database could not
    /// be used, nothing was applied" (an account of one of its bets locked by a session outside the runtime role's
    /// timeouts, say) — is sent again while its round is open: the round is asked before each resend. Once the round is
    /// over nothing can apply the batch: ONE read says so, its bets are answered busy, and the bets behind it go on. It
    /// used to be posted for ever — a round's end was looked for only on a batch that might be applied — with every
    /// bet of the host waiting behind it, round after round. And its Warning says which case this is: not applied —
    /// not "no known outcome".
    /// </summary>
    [Fact]
    public async Task A_batch_that_cannot_be_applied_is_sent_again_while_its_round_is_open_and_ends_busy_once_it_is_not()
    {
        var clock = new StagedClock(Noon);
        var log = new TimedLog(clock);
        var ledger = new HeldLedger { Failing = (batch, _) => batch.Bets[0].PlayerId == 1 ? NothingApplied() : null };
        ledger.Release();
        await using var writer = await StartedAsync(ledger, clock, log: log);
        var first = writer.PlaceAsync(1, Bet(1));
        await clock.AsleepAsync(1);
        // The next round's first bet, behind it.
        var behind = writer.PlaceAsync(2, Bet(2));

        // The round is open: asked before each resend, and the batch sent again.
        clock.Advance(TimeSpan.FromSeconds(0.5));
        await clock.AsleepAsync(1);
        clock.Advance(TimeSpan.FromSeconds(1));
        await clock.AsleepAsync(1);
        Assert.False(first.IsCompleted);
        Assert.Equal([false, false], ledger.Fates);
        Assert.Equal(3, ledger.Batches.Count);

        ledger.RoundOpen = false;
        clock.Advance(TimeSpan.FromSeconds(2));

        Assert.Equal(BetPlacement.Busy, await first.WaitAsync(Patience, Ct));
        Assert.NotNull((await behind.WaitAsync(Patience, Ct)).Receipt);
        // Read once the round was over, and not posted again: three sends of it, all while the round was open.
        Assert.Equal([false, false, true], ledger.Fates);
        Assert.Equal(3, ledger.Batches.Count(b => b.Key == ledger.Batches[0].Key));
        Assert.Equal([ledger.Batches[^1].Key], ledger.Applied);
        Assert.Equal(3, log.Lines.Count(l => l.Level == LogLevel.Warning && l.Message.Contains("was not applied", StringComparison.Ordinal)));
        Assert.DoesNotContain(log.Lines, l => l.Message.Contains("may be applied", StringComparison.Ordinal) || l.Level == LogLevel.Error);
    }

    /// <summary>
    /// A batch whose COMMIT had no answer is sent again while its round is open, whatever the attempts in between fail
    /// with — here with a failure that never passes. Once the round is no longer open nothing can apply the batch any
    /// more: its fate is READ, and each bet answered as what the round holds — taken, when that first COMMIT went through;
    /// not taken, when it did not. Nothing is posted after the round ended, and nothing loops past it.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_batch_that_may_be_applied_is_sent_again_while_its_round_is_open_and_its_fate_read_once_it_is_not(bool applied)
    {
        var clock = new StagedClock(Noon);
        var log = new TimedLog(clock);
        var ledger = new HeldLedger
        {
            UnknownApplies = applied,
            Failing = (_, attempt) => attempt == 1 ? UnknownOutcome() : new InvalidOperationException("a failure that never passes"),
        };
        ledger.Release();
        await using var writer = await StartedAsync(ledger, clock, log: log);
        var bet = writer.PlaceAsync(1, Bet(1));

        // The round is open: asked, and the batch sent again, twice — each time it fails, which says nothing about the first.
        await clock.AsleepAsync(1);
        clock.Advance(TimeSpan.FromSeconds(0.5));
        await clock.AsleepAsync(1);
        clock.Advance(TimeSpan.FromSeconds(1));
        await clock.AsleepAsync(1);
        Assert.False(bet.IsCompleted);
        Assert.Equal(3, ledger.Batches.Count);
        Assert.Equal([false, false], ledger.Fates);

        ledger.RoundOpen = false;
        clock.Advance(TimeSpan.FromSeconds(2));

        var placed = await bet.WaitAsync(Patience, Ct);
        if (applied)
        {
            Assert.NotNull(placed.Receipt);
            // Taken — and said to have been learnt once its round was over: not a fresh acceptance (M3-2).
            Assert.True(placed.AfterItsRound);
        }
        else
        {
            // Not taken — read, not guessed.
            Assert.Equal(BetPlacement.Busy, placed);
        }

        // Read, never posted again: three sends, all while the round was open, under one key.
        Assert.Equal([false, false, true], ledger.Fates);
        Assert.Equal(3, ledger.Batches.Count);
        Assert.Single(ledger.Batches.Select(b => b.Key).Distinct());
        Assert.Equal(applied ? [ledger.Batches[0].Key] : [], ledger.Applied);
        Assert.Equal(2, log.Lines.Count(l => l.Level == LogLevel.Error && l.Message.Contains("it may be applied", StringComparison.Ordinal)));
        Assert.DoesNotContain(log.Lines, l => l.Message.Contains("answered busy", StringComparison.Ordinal));
        // The Warning of the attempt whose COMMIT had no answer says which case it is (M3-3): it MAY be applied.
        var warned = Assert.Single(log.Lines, l => l.Level == LogLevel.Warning);
        Assert.Contains("may be applied", warned.Message, StringComparison.Ordinal);
        Assert.Contains("its fate is read", warned.Message, StringComparison.Ordinal);
    }

    // ---- The fate is asked when the round is SEEN to leave "open", not at the end of a pause (review P5.6 round 3, M3-2) ----

    /// <summary>
    /// A batch waits to go again — a pause of up to twelve seconds, at its longest — when the host's view of the round
    /// shows it no longer open. Nothing can apply the batch any more, and its fate can be read NOW: the pause ends there.
    /// The clock of this test never moves: what answers the bet is the round being seen to close, not a pause running
    /// out. It used to wait out the pause: a bet answered up to twelve seconds after its round closed — past the dice,
    /// past its own payment, and (a read failed once) inside the next round.
    /// </summary>
    [Fact]
    public async Task The_fate_of_a_batch_is_read_when_its_round_is_seen_to_leave_open_not_at_the_end_of_a_pause()
    {
        var clock = new StagedClock(Noon);
        var ledger = new HeldLedger { Failures = new Queue<Exception>([UnknownOutcome()]) };
        ledger.Release();
        var left = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var asked = new ConcurrentQueue<long>();
        await using var writer = new BetWriter(
            ledger.PostAsync,
            ledger.FateAsync,
            RetryJitter.None,
            clock,
            TaiXiuMetrics.Unread,
            NullLogger.Instance,
            (roundId, stop) =>
            {
                asked.Enqueue(roundId);
                return left.Task.WaitAsync(stop);
            });
        await writer.StartAsync(Ct);
        var bet = writer.PlaceAsync(7, Bet(1));
        await clock.AsleepAsync(1);
        Assert.False(bet.IsCompleted);

        ledger.RoundOpen = false;
        left.SetResult();

        var placed = await bet.WaitAsync(Patience, Ct);
        Assert.NotNull(placed.Receipt);
        Assert.True(placed.AfterItsRound);
        Assert.Equal(Noon, clock.GetUtcNow());
        Assert.Equal([7L], asked);
        Assert.Equal([true], ledger.Fates);
        Assert.Single(ledger.Batches);
    }

    /// <summary>
    /// The round was seen to leave "open", and the fate read that follows FAILS. The view has nothing more to tell: from
    /// there the batch is asked again at its pauses, on the clock — one read a pause, never a loop of reads against a
    /// database that is away.
    /// </summary>
    [Fact]
    public async Task A_fate_that_cannot_be_read_once_the_round_was_seen_to_leave_open_is_asked_again_at_the_pauses()
    {
        var clock = new StagedClock(Noon);
        var ledger = new HeldLedger
        {
            Failures = new Queue<Exception>([UnknownOutcome()]),
            FateFailures = new Queue<Exception>([new TimeoutException("the database is away"), new TimeoutException("the database is away")]),
            RoundOpen = false,
        };
        ledger.Release();
        var asked = 0;
        await using var writer = new BetWriter(
            ledger.PostAsync,
            ledger.FateAsync,
            RetryJitter.None,
            clock,
            TaiXiuMetrics.Unread,
            NullLogger.Instance,
            (_, _) =>
            {
                // Already seen: the round was over before the first pause began.
                Interlocked.Increment(ref asked);
                return Task.CompletedTask;
            });
        await writer.StartAsync(Ct);
        var bet = writer.PlaceAsync(7, Bet(1));

        // The first pause is cut short, the fate read fails — and the second pause runs its length (a second) on the clock.
        // "A loop asleep" is not what to wait for: the FIRST pause sleeps too, for the moment before the writer asks the
        // view and cuts it — and the read that fails was then still to come, or under way. Waited for that way, this
        // test read the queue of failures while the writer took one from it (red four times in five when run alone).
        await StagedClock.InRealTimeAsync(
            () => (clock.Woken >= 1 && clock.Asleep == 1) || bet.IsCompleted,
            () => $"The first pause was never cut short and followed by a second ({clock.Woken} sleep(s) over, {clock.Asleep} asleep).");
        Assert.False(bet.IsCompleted);
        Assert.Single(ledger.FateFailures);
        clock.Advance(TimeSpan.FromSeconds(1));
        await clock.AsleepAsync(1, () => bet.IsCompleted);
        Assert.False(bet.IsCompleted);
        Assert.Empty(ledger.FateFailures);
        clock.Advance(TimeSpan.FromSeconds(2));

        Assert.NotNull((await bet.WaitAsync(Patience, Ct)).Receipt);
        // Asked of the view once: what it said stays said.
        Assert.Equal(1, Volatile.Read(ref asked));
        Assert.Single(ledger.Batches);
    }

    /// <summary>
    /// A view that cannot tell — its wait fails, here at once — cuts no pause short: failing to see is not seeing. The
    /// pause runs its length on the clock, and the batch goes again after it.
    /// </summary>
    [Fact]
    public async Task A_view_that_cannot_tell_whether_the_round_left_open_cuts_no_pause_short()
    {
        var clock = new StagedClock(Noon);
        var ledger = new HeldLedger { Failures = new Queue<Exception>([UnknownOutcome()]) };
        ledger.Release();
        await using var writer = new BetWriter(
            ledger.PostAsync, ledger.FateAsync, RetryJitter.None, clock, TaiXiuMetrics.Unread, NullLogger.Instance,
            (_, _) => Task.FromException(new InvalidOperationException("the view has ended")));
        await writer.StartAsync(Ct);
        var bet = writer.PlaceAsync(7, Bet(1));

        await clock.AsleepAsync(1, () => bet.IsCompleted);
        Assert.False(bet.IsCompleted);
        Assert.Empty(ledger.Fates);
        Assert.Single(ledger.Batches);
        clock.Advance(TimeSpan.FromSeconds(0.5));

        Assert.NotNull((await bet.WaitAsync(Patience, Ct)).Receipt);
        Assert.Equal([false], ledger.Fates);
    }

    /// <summary>A writer that stops while it waits for the round to be seen to leave "open" ends like one that stops in a pause.</summary>
    [Fact]
    public async Task A_writer_that_stops_while_it_watches_for_its_round_to_leave_open_answers_as_unknown_and_ends()
    {
        var clock = new StagedClock(Noon);
        var ledger = new HeldLedger { Failures = new Queue<Exception>([UnknownOutcome()]) };
        ledger.Release();
        var writer = new BetWriter(
            ledger.PostAsync, ledger.FateAsync, RetryJitter.None, clock, TaiXiuMetrics.Unread, NullLogger.Instance,
            (_, stop) => Task.Delay(Timeout.InfiniteTimeSpan, stop));
        await writer.StartAsync(Ct);
        var bet = writer.PlaceAsync(7, Bet(1));
        await clock.AsleepAsync(1);

        await writer.DisposeAsync().AsTask().WaitAsync(Patience, Ct);

        Assert.Equal(BetPlacement.Unknown, await bet.WaitAsync(Patience, Ct));
    }

    /// <summary>
    /// The fate itself cannot be read — the database is away, then the read fails some other way. It is asked again, never
    /// guessed, and the batch is not posted meanwhile: the round is over, and a post could only fail or take nothing.
    /// </summary>
    [Fact]
    public async Task A_fate_that_cannot_be_read_is_asked_again_and_the_batch_is_not_posted_meanwhile()
    {
        var clock = new StagedClock(Noon);
        var ledger = new HeldLedger
        {
            Failures = new Queue<Exception>([UnknownOutcome()]),
            FateFailures = new Queue<Exception>([new TimeoutException("the database is away"), new InvalidOperationException("a failure that says nothing")]),
            RoundOpen = false,
        };
        ledger.Release();
        await using var writer = await StartedAsync(ledger, clock);
        var bet = writer.PlaceAsync(1, Bet(1));

        foreach (var pause in new[] { 0.5, 1, 2 })
        {
            await clock.AsleepAsync(1);
            Assert.False(bet.IsCompleted);
            clock.Advance(TimeSpan.FromSeconds(pause));
        }

        Assert.NotNull((await bet.WaitAsync(Patience, Ct)).Receipt);
        Assert.Single(ledger.Batches);
        Assert.Equal([true], ledger.Fates);
    }

    /// <summary>
    /// An ordinary stop is no alarm (M2-1, its second effect). The writer stops while a batch waits to be sent again after
    /// a failure that applied nothing: nothing of it is in the round — busy, counted as busy, and no line says "may be in
    /// the round". It used to be answered as unknown, under an Error.
    /// </summary>
    [Fact]
    public async Task A_writer_that_stops_while_a_batch_nothing_of_which_can_be_applied_waits_to_go_again_answers_busy_with_no_alarm()
    {
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        var clock = new StagedClock(Noon);
        var log = new TimedLog(clock);
        var ledger = new HeldLedger { Failures = new Queue<Exception>([NothingApplied()]) };
        ledger.Release();
        var writer = new BetWriter(ledger.PostAsync, ledger.FateAsync, RetryJitter.None, clock, metrics, log);
        await writer.StartAsync(Ct);
        var bet = writer.PlaceAsync(1, Bet(1));
        await clock.AsleepAsync(1);

        await writer.DisposeAsync();

        Assert.Equal(BetPlacement.Busy, await bet.WaitAsync(Patience, Ct));
        Assert.Equal(1, recorder.Sum("taixiu.bets", "busy"));
        Assert.Equal(0, recorder.Sum("taixiu.bets", "unknown"));
        Assert.DoesNotContain(log.Lines, l => l.Level == LogLevel.Error);
        Assert.Single(ledger.Batches);
        Assert.Empty(ledger.Applied);
    }

    /// <summary>
    /// The same for a FIRST attempt the stop ends while it claims its key: the ledger reports that cancellation as an
    /// outcome not known (another attempt might hold the key) and says this call sent no COMMIT. No other attempt of this
    /// batch exists: nothing of it can be in the round. Busy, and no alarm.
    /// </summary>
    [Fact]
    public async Task A_batch_whose_first_attempt_gave_up_claiming_its_key_as_the_writer_stops_is_answered_busy_with_no_alarm()
    {
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        var log = new Lines();
        var inFlight = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writer = new BetWriter(
            (_, stop) =>
            {
                // As PostgresLedger does at its first statement: the caller's cancellation, told as "outcome unknown".
                var answer = new TaskCompletionSource<BetBatchOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
                stop.Register(() => answer.TrySetException(
                    new LedgerOutcomeUnknownException(IdempotencyKey.From("tx:bet:claim"), new OperationCanceledException(stop), UnknownOutcomeCause.KeyHeldByAnotherAttempt)));
                inFlight.TrySetResult();
                return answer.Task;
            },
            RoundIsOpen,
            RetryJitter.None,
            TimeProvider.System,
            metrics,
            log);
        await writer.StartAsync(Ct);
        var bet = writer.PlaceAsync(1, Bet(1));
        await inFlight.Task.WaitAsync(Patience, Ct);

        await writer.DisposeAsync();

        Assert.Equal(BetPlacement.Busy, await bet.WaitAsync(Patience, Ct));
        Assert.Equal(1, recorder.Sum("taixiu.bets", "busy"));
        Assert.Equal(0, recorder.Sum("taixiu.bets", "unknown"));
        Assert.Empty(log.Written);
    }

    /// <summary>
    /// An attempt that gave up claiming its key says nothing by itself — but it does not take back what an EARLIER attempt
    /// left: a COMMIT without an answer first, then a claim given up as the writer stops. Still "may be applied".
    /// </summary>
    [Fact]
    public async Task A_claim_given_up_after_a_commit_without_an_answer_leaves_the_batch_one_that_may_be_applied()
    {
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        var clock = new StagedClock(Noon);
        var attempts = 0;
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writer = new BetWriter(
            (_, stop) =>
            {
                if (Interlocked.Increment(ref attempts) == 1)
                {
                    throw UnknownOutcome();
                }

                var answer = new TaskCompletionSource<BetBatchOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
                stop.Register(() => answer.TrySetException(
                    new LedgerOutcomeUnknownException(IdempotencyKey.From("tx:bet:claim"), new OperationCanceledException(stop), UnknownOutcomeCause.KeyHeldByAnotherAttempt)));
                second.TrySetResult();
                return answer.Task;
            },
            RoundIsOpen,
            RetryJitter.None,
            clock,
            metrics,
            NullLogger.Instance);
        await writer.StartAsync(Ct);
        var bet = writer.PlaceAsync(1, Bet(1));
        await clock.AsleepAsync(1);
        clock.Advance(TimeSpan.FromSeconds(0.5));
        await second.Task.WaitAsync(Patience, Ct);

        await writer.DisposeAsync();

        Assert.Equal(BetPlacement.Unknown, await bet.WaitAsync(Patience, Ct));
        Assert.Equal(0, recorder.Sum("taixiu.bets", "busy"));
        Assert.Equal(1, recorder.Sum("taixiu.bets", "unknown"));
    }

    /// <summary>
    /// Review P5.6 round 3, M3-4. The ledger tells an attempt that the batch's key IS applied — by another attempt —
    /// and that it could not read what was applied. By the writer's own premise that is never the first thing it hears
    /// of a batch; if it ever is, the writer does not take it for "nothing of the batch is applied", as it took the
    /// flag this used to come with: the batch may be applied from there on — and a writer that stops answers its bets
    /// as unknown, never as busy.
    /// </summary>
    [Fact]
    public async Task A_batch_whose_key_the_ledger_found_applied_may_be_applied_and_is_never_answered_busy()
    {
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        var clock = new StagedClock(Noon);
        var writer = new BetWriter(
            (_, _) => throw new LedgerOutcomeUnknownException(
                IdempotencyKey.From("tx:bet:applied"), new OperationCanceledException(), UnknownOutcomeCause.KeyAppliedByAnotherAttempt),
            RoundIsOpen,
            RetryJitter.None,
            clock,
            metrics,
            NullLogger.Instance);
        await writer.StartAsync(Ct);
        var bet = writer.PlaceAsync(1, Bet(1));
        await clock.AsleepAsync(1);

        await writer.DisposeAsync();

        Assert.Equal(BetPlacement.Unknown, await bet.WaitAsync(Patience, Ct));
        Assert.Equal(0, recorder.Sum("taixiu.bets", "busy"));
        Assert.Equal(1, recorder.Sum("taixiu.bets", "unknown"));
    }

    /// <summary>
    /// What makes a writer kept behind one batch visible in the host's metrics line: every resend counted, each with the
    /// age of its batch — here the pauses of 0.5, 1 and 2 s, on a clock the test moves.
    /// </summary>
    [Fact]
    public async Task Each_resend_is_counted_with_the_age_of_its_batch()
    {
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        var clock = new StagedClock(Noon);
        var ledger = new HeldLedger { Failures = new Queue<Exception>([NothingApplied(), UnknownOutcome(), NothingApplied()]) };
        ledger.Release();
        await using var writer = await StartedAsync(ledger, clock, metrics);
        var bet = writer.PlaceAsync(1, Bet(1));

        foreach (var pause in new[] { 0.5, 1, 2 })
        {
            await clock.AsleepAsync(1);
            clock.Advance(TimeSpan.FromSeconds(pause));
        }

        Assert.NotNull((await bet.WaitAsync(Patience, Ct)).Receipt);
        Assert.Equal(3, recorder.Sum("taixiu.batch.resends"));
        Assert.Equal([500.0, 1_500.0, 3_500.0], recorder.Values("taixiu.batch.age"));
        Assert.Equal([3_500.0], recorder.Values("taixiu.batch.duration"));
    }

    /// <summary>
    /// Review P5.6 round 2, M2-S4: "unknown" reaches the player as the busy wording — an invitation to bet again on a bet
    /// that may be in the round — unless his socket is closed first. The host closes its sockets while it STOPS
    /// (SocketDrain.StopAsync); so the writer must answer nothing when the host stops its services, only when it disposes
    /// them, which follows.
    /// </summary>
    [Fact]
    public async Task A_writer_whose_host_stops_its_services_answers_nothing_until_it_is_disposed()
    {
        var clock = new StagedClock(Noon);
        var ledger = new HeldLedger { Failures = new Queue<Exception>([UnknownOutcome()]) };
        ledger.Release();
        var writer = new BetWriter(ledger.PostAsync, ledger.FateAsync, RetryJitter.None, clock, TaiXiuMetrics.Unread, NullLogger.Instance);
        await writer.StartAsync(Ct);
        var bet = writer.PlaceAsync(1, Bet(1));
        await clock.AsleepAsync(1);

        await writer.StopAsync(Ct);

        // Still serving: the batch waits to go again, and a bet placed now is queued, not turned away.
        Assert.False(bet.IsCompleted);
        Assert.Equal(1, clock.Asleep);
        var late = writer.PlaceAsync(1, Bet(2));
        Assert.False(late.IsCompleted);

        await writer.DisposeAsync();

        Assert.Equal(BetPlacement.Unknown, await bet.WaitAsync(Patience, Ct));
        Assert.Equal(BetPlacement.Busy, await late.WaitAsync(Patience, Ct));
    }

    [Fact]
    public async Task A_refusal_is_passed_on_with_its_reason_and_one_without_a_reason_is_busy()
    {
        var refused = Bet(1);
        var unknown = Bet(2);
        var ledger = new HeldLedger
        {
            Answer = batch => new BetBatchOutcome(
                new Dictionary<Guid, BetReceipt>(),
                new Dictionary<Guid, BetRefusal?> { [refused.RequestId] = BetRefusal.OtherSide, [unknown.RequestId] = null }),
        };
        ledger.Release();
        await using var writer = await StartedAsync(ledger);
        var a = writer.PlaceAsync(1, refused);
        var b = writer.PlaceAsync(1, unknown);

        Assert.Equal(new BetPlacement(null, BetRefusal.OtherSide), await a.WaitAsync(Patience, Ct));
        Assert.Equal(BetPlacement.Busy, await b.WaitAsync(Patience, Ct));
    }

    /// <summary>
    /// Review P5.6 round 2, NC-7: who learns of a bet taken — the narrator, in the host — is told where the batch's outcome
    /// is handed out: for every bet taken and no other, before that bet's own answer, and whether or not anybody awaits it.
    /// </summary>
    [Fact]
    public async Task Each_bet_taken_is_told_before_its_answer_whoever_still_waits_for_it_and_no_bet_refused_is()
    {
        var taken = Bet(1);
        var refused = Bet(2);
        var unawaited = Bet(3);
        var ledger = new HeldLedger
        {
            Answer = batch => new BetBatchOutcome(
                batch.Bets.Where(bet => bet != refused).ToDictionary(bet => bet.RequestId, bet => new BetReceipt(bet.Amount, 5_000, 3)),
                new Dictionary<Guid, BetRefusal?> { [refused.RequestId] = BetRefusal.OtherSide }),
        };
        ledger.Release();
        var told = new ConcurrentQueue<(long RoundId, BetRequest Bet, BetReceipt Receipt, bool Answered)>();
        Task<BetPlacement>? first = null;
        var writer = new BetWriter(ledger.PostAsync, ledger.FateAsync, RetryJitter.None, TimeProvider.System, TaiXiuMetrics.Unread, NullLogger.Instance)
        {
            Taken = (roundId, bet, receipt) => told.Enqueue((roundId, bet, receipt, bet == taken && first!.IsCompleted)),
        };
        await using (writer)
        {
            // All three queued before the writer starts: one batch. Nobody keeps the third bet's task.
            first = writer.PlaceAsync(7, taken);
            var second = writer.PlaceAsync(7, refused);
            _ = writer.PlaceAsync(7, unawaited);
            await writer.StartAsync(Ct);

            Assert.NotNull((await first.WaitAsync(Patience, Ct)).Receipt);
            Assert.Equal(new BetPlacement(null, BetRefusal.OtherSide), await second.WaitAsync(Patience, Ct));
        }

        Assert.Equal(
            [(7L, taken, new BetReceipt(1_000, 5_000, 3), false), (7L, unawaited, new BetReceipt(1_000, 5_000, 3), false)],
            told);
    }

    /// <summary>
    /// The one rule of who learns a bet (NC-7 merged with round 3's M3-2): a bet found taken by its batch's FATE — read
    /// once its round had stopped taking bets — is not told. That round is sealed in the database with the bet in it:
    /// whoever reads the round reads the bet, with what the close made of it, and a stake told now would be a position
    /// without an outcome in a round already closed. A bet answered while its round was open is told, as before.
    /// </summary>
    [Fact]
    public async Task A_bet_learnt_from_its_batchs_fate_once_its_round_is_over_is_not_told_as_taken_and_one_answered_in_its_round_is()
    {
        var clock = new StagedClock(Noon);
        var ledger = new HeldLedger { Failing = (batch, attempt) => batch.RoundId == 1 && attempt == 1 ? UnknownOutcome() : null };
        ledger.Release();
        var told = new ConcurrentQueue<long>();
        var writer = new BetWriter(ledger.PostAsync, ledger.FateAsync, RetryJitter.None, clock, TaiXiuMetrics.Unread, NullLogger.Instance)
        {
            Taken = (roundId, _, _) => told.Enqueue(roundId),
        };
        await using (writer)
        {
            await writer.StartAsync(Ct);

            // Round 1: the COMMIT has no answer, and landed; the round is over before the batch goes again.
            var late = writer.PlaceAsync(1, Bet(1));
            await clock.AsleepAsync(1);
            ledger.RoundOpen = false;
            clock.Advance(TimeSpan.FromSeconds(0.5));
            var learnt = await late.WaitAsync(Patience, Ct);
            Assert.NotNull(learnt.Receipt);
            Assert.True(learnt.AfterItsRound);
            Assert.Equal([true], ledger.Fates);
            Assert.Empty(told);

            // Round 2: answered by its first attempt, while it takes bets.
            ledger.RoundOpen = true;
            var inTime = await writer.PlaceAsync(2, Bet(2)).WaitAsync(Patience, Ct);
            Assert.NotNull(inTime.Receipt);
            Assert.False(inTime.AfterItsRound);
            Assert.Equal([2L], told);
        }
    }

    /// <summary>The writer's numbers (§4.13): each bet once, by outcome, with the time it waited; each batch by its size.</summary>
    [Fact]
    public async Task Each_bet_is_counted_once_by_outcome_with_its_wait_and_each_batch_by_its_size()
    {
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        var taken = Bet(1);
        var refused = Bet(2);
        var ledger = new HeldLedger
        {
            Answer = batch => new BetBatchOutcome(
                new Dictionary<Guid, BetReceipt> { [taken.RequestId] = new BetReceipt(1_000, 1_000, 1) },
                new Dictionary<Guid, BetRefusal?> { [refused.RequestId] = BetRefusal.OtherSide }),
        };
        ledger.Release();
        var writer = new BetWriter(ledger.PostAsync, ledger.FateAsync, RetryJitter.None, TimeProvider.System, metrics, NullLogger.Instance);
        // Both queued before the writer starts: one batch.
        var placed = new[] { writer.PlaceAsync(1, taken), writer.PlaceAsync(1, refused) };

        await writer.StartAsync(Ct);
        await Task.WhenAll(placed).WaitAsync(Patience, Ct);
        // Disposed with that batch still at hand: its bets were answered, and are not counted again as busy.
        await writer.DisposeAsync();

        Assert.Equal(0, recorder.Sum("taixiu.bets", "busy"));
        Assert.Equal(1, recorder.Sum("taixiu.bets", "taken"));
        Assert.Equal(1, recorder.Sum("taixiu.bets", "refused OtherSide"));
        Assert.Equal(2, recorder.Values("taixiu.bet.confirm").Count);
        Assert.Equal([2.0], recorder.Values("taixiu.batch.size"));
        Assert.Single(recorder.Values("taixiu.batch.duration"));
    }

    /// <summary>
    /// Disposing never fails, whichever its loop notices first, the queue closed or the stop. Closed first, the loop woke on
    /// a closed queue before the stop was set, took that for a fault, and the host's disposal threw — 2 runs in 1,100 of
    /// the whole suite on 2026-10-09, once in CI.
    /// </summary>
    [Fact]
    public async Task Disposing_an_idle_writer_never_fails_whichever_its_loop_notices_first()
    {
        // A race of a few instructions: on the old order this failed in 2 runs of 3 (measured; four loops at once caught it
        // less often). The order is right by construction — the stop is set before the queue closes — and this repeats it.
        for (var i = 0; i < 2_000; i++)
        {
            var writer = await StartedAsync(new HeldLedger());
            await writer.DisposeAsync();
        }
    }

    /// <summary>The host's container disposes the writer under both its registrations: the second time must do nothing.</summary>
    [Fact]
    public async Task Disposing_twice_is_harmless()
    {
        var writer = await StartedAsync(new HeldLedger());

        await writer.DisposeAsync();
        await writer.DisposeAsync();
    }

    private static async Task<BetWriter> StartedAsync(HeldLedger ledger, TimeProvider? time = null, TaiXiuMetrics? metrics = null, ILogger? log = null)
    {
        var writer = new BetWriter(
            ledger.PostAsync, ledger.FateAsync, RetryJitter.None, time ?? TimeProvider.System, metrics ?? TaiXiuMetrics.Unread, log ?? NullLogger.Instance);
        await writer.StartAsync(Ct);
        return writer;
    }

    /// <summary>The fate read of a writer whose test never closes the round: not sealed, send again.</summary>
    private static Task<BetBatchOutcome?> RoundIsOpen(BetBatch batch, CancellationToken cancellationToken) => Task.FromResult<BetBatchOutcome?>(null);

    private static BetRequest Bet(int player) => new(Guid.NewGuid(), 1_000 + player, player, Side.Tai, 1_000);

    /// <summary>A COMMIT that was sent and has no answer: the one failure after which a batch may be applied.</summary>
    private static LedgerOutcomeUnknownException UnknownOutcome() =>
        new(IdempotencyKey.From("tx:bet:unknown"), new TimeoutException("no answer to COMMIT"));

    /// <summary>The database could not be used just now, and the call applied nothing (ILedger).</summary>
    private static LedgerUnavailableException NothingApplied() =>
        new(IdempotencyKey.From("tx:bet:unavailable"), new TimeoutException("the pool is exhausted"));

    /// <summary>A log that keeps its lines, for the tests of what the writer says.</summary>
    private sealed class Lines : ILogger
    {
        private readonly ConcurrentQueue<(LogLevel Level, string Message)> _written = new();

        public IReadOnlyList<(LogLevel Level, string Message)> Written => [.. _written];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            _written.Enqueue((logLevel, formatter(state, exception)));
        }
    }

    /// <summary>
    /// The ledger as the writer sees it: every batch recorded; each call waits until the test releases the gate, then
    /// throws the next queued failure — or the one <see cref="Failing"/> has for this attempt — or answers (every bet
    /// taken, unless <see cref="Answer"/> says otherwise). A batch is APPLIED by the attempt that answers — or by one that
    /// fails with an unknown outcome: its COMMIT went through and the answer was lost, the case such a failure exists for
    /// (unless <see cref="UnknownApplies"/> says the COMMIT did not go through). An applied batch is never applied again.
    /// And the round as the fate read finds it: open until the test closes it (<see cref="RoundOpen"/>), then holding the
    /// bets of the batches applied.
    /// </summary>
    private sealed class HeldLedger
    {
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ConcurrentQueue<BetBatch> _batches = new();
        private readonly ConcurrentQueue<string> _applied = new();
        private readonly ConcurrentQueue<bool> _fates = new();
        private volatile bool _roundOpen = true;

        public Queue<Exception> Failures { get; init; } = new();

        /// <summary>The failure of this attempt of this batch (1 for its first send), or null — asked once <see cref="Failures"/> is empty.</summary>
        public Func<BetBatch, int, Exception?>? Failing { get; init; }

        /// <summary>Whether a COMMIT without an answer went through: it did, unless the test says otherwise.</summary>
        public bool UnknownApplies { get; init; } = true;

        /// <summary>The failures of the next fate reads, in order.</summary>
        public Queue<Exception> FateFailures { get; init; } = new();

        public Func<BetBatch, BetBatchOutcome>? Answer { get; init; }

        /// <summary>Whether the round still takes bets: while it does, a batch's fate is not sealed.</summary>
        public bool RoundOpen
        {
            get => _roundOpen;
            set => _roundOpen = value;
        }

        public List<BetBatch> Batches => [.. _batches];

        /// <summary>The key of each batch applied, once each, in order.</summary>
        public List<string> Applied => [.. _applied];

        /// <summary>Each fate read that was answered, in order: true for a fate, false for "the round is still open".</summary>
        public List<bool> Fates => [.. _fates];

        public void Release() => _gate.TrySetResult();

        public async Task WaitForBatchesAsync(int count)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(Patience);
            while (_batches.Count < count)
            {
                await Task.Delay(5, timeout.Token);
            }
        }

        public async Task<BetBatchOutcome> PostAsync(BetBatch batch, CancellationToken cancellationToken)
        {
            _batches.Enqueue(batch);
            var attempt = _batches.Count(sent => sent.Key == batch.Key);
            await _gate.Task.WaitAsync(cancellationToken);
            lock (Failures)
            {
                if (Failures.TryDequeue(out var failure) || (failure = Failing?.Invoke(batch, attempt)) is not null)
                {
                    if (failure is LedgerOutcomeUnknownException { Cause: UnknownOutcomeCause.CommitUnanswered } && UnknownApplies)
                    {
                        Apply(batch);
                    }

                    throw failure;
                }

                Apply(batch);
            }

            return Answer?.Invoke(batch) ?? Taken(batch);
        }

        /// <summary>As the store's: null while the round is open; then the bets of the batch that are in the round, read by request id.</summary>
        public Task<BetBatchOutcome?> FateAsync(BetBatch batch, CancellationToken cancellationToken)
        {
            lock (Failures)
            {
                if (FateFailures.TryDequeue(out var failure))
                {
                    throw failure;
                }

                if (RoundOpen)
                {
                    _fates.Enqueue(false);
                    return Task.FromResult<BetBatchOutcome?>(null);
                }

                _fates.Enqueue(true);
                return Task.FromResult<BetBatchOutcome?>(_applied.Contains(batch.Key)
                    ? Taken(batch)
                    : new BetBatchOutcome(new Dictionary<Guid, BetReceipt>(), batch.Bets.ToDictionary(b => b.RequestId, _ => (BetRefusal?)null)));
            }
        }

        private static BetBatchOutcome Taken(BetBatch batch) => new(
            batch.Bets.ToDictionary(b => b.RequestId, b => new BetReceipt(b.Amount, b.Amount, 1)),
            new Dictionary<Guid, BetRefusal?>());

        private void Apply(BetBatch batch)
        {
            if (!_applied.Contains(batch.Key))
            {
                _applied.Enqueue(batch.Key);
            }
        }
    }
}
