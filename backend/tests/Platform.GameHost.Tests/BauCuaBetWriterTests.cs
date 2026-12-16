using System.Collections.Concurrent;
using Games.BauCua;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Ledger;
using Platform.GameHost.Games.BauCua;
using Platform.GameHost.Games.BauCua.FourReels;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.BauCua;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bau Cua's bet writer against a store the test scripts, as <see cref="SicboBetWriterTests"/> and
/// <see cref="BetWriterTests"/> hold theirs: one batch in flight, one round per batch, one key per batch whatever its
/// resends, the fate read before every resend, an answer only from what the ledger said — and never a batch the store
/// refuses: every post here first refuses, as the store does, a batch that names a (player, idx) twice.
/// </summary>
public sealed class BauCuaBetWriterTests
{
    /// <summary>A writer that never answers fails the test here, not by hanging the run.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    /// <summary>Where the clock of a test that moves it starts.</summary>
    private static readonly DateTimeOffset Noon = new(2026, 10, 15, 12, 0, 0, TimeSpan.Zero);

    private static readonly IReadOnlyDictionary<int, long> Held = new Dictionary<int, long> { [3] = 1_000 };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_request_gets_the_answer_of_its_batch()
    {
        var store = new ScriptedStore();
        await using var writer = await StartAsync(store);

        var placement = await writer.PlaceAsync(7, Request(1)).WaitAsync(Patience, Ct);

        Assert.Equal(BauCuaBetFate.Taken, placement.Answer!.Fate);
        Assert.Equal(Held, placement.Answer.Stakes);
        Assert.False(placement.AfterItsRound);
        Assert.Equal("taken", placement.Outcome);
        Assert.Equal(7, Assert.Single(store.Posted).RoundId);
    }

    // ---- Batches: one in flight, the next one formed of what came meanwhile ----

    [Fact]
    public async Task Requests_that_arrive_while_a_batch_is_in_flight_go_together_in_the_next_one()
    {
        var store = new ScriptedStore { HoldFirst = true };
        await using var writer = await StartAsync(store);
        var inFlight = writer.PlaceAsync(7, Request(1));
        await store.Entered.WaitAsync(Patience, Ct);

        var queued = Enumerable.Range(2, 3).Select(player => writer.PlaceAsync(7, Request(player))).ToList();
        store.Release();

        Assert.All(await Task.WhenAll([inFlight, .. queued]).WaitAsync(Patience, Ct), placement => Assert.Equal("taken", placement.Outcome));
        Assert.Equal([1, 3], store.Posted.Select(batch => batch.Requests.Count));
        Assert.Equal(1, store.MostInFlight);
    }

    [Fact]
    public async Task At_most_a_batch_of_requests_goes_in_one_transaction_and_in_the_order_they_came()
    {
        var store = new ScriptedStore { HoldFirst = true };
        await using var writer = await StartAsync(store);
        var inFlight = writer.PlaceAsync(7, Request(0));
        await store.Entered.WaitAsync(Patience, Ct);

        var queued = Enumerable.Range(1, BauCuaBetWriter.MaxBatch + 44).Select(player => writer.PlaceAsync(7, Request(player))).ToList();
        store.Release();
        await Task.WhenAll([inFlight, .. queued]).WaitAsync(Patience, Ct);

        Assert.Equal([1, BauCuaBetWriter.MaxBatch, 44], store.Posted.Select(batch => batch.Requests.Count));
        Assert.Equal(
            Enumerable.Range(0, BauCuaBetWriter.MaxBatch + 45).Select(player => (long)player),
            store.Posted.SelectMany(batch => batch.Requests).Select(request => request.PlayerId));
        Assert.Equal(1, store.MostInFlight);
    }

    [Fact]
    public async Task Requests_of_another_round_start_the_next_batch_and_none_behind_them_overtakes_them()
    {
        var store = new ScriptedStore { HoldFirst = true };
        await using var writer = await StartAsync(store);
        var inFlight = writer.PlaceAsync(7, Request(9));
        await store.Entered.WaitAsync(Patience, Ct);

        // Round 7, round 8 twice, round 7 again: the last waits behind round 8's, never joining the first batch.
        var queued = new[] { writer.PlaceAsync(7, Request(1)), writer.PlaceAsync(8, Request(2)), writer.PlaceAsync(8, Request(3)), writer.PlaceAsync(7, Request(4)) };
        store.Release();
        await Task.WhenAll([inFlight, .. queued]).WaitAsync(Patience, Ct);

        Assert.Equal([7L, 7, 8, 7], store.Posted.Select(batch => batch.RoundId));
        Assert.Equal([[9L], [1], [2, 3], [4]], store.Posted.Select(batch => batch.Requests.Select(request => request.PlayerId).ToArray()));
        Assert.Equal(4, store.Posted.Select(batch => batch.Key).Distinct().Count());
    }

    /// <summary>
    /// Two requests of player 1 under idx 5 — a collision the host's random idx makes practically impossible. The store
    /// refuses a batch that names a (player, idx) twice, and every request of it would be answered busy: the second is set
    /// aside for the next batch, decided there on its own (here refused, while the first was taken), and the batch fills on
    /// with the others meanwhile.
    /// </summary>
    [Fact]
    public async Task A_request_under_a_player_and_idx_its_batch_holds_waits_for_the_next_batch_and_gets_that_ones_answer()
    {
        var first = Request(1, index: 5);
        var again = Request(1, index: 5);
        var store = new ScriptedStore
        {
            HoldFirst = true,
            Answer = batch => batch.Requests.Any(request => request.RequestId == again.RequestId)
                ? Refused(batch, BetRefusal.InsufficientFunds)
                : Answered(batch, BauCuaBetFate.Taken),
        };
        await using var writer = await StartAsync(store);
        var inFlight = writer.PlaceAsync(7, Request(9));
        await store.Entered.WaitAsync(Patience, Ct);

        var placed = new[] { writer.PlaceAsync(7, first), writer.PlaceAsync(7, again), writer.PlaceAsync(7, Request(2, index: 5)), writer.PlaceAsync(7, Request(1, index: 6)) };
        store.Release();
        await inFlight.WaitAsync(Patience, Ct);

        Assert.Equal(
            ["taken", "refused-insufficientfunds", "taken", "taken"],
            (await Task.WhenAll(placed).WaitAsync(Patience, Ct)).Select(placement => placement.Outcome));
        Assert.Equal(
            [[(9L, 1L)], [(1, 5), (2, 5), (1, 6)], [(1, 5)]],
            store.Posted.Select(batch => batch.Requests.Select(request => (request.PlayerId, request.Index)).ToArray()));
        Assert.Equal(again.RequestId, Assert.Single(store.Posted[2].Requests).RequestId);
    }

    [Fact]
    public async Task Requests_set_aside_when_the_writer_stops_are_answered_busy()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var posts = 0;
        await using var writer = await StartAsync(
            async (batch, token) =>
            {
                if (Interlocked.Increment(ref posts) == 1)
                {
                    entered.SetResult();
                    await release.Task;
                    return Answered(batch, BauCuaBetFate.Taken);
                }

                // The batch holding the first request under (1, 5) is in flight when the writer stops; the second waits behind it.
                second.SetResult();
                await Task.Delay(Timeout.Infinite, token);
                return Answered(batch, BauCuaBetFate.Taken);
            },
            NoFate);

        var blocker = writer.PlaceAsync(7, Request(9));
        await entered.Task.WaitAsync(Patience, Ct);
        var first = writer.PlaceAsync(7, Request(1, index: 5));
        var again = writer.PlaceAsync(7, Request(1, index: 5));
        release.SetResult();
        await second.Task.WaitAsync(Patience, Ct);
        await writer.DisposeAsync();

        Assert.Equal(("busy", "busy"), ((await first.WaitAsync(Patience, Ct)).Outcome, (await again.WaitAsync(Patience, Ct)).Outcome));
        Assert.Equal("taken", (await blocker.WaitAsync(Patience, Ct)).Outcome);
    }

    // ---- Resends: the same batch under the same key, the round asked before each ----

    [Fact]
    public async Task A_batch_that_failed_in_a_way_that_passes_goes_again_under_the_same_key_with_the_same_requests()
    {
        var store = new ScriptedStore { Failing = (_, attempt) => attempt == 1 ? NothingApplied() : null };
        await using var writer = await StartAsync(store);

        var placement = await writer.PlaceAsync(7, Request(1)).WaitAsync(Patience, Ct);

        Assert.Equal("taken", placement.Outcome);
        Assert.Equal(2, store.Posted.Count);
        Assert.Equal(store.Posted[0].Key, store.Posted[1].Key);
        Assert.Same(store.Posted[0].Requests, store.Posted[1].Requests);
        // The round was asked before the resend, and was open.
        Assert.Equal([false], store.Fates);
    }

    [Fact]
    public async Task A_batch_that_may_be_applied_is_answered_from_its_fate_once_its_round_is_closed_never_posted_again()
    {
        // Its COMMIT had no answer, and went through; the round closed before the batch could go again.
        var store = new ScriptedStore { Failing = (_, attempt) => attempt == 1 ? UnknownOutcome() : null, RoundOpen = false };
        await using var writer = await StartAsync(store);

        var placement = await writer.PlaceAsync(7, Request(1)).WaitAsync(Patience, Ct);

        Assert.Equal(BauCuaBetFate.Taken, placement.Answer!.Fate);
        Assert.True(placement.AfterItsRound);
        Assert.Equal("taken-after-round", placement.Outcome);
        Assert.Single(store.Posted);
        Assert.Equal([true], store.Fates);
    }

    /// <summary>
    /// A batch whose COMMIT had no answer is sent again while its round is open — asked before each resend — whatever the
    /// attempts in between fail with, here a failure that never passes. Once the round is no longer open its fate is READ:
    /// taken when that first COMMIT went through, not in the round when it did not. Nothing is posted after the round ended.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_batch_that_may_be_applied_is_sent_again_while_its_round_is_open_and_its_fate_read_once_it_is_not(bool applied)
    {
        var clock = new StagedClock(Noon);
        var log = new TimedLog(clock);
        var store = new ScriptedStore
        {
            UnknownApplies = applied,
            Failing = (_, attempt) => attempt == 1 ? UnknownOutcome() : new InvalidOperationException("a failure that never passes"),
        };
        await using var writer = await StartAsync(store, clock, log: log);
        var placed = writer.PlaceAsync(7, Request(1));

        await clock.AsleepAsync(1);
        clock.Advance(TimeSpan.FromSeconds(0.5));
        await clock.AsleepAsync(1);
        clock.Advance(TimeSpan.FromSeconds(1));
        await clock.AsleepAsync(1);
        Assert.False(placed.IsCompleted);
        Assert.Equal(3, store.Posted.Count);
        Assert.Equal([false, false], store.Fates);

        store.RoundOpen = false;
        clock.Advance(TimeSpan.FromSeconds(2));

        var placement = await placed.WaitAsync(Patience, Ct);
        Assert.Equal(applied ? "taken-after-round" : "not-in-round", placement.Outcome);
        Assert.Equal([false, false, true], store.Fates);
        Assert.Equal(3, store.Posted.Count);
        Assert.Single(store.Posted.Select(batch => batch.Key).Distinct());
        Assert.Equal(applied ? [store.Posted[0].Key] : [], store.Applied);
        Assert.Equal(2, log.Lines.Count(line => line.Level == LogLevel.Error && line.Message.Contains("it may be applied", StringComparison.Ordinal)));
        Assert.DoesNotContain(log.Lines, line => line.Message.Contains("answered busy", StringComparison.Ordinal));
    }

    // ---- What ends a batch: an answer, or a failure on a batch nothing of which can be applied ----

    [Fact]
    public async Task A_failure_that_will_not_pass_on_a_batch_nothing_of_which_can_be_applied_answers_busy()
    {
        var store = new ScriptedStore { Failing = (_, _) => new InvalidOperationException("a bug") };
        await using var writer = await StartAsync(store);

        var placement = await writer.PlaceAsync(7, Request(1)).WaitAsync(Patience, Ct);

        Assert.Null(placement.Answer);
        Assert.False(placement.MayBeTaken);
        Assert.Equal("busy", placement.Outcome);
        Assert.Single(store.Posted);
    }

    /// <summary>
    /// The first attempt fails in a way that passes and applied NOTHING (the database could not be used), the second in a
    /// way that never passes: nothing of the batch can be in the round, its request is answered busy, which is true, and
    /// the request behind it goes on in a batch of its own, under a key of its own.
    /// </summary>
    [Fact]
    public async Task A_batch_nothing_of_which_can_be_applied_ends_busy_on_a_failure_that_will_not_pass_and_the_requests_behind_it_go_on()
    {
        var clock = new StagedClock(Noon);
        var log = new TimedLog(clock);
        var store = new ScriptedStore
        {
            Failing = (batch, attempt) =>
                batch.Requests[0].PlayerId != 1 ? null : attempt == 1 ? NothingApplied() : new InvalidOperationException("a failure that never passes"),
        };
        await using var writer = await StartAsync(store, clock, log: log);
        var first = writer.PlaceAsync(7, Request(1));
        // In the pause after its first attempt: the next request waits behind it.
        await clock.AsleepAsync(1);
        var behind = writer.PlaceAsync(7, Request(2));

        clock.Advance(TimeSpan.FromSeconds(0.5));

        Assert.Equal(BauCuaBetPlacement.Busy, await first.WaitAsync(Patience, Ct));
        Assert.Equal("taken", (await behind.WaitAsync(Patience, Ct)).Outcome);
        var keys = store.Posted.Select(batch => batch.Key).ToList();
        Assert.Equal(3, keys.Count);
        Assert.Equal(keys[0], keys[1]);
        Assert.NotEqual(keys[0], keys[2]);
        Assert.Equal([keys[2]], store.Applied);
        Assert.Equal([false], store.Fates);
        var error = Assert.Single(log.Lines, line => line.Level == LogLevel.Error);
        Assert.Contains("failed; its requests are answered busy", error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The first attempt COMMITTED and its answer was lost; the second fails in a way that says nothing about the key. Busy
    /// would tell the player the bet was not taken — it was, and betting again doubles the stake. The batch goes again,
    /// same key and same requests, until an attempt answers: taken, once.
    /// </summary>
    [Fact]
    public async Task A_batch_that_may_be_applied_is_never_answered_busy_by_a_later_failure_but_sent_again_until_it_is_known()
    {
        var store = new ScriptedStore
        {
            Failing = (_, attempt) => attempt switch
            {
                1 => UnknownOutcome(),
                2 => new InvalidOperationException("a failure that says nothing about the key"),
                _ => null,
            },
        };
        await using var writer = await StartAsync(store);

        var placement = await writer.PlaceAsync(7, Request(1)).WaitAsync(Patience, Ct);

        Assert.Equal("taken", placement.Outcome);
        Assert.Equal(3, store.Posted.Count);
        Assert.Single(store.Posted.Select(batch => batch.Key).Distinct());
        Assert.All(store.Posted, batch => Assert.Same(store.Posted[0].Requests, batch.Requests));
        // In the round once: by the attempt whose answer was lost.
        Assert.Equal([store.Posted[0].Key], store.Applied);
    }

    // ---- The writer stops: busy only for what nothing can have applied ----

    /// <summary>
    /// The writer stops in the pause after an attempt the ledger answered with "outcome unknown". A COMMIT without an answer,
    /// or the key found applied, may have put the request in the round: unknown — never busy, which would invite the player
    /// to bet again on a bet that is there. A key given up on while another attempt held it says this attempt applied
    /// nothing, and no other attempt of the batch can have: busy, and no alarm.
    /// </summary>
    [Theory]
    [InlineData(UnknownOutcomeCause.CommitUnanswered, "unknown")]
    [InlineData(UnknownOutcomeCause.KeyAppliedByAnotherAttempt, "unknown")]
    [InlineData(UnknownOutcomeCause.KeyHeldByAnotherAttempt, "busy")]
    public async Task A_writer_that_stops_while_a_batch_waits_to_go_again_answers_unknown_only_when_the_ledger_said_it_may_be_applied(
        UnknownOutcomeCause cause, string outcome)
    {
        using var instruments = new BauCuaInstruments(TestMeterFactory.Shared);
        var metrics = new BauCuaMetrics(instruments, BauCuaFourReelsOptions.GameId);
        using var recorder = new MeterRecorder(metrics.Meter);
        // A clock that never moves: the pause before the second attempt does not end, whatever the machine is doing.
        var clock = new StagedClock(Noon);
        var log = new TimedLog(clock);
        var store = new ScriptedStore { Failing = (_, _) => UnknownOutcome(cause) };
        var writer = await StartAsync(store, clock, metrics, log);
        var placed = writer.PlaceAsync(7, Request(1));
        await clock.AsleepAsync(1);

        await writer.DisposeAsync();

        var placement = await placed.WaitAsync(Patience, Ct);
        Assert.Null(placement.Answer);
        Assert.Equal(outcome, placement.Outcome);
        Assert.Equal(1, recorder.Sum("baucua.bets", outcome));
        Assert.Equal(1, recorder.Sum("baucua.bets"));
        Assert.Equal(
            outcome == "unknown" ? 1 : 0,
            log.Lines.Count(line => line.Level == LogLevel.Error && line.Message.Contains("stopped before its outcome was known", StringComparison.Ordinal)));
        Assert.DoesNotContain(log.Lines, line => line.Message.Contains("answered busy", StringComparison.Ordinal));
        Assert.Single(store.Posted);
    }

    /// <summary>The COMMIT of the batch in flight has no answer as the writer stops: the same unknown, said and counted as that.</summary>
    [Fact]
    public async Task A_batch_whose_commit_has_no_answer_as_the_writer_stops_is_answered_unknown_never_busy()
    {
        using var instruments = new BauCuaInstruments(TestMeterFactory.Shared);
        var metrics = new BauCuaMetrics(instruments, BauCuaFourReelsOptions.GameId);
        using var recorder = new MeterRecorder(metrics.Meter);
        var log = new TimedLog(TimeProvider.System);
        var inFlight = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writer = await StartAsync(
            (_, stop) =>
            {
                // On its way when the writer stops: the stop ends the wait for its answer, not the COMMIT.
                var answer = new TaskCompletionSource<BauCuaBetBatchOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
                stop.Register(() => answer.TrySetException(UnknownOutcome()));
                inFlight.TrySetResult();
                return answer.Task;
            },
            NoFate,
            metrics: metrics,
            log: log);
        var placed = writer.PlaceAsync(7, Request(1));
        await inFlight.Task.WaitAsync(Patience, Ct);

        await writer.DisposeAsync();

        Assert.Equal(BauCuaBetPlacement.Unknown, await placed.WaitAsync(Patience, Ct));
        Assert.Equal(0, recorder.Sum("baucua.bets", "busy"));
        Assert.Equal(1, recorder.Sum("baucua.bets", "unknown"));
        Assert.Single(log.Lines, line => line.Level == LogLevel.Error && line.Message.Contains("stopped before its outcome was known", StringComparison.Ordinal));
        Assert.DoesNotContain(
            log.Lines,
            line => line.Message.Contains("answered busy", StringComparison.Ordinal) || line.Message.Contains("sending it again", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_full_queue_answers_busy_at_once_and_the_queued_requests_are_answered_busy_when_the_writer_ends()
    {
        using var instruments = new BauCuaInstruments(TestMeterFactory.Shared);
        var metrics = new BauCuaMetrics(instruments, BauCuaFourReelsOptions.GameId);
        using var recorder = new MeterRecorder(metrics.Meter);
        // Not started: nothing leaves the queue.
        var writer = Writer(new ScriptedStore(), metrics: metrics);
        var queued = Enumerable.Range(0, BauCuaBetWriter.Capacity).Select(player => writer.PlaceAsync(7, Request(player))).ToList();

        var overflow = writer.PlaceAsync(7, Request(BauCuaBetWriter.Capacity));

        Assert.True(overflow.IsCompleted);
        Assert.Equal(BauCuaBetPlacement.Busy, await overflow);
        Assert.Equal(1, recorder.Sum("baucua.bets", "busy"));
        Assert.DoesNotContain(queued, placed => placed.IsCompleted);
        await writer.DisposeAsync();
        Assert.All(await Task.WhenAll(queued).WaitAsync(Patience, Ct), placement => Assert.Equal(BauCuaBetPlacement.Busy, placement));
        Assert.Equal(BauCuaBetWriter.Capacity + 1, recorder.Sum("baucua.bets", "busy"));
    }

    /// <summary>
    /// The host stops its services before it disposes them, and closes its sockets in between: the writer answers nothing
    /// when it is stopped — a request may still come from a socket that is open — only when it is disposed.
    /// </summary>
    [Fact]
    public async Task A_writer_whose_host_stops_its_services_answers_nothing_until_it_is_disposed()
    {
        var clock = new StagedClock(Noon);
        var store = new ScriptedStore { Failing = (_, attempt) => attempt == 1 ? UnknownOutcome() : null };
        var writer = await StartAsync(store, clock);
        var placed = writer.PlaceAsync(7, Request(1));
        await clock.AsleepAsync(1);

        await writer.StopAsync(Ct);

        // Still serving: the batch waits to go again, and a request placed now is queued, not turned away.
        Assert.False(placed.IsCompleted);
        var late = writer.PlaceAsync(7, Request(2));
        Assert.False(late.IsCompleted);

        await writer.DisposeAsync();

        Assert.Equal(BauCuaBetPlacement.Unknown, await placed.WaitAsync(Patience, Ct));
        Assert.Equal(BauCuaBetPlacement.Busy, await late.WaitAsync(Patience, Ct));
    }

    [Fact]
    public async Task Each_request_is_counted_once_under_its_outcome_and_one_its_batch_has_no_answer_for_is_busy()
    {
        using var instruments = new BauCuaInstruments(TestMeterFactory.Shared);
        var metrics = new BauCuaMetrics(instruments, BauCuaFourReelsOptions.GameId);
        using var recorder = new MeterRecorder(metrics.Meter);
        var taken = Request(1);
        var already = Request(2);
        var refused = Request(3);
        var unanswered = Request(4);
        var store = new ScriptedStore
        {
            Answer = _ => new BauCuaBetBatchOutcome(new Dictionary<Guid, BauCuaBetAnswer>
            {
                [taken.RequestId] = new(BauCuaBetFate.Taken, null, Held, 9_000),
                [already.RequestId] = new(BauCuaBetFate.AlreadyTaken, null, Held, 9_000),
                [refused.RequestId] = new(BauCuaBetFate.Refused, BetRefusal.BelowMinimum, new Dictionary<int, long>(), 9_000),
            }),
        };
        var writer = Writer(store, metrics: metrics);
        // All queued before the writer starts: one batch.
        var placed = new[] { writer.PlaceAsync(7, taken), writer.PlaceAsync(7, already), writer.PlaceAsync(7, refused), writer.PlaceAsync(7, unanswered) };

        await writer.StartAsync(Ct);
        var placements = await Task.WhenAll(placed).WaitAsync(Patience, Ct);
        // Disposed with that batch still at hand: its requests were answered, and are not counted again as busy.
        await writer.DisposeAsync();

        Assert.Equal(["taken", "already-taken", "refused-belowminimum", "busy"], placements.Select(placement => placement.Outcome));
        Assert.All(placements, placement => Assert.Equal(1, recorder.Sum("baucua.bets", placement.Outcome)));
        Assert.Equal(4, recorder.Sum("baucua.bets"));
        Assert.Single(store.Posted);
    }

    /// <summary>The host's container disposes the writer under both its registrations: the second time must do nothing.</summary>
    [Fact]
    public async Task Disposing_twice_is_harmless()
    {
        var writer = await StartAsync(new ScriptedStore());

        await writer.DisposeAsync();
        await writer.DisposeAsync();
    }

    // ---- The request number ----

    [Fact]
    public void A_new_index_is_a_non_negative_62_bit_number_never_drawn_twice()
    {
        var indexes = Enumerable.Range(0, 10_000).Select(_ => BauCuaBetWriter.NewIndex()).ToList();

        Assert.All(indexes, index => Assert.InRange(index, 0, (1L << 62) - 1));
        Assert.Equal(indexes.Count, indexes.Distinct().Count());
        // All 62 bits are drawn: one in two has the highest of them.
        Assert.Contains(indexes, index => index >= (1L << 61));
    }

    private static readonly Func<BauCuaBetBatch, CancellationToken, Task<BauCuaBetBatchOutcome?>> NoFate =
        (_, _) => Task.FromResult<BauCuaBetBatchOutcome?>(null);

    private static BetRequest Request(long player, long index = 1) =>
        new(Guid.NewGuid(), 100 + player, player, index, [new BetStake(3, 1_000)]);

    private static BauCuaBetBatchOutcome Answered(BauCuaBetBatch batch, BauCuaBetFate fate) =>
        new(batch.Requests.ToDictionary(r => r.RequestId, _ => new BauCuaBetAnswer(fate, null, Held, 9_000)));

    private static BauCuaBetBatchOutcome Refused(BauCuaBetBatch batch, BetRefusal refusal) =>
        new(batch.Requests.ToDictionary(r => r.RequestId, _ => new BauCuaBetAnswer(BauCuaBetFate.Refused, refusal, new Dictionary<int, long>(), 9_000)));

    /// <summary>As the store's fate read answers a request that is not in the round: refused, for a reason not known.</summary>
    private static BauCuaBetBatchOutcome NotInRound(BauCuaBetBatch batch) =>
        new(batch.Requests.ToDictionary(r => r.RequestId, _ => new BauCuaBetAnswer(BauCuaBetFate.Refused, null, new Dictionary<int, long>())));

    /// <summary>A COMMIT that was sent and has no answer (by default): after it, the batch may be applied.</summary>
    private static LedgerOutcomeUnknownException UnknownOutcome(UnknownOutcomeCause cause = UnknownOutcomeCause.CommitUnanswered) =>
        new(IdempotencyKey.From("bc:bet:unknown"), new TimeoutException("no answer to COMMIT"), cause);

    /// <summary>The database could not be used just now, and the call applied nothing (ILedger).</summary>
    private static LedgerUnavailableException NothingApplied() =>
        new(IdempotencyKey.From("bc:bet:unavailable"), new TimeoutException("the pool is exhausted"));

    /// <summary>
    /// A writer over <paramref name="post"/>, which first refuses what the store refuses (BauCuaRoundStore.PostBetBatchAsync):
    /// a batch that names a (player, idx) or a request id twice — every request of it then answered busy.
    /// </summary>
    private static BauCuaBetWriter Writer(
        Func<BauCuaBetBatch, CancellationToken, Task<BauCuaBetBatchOutcome>> post,
        Func<BauCuaBetBatch, CancellationToken, Task<BauCuaBetBatchOutcome?>> fate,
        TimeProvider? time = null,
        BauCuaMetrics? metrics = null,
        ILogger? log = null) =>
        new(
            (batch, token) =>
            {
                if (batch.Requests.Select(r => (r.PlayerId, r.Index)).Distinct().Count() != batch.Requests.Count
                    || batch.Requests.Select(r => r.RequestId).Distinct().Count() != batch.Requests.Count)
                {
                    throw new ArgumentException("A batch holds a request (player, idx) and a request id once.", nameof(batch));
                }

                return post(batch, token);
            },
            fate,
            RetryJitter.None,
            time ?? TimeProvider.System,
            metrics ?? BauCuaMetrics.Unread,
            log ?? NullLogger.Instance);

    private static BauCuaBetWriter Writer(ScriptedStore store, TimeProvider? time = null, BauCuaMetrics? metrics = null, ILogger? log = null) =>
        Writer(store.PostAsync, store.FateAsync, time, metrics, log);

    private static async Task<BauCuaBetWriter> StartAsync(
        Func<BauCuaBetBatch, CancellationToken, Task<BauCuaBetBatchOutcome>> post,
        Func<BauCuaBetBatch, CancellationToken, Task<BauCuaBetBatchOutcome?>> fate,
        TimeProvider? time = null,
        BauCuaMetrics? metrics = null,
        ILogger? log = null)
    {
        var writer = Writer(post, fate, time, metrics, log);
        await writer.StartAsync(Ct);
        return writer;
    }

    private static Task<BauCuaBetWriter> StartAsync(ScriptedStore store, TimeProvider? time = null, BauCuaMetrics? metrics = null, ILogger? log = null) =>
        StartAsync(store.PostAsync, store.FateAsync, time, metrics, log);

    /// <summary>
    /// The store as the writer sees it. Every post is recorded; with <see cref="HoldFirst"/> the first waits for
    /// <see cref="Release"/>, so that what queues meanwhile goes together in the next batch. Then it fails as
    /// <see cref="Failing"/> says for that attempt of that batch, or answers — every request taken, unless
    /// <see cref="Answer"/> says otherwise. A batch is APPLIED by the attempt that answers, or by one whose COMMIT had no
    /// answer (unless <see cref="UnknownApplies"/> says it did not go through) — never twice. The fate read finds the round
    /// open until the test closes it (<see cref="RoundOpen"/>), then each request of an applied batch taken and the others
    /// not in the round, as BauCuaRoundStore.ReadBetBatchFateAsync reads them.
    /// </summary>
    private sealed class ScriptedStore
    {
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ConcurrentQueue<BauCuaBetBatch> _posted = new();
        private readonly ConcurrentQueue<string> _applied = new();
        private readonly ConcurrentQueue<bool> _fates = new();
        private readonly Lock _lock = new();
        private volatile bool _roundOpen = true;
        private int _inFlight;
        private int _mostInFlight;

        public bool HoldFirst { get; init; }

        /// <summary>The failure of this attempt of this batch (1 for its first send), or null: it answers.</summary>
        public Func<BauCuaBetBatch, int, Exception?>? Failing { get; init; }

        /// <summary>Whether a COMMIT without an answer went through: it did, unless the test says otherwise.</summary>
        public bool UnknownApplies { get; init; } = true;

        public Func<BauCuaBetBatch, BauCuaBetBatchOutcome>? Answer { get; init; }

        /// <summary>Whether the round still takes bets: while it does, a batch's fate is not sealed.</summary>
        public bool RoundOpen
        {
            get => _roundOpen;
            set => _roundOpen = value;
        }

        public List<BauCuaBetBatch> Posted => [.. _posted];

        /// <summary>The key of each batch applied, once each, in order.</summary>
        public List<string> Applied => [.. _applied];

        /// <summary>Each fate read, in order: true when the round was no longer open (a fate), false while it was.</summary>
        public List<bool> Fates => [.. _fates];

        /// <summary>The most posts that were ever under way at once.</summary>
        public int MostInFlight
        {
            get
            {
                lock (_lock)
                {
                    return _mostInFlight;
                }
            }
        }

        /// <summary>The first post has come and waits for <see cref="Release"/> (with <see cref="HoldFirst"/>).</summary>
        public Task Entered => _entered.Task;

        public void Release() => _release.TrySetResult();

        public async Task<BauCuaBetBatchOutcome> PostAsync(BauCuaBetBatch batch, CancellationToken cancellationToken)
        {
            lock (_lock)
            {
                _mostInFlight = Math.Max(_mostInFlight, ++_inFlight);
            }

            try
            {
                _posted.Enqueue(batch);
                var attempt = _posted.Count(sent => sent.Key == batch.Key);
                if (HoldFirst && _entered.TrySetResult())
                {
                    await _release.Task.WaitAsync(cancellationToken);
                }

                if (Failing?.Invoke(batch, attempt) is { } failure)
                {
                    if (failure is LedgerOutcomeUnknownException { Cause: UnknownOutcomeCause.CommitUnanswered } && UnknownApplies)
                    {
                        Apply(batch);
                    }

                    throw failure;
                }

                Apply(batch);
                return Answer?.Invoke(batch) ?? Answered(batch, BauCuaBetFate.Taken);
            }
            finally
            {
                lock (_lock)
                {
                    _inFlight--;
                }
            }
        }

        public Task<BauCuaBetBatchOutcome?> FateAsync(BauCuaBetBatch batch, CancellationToken cancellationToken)
        {
            var open = RoundOpen;
            _fates.Enqueue(!open);
            return Task.FromResult<BauCuaBetBatchOutcome?>(open ? null : _applied.Contains(batch.Key) ? Answered(batch, BauCuaBetFate.Taken) : NotInRound(batch));
        }

        private void Apply(BauCuaBetBatch batch)
        {
            if (!_applied.Contains(batch.Key))
            {
                _applied.Enqueue(batch.Key);
            }
        }
    }
}
