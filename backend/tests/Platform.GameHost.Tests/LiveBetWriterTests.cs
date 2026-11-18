using System.Collections.Concurrent;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Ledger;
using Platform.Core.Live;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// The live bet writer (docs/THIET-KE-LIVE.md §5.4) against a store of the tests' own that keeps what each batch key applied, as the
/// ledger does: a batch whose outcome is not known goes again under the SAME key — never a new one, which would take its requests twice
/// (CLAUDE.md rule 10) —, a batch whose round has closed meanwhile is read back, never posted again, a failure with nothing applied is
/// answered busy, only one round's requests share a batch, and a writer stopped with a batch that may be applied says so.
/// </summary>
public sealed class LiveBetWriterTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_batch_whose_COMMIT_had_no_answer_goes_again_under_the_same_key_and_its_requests_are_taken_exactly_once()
    {
        var store = new Applied();
        var calls = 0;
        await using var writer = await StartAsync(post: (batch, token) =>
        {
            // The first COMMIT applies the batch and its answer is lost: the ledger says the outcome is not known.
            var outcome = store.Post(batch);
            return Interlocked.Increment(ref calls) == 1
                ? throw new LedgerOutcomeUnknownException(IdempotencyKey.From($"live:bet:{batch.RoundId}:{batch.Key}"), new TimeoutException("no answer to COMMIT"))
                : Task.FromResult(outcome);
        });

        var placed = await writer.PlaceAsync(7, Request()).WaitAsync(Patience, Ct);

        Assert.Equal(LiveBetFate.Taken, placed.Answer?.Fate);
        Assert.False(placed.AfterItsRound);
        Assert.Equal(1, store.Applies);
        Assert.Single(store.Keys.Distinct());
        Assert.Equal(2, store.Keys.Count);
    }

    [Fact]
    public async Task A_batch_that_may_be_applied_whose_round_has_closed_is_read_back_and_never_posted_again()
    {
        var store = new Applied();
        var posts = 0;
        var fates = 0;
        await using var writer = await StartAsync(
            post: (batch, _) =>
            {
                Interlocked.Increment(ref posts);
                store.Post(batch);
                throw new LedgerOutcomeUnknownException(IdempotencyKey.From($"live:bet:{batch.RoundId}:{batch.Key}"), new TimeoutException("no answer to COMMIT"));
            },
            fate: (batch, _) =>
            {
                Interlocked.Increment(ref fates);
                return Task.FromResult<LiveBetBatchOutcome?>(store.Post(batch));
            });

        var placed = await writer.PlaceAsync(7, Request()).WaitAsync(Patience, Ct);

        Assert.Equal(LiveBetFate.Taken, placed.Answer?.Fate);
        Assert.True(placed.AfterItsRound);
        Assert.Equal(1, posts);
        Assert.Equal(1, fates);
        Assert.Equal(1, store.Applies);
    }

    [Fact]
    public async Task A_batch_that_failed_with_nothing_applied_is_answered_busy_at_once()
    {
        var posts = 0;
        await using var writer = await StartAsync(post: (_, _) =>
        {
            Interlocked.Increment(ref posts);
            throw new InvalidOperationException("a bug");
        });

        var placed = await writer.PlaceAsync(7, Request()).WaitAsync(Patience, Ct);

        Assert.Equal(LiveBetPlacement.Busy, placed);
        Assert.Equal(1, posts);
    }

    [Fact]
    public async Task Only_one_rounds_requests_share_a_batch_each_round_in_the_order_they_came()
    {
        var gate = new TaskCompletionSource();
        var batches = new ConcurrentQueue<LiveBetBatch>();
        var store = new Applied();
        await using var writer = await StartAsync(post: async (batch, _) =>
        {
            batches.Enqueue(batch);
            // The first batch waits, so every later request queues behind it.
            await gate.Task;
            return store.Post(batch);
        });
        var first = writer.PlaceAsync(7, Request());
        await WaitForAsync(() => !batches.IsEmpty);
        var a1 = Request();
        var b1 = Request();
        var a2 = Request();
        var placing = new[] { writer.PlaceAsync(7, a1), writer.PlaceAsync(8, b1), writer.PlaceAsync(7, a2) };

        gate.SetResult();
        await Task.WhenAll([first, .. placing]).WaitAsync(Patience, Ct);

        var sent = batches.ToList();
        Assert.Equal(3, sent.Count);
        Assert.Equal(7L, sent[1].RoundId);
        Assert.Equal([a1.RequestId, a2.RequestId], sent[1].Requests.Select(r => r.RequestId));
        Assert.Equal(8L, sent[2].RoundId);
        Assert.Equal([b1.RequestId], sent[2].Requests.Select(r => r.RequestId));
    }

    [Fact]
    public async Task A_writer_stopped_while_a_batch_may_be_applied_answers_unknown_never_busy()
    {
        var posted = new TaskCompletionSource();
        var writer = await StartAsync(post: (batch, _) =>
        {
            posted.TrySetResult();
            throw new LedgerOutcomeUnknownException(IdempotencyKey.From($"live:bet:{batch.RoundId}:{batch.Key}"), new TimeoutException("no answer to COMMIT"));
        });
        var placing = writer.PlaceAsync(7, Request());
        await posted.Task.WaitAsync(Patience, Ct);

        await writer.DisposeAsync();

        Assert.Equal(LiveBetPlacement.Unknown, await placing.WaitAsync(Patience, Ct));
    }

    private static LiveBetRequest Request() => new(Guid.NewGuid(), 11, 21, [new LiveBetLine(1, 1_000)]);

    private static async Task<LiveBetWriter> StartAsync(
        Func<LiveBetBatch, CancellationToken, Task<LiveBetBatchOutcome>> post,
        Func<LiveBetBatch, CancellationToken, Task<LiveBetBatchOutcome?>>? fate = null)
    {
        var writer = new LiveBetWriter(post, fate ?? ((_, _) => Task.FromResult<LiveBetBatchOutcome?>(null)), RetryJitter.None, TimeProvider.System, NullLogger.Instance);
        await writer.StartAsync(Ct);
        return writer;
    }

    private static async Task WaitForAsync(Func<bool> done)
    {
        for (var waited = 0; !done(); waited += 10)
        {
            Assert.True(waited < 10_000, "Waited 10 s.");
            await Task.Delay(10, Ct);
        }
    }

    /// <summary>What a ledger keeps: a batch key applies once, and a key sent again reads back what it applied.</summary>
    private sealed class Applied
    {
        private readonly ConcurrentDictionary<string, LiveBetBatchOutcome> _applied = new();
        private readonly ConcurrentQueue<string> _keys = new();
        private int _applies;

        public int Applies => Volatile.Read(ref _applies);

        public IReadOnlyList<string> Keys => [.. _keys];

        public LiveBetBatchOutcome Post(LiveBetBatch batch)
        {
            _keys.Enqueue(batch.Key);
            return _applied.GetOrAdd(batch.Key, _ =>
            {
                Interlocked.Increment(ref _applies);
                return new LiveBetBatchOutcome(batch.Requests.ToDictionary(
                    r => r.RequestId,
                    _ => new LiveBetAnswer(LiveBetFate.Taken, null, new Dictionary<short, long>(), 0)));
            });
        }
    }
}
