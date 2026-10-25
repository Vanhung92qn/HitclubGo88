using Games.XocDia;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Ledger;
using Platform.GameHost.Games.XocDia;
using Platform.GameHost.Games.XocDia.TuLinh;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.XocDia;

namespace Platform.GameHost.Tests;

/// <summary>
/// Xóc Đĩa's bet writer against a store the test scripts: one key per batch whatever its resends, fates read, never posted
/// twice; requests of one round per batch; a player's increments both posted, in their order.
/// </summary>
public sealed class XocDiaBetWriterTests
{
    /// <summary>A writer that never answers fails the test here, not by hanging the run.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static readonly IReadOnlyDictionary<int, long> Held = new Dictionary<int, long> { [2] = 1_000 };

    private static readonly Func<XocDiaBetBatch, CancellationToken, Task<XocDiaBetBatchOutcome?>> NoFate =
        (_, _) => Task.FromResult<XocDiaBetBatchOutcome?>(null);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_request_gets_the_answer_of_its_batch()
    {
        var posted = new List<XocDiaBetBatch>();
        await using var writer = await StartAsync(
            (batch, _) =>
            {
                posted.Add(batch);
                return Task.FromResult(Answer(batch, XocDiaBetFate.Taken));
            },
            NoFate);

        var placement = await writer.PlaceAsync(7, Request()).WaitAsync(Patience, Ct);

        Assert.Equal(XocDiaBetFate.Taken, placement.Answer!.Fate);
        Assert.Equal(Held, placement.Answer.GateTotals);
        Assert.False(placement.AfterItsRound);
        Assert.Equal(7, Assert.Single(posted).RoundId);
    }

    [Fact]
    public async Task A_batch_that_failed_in_a_way_that_passes_goes_again_under_the_same_key()
    {
        var keys = new List<string>();
        await using var writer = await StartAsync(
            (batch, _) =>
            {
                keys.Add(batch.Key);
                return keys.Count == 1
                    ? throw new LedgerUnavailableException(IdempotencyKey.From("xd:bet:x"), new TimeoutException())
                    : Task.FromResult(Answer(batch, XocDiaBetFate.Taken));
            },
            NoFate);

        var placement = await writer.PlaceAsync(7, Request()).WaitAsync(Patience, Ct);

        Assert.Equal(XocDiaBetFate.Taken, placement.Answer!.Fate);
        Assert.Equal(2, keys.Count);
        Assert.Equal(keys[0], keys[1]);
    }

    [Fact]
    public async Task A_batch_that_may_be_applied_is_answered_from_its_fate_once_its_round_is_closed_never_posted_again()
    {
        var posts = 0;
        var fates = 0;
        await using var writer = await StartAsync(
            (_, _) =>
            {
                posts++;
                throw new LedgerOutcomeUnknownException(IdempotencyKey.From("xd:bet:x"), new TimeoutException());
            },
            (batch, _) =>
            {
                fates++;
                return Task.FromResult<XocDiaBetBatchOutcome?>(Answer(batch, XocDiaBetFate.Taken));
            });

        var placement = await writer.PlaceAsync(7, Request()).WaitAsync(Patience, Ct);

        Assert.Equal(XocDiaBetFate.Taken, placement.Answer!.Fate);
        Assert.True(placement.AfterItsRound);
        Assert.Equal(1, posts);
        Assert.Equal(1, fates);
    }

    [Fact]
    public async Task A_failure_that_will_not_pass_on_a_batch_nothing_of_which_can_be_applied_answers_busy()
    {
        await using var writer = await StartAsync((_, _) => throw new InvalidOperationException("a bug"), NoFate);

        var placement = await writer.PlaceAsync(7, Request()).WaitAsync(Patience, Ct);

        Assert.Null(placement.Answer);
        Assert.False(placement.MayBeTaken);
        Assert.Equal("busy", placement.Outcome);
    }

    /// <summary>A failure that will not pass, after an attempt the ledger said may be applied: asked again until its fate is read, never answered busy.</summary>
    [Fact]
    public async Task A_failure_after_a_commit_without_an_answer_never_answers_busy_and_the_fate_is_read()
    {
        var posts = 0;
        await using var writer = await StartAsync(
            (_, _) =>
            {
                if (++posts == 1)
                {
                    throw new LedgerOutcomeUnknownException(IdempotencyKey.From("xd:bet:x"), new TimeoutException());
                }

                throw new InvalidOperationException("a refusal that will not pass");
            },
            (batch, _) => Task.FromResult<XocDiaBetBatchOutcome?>(posts < 2 ? null : Answer(batch, XocDiaBetFate.Taken)));

        var placement = await writer.PlaceAsync(7, Request()).WaitAsync(Patience, Ct);

        Assert.Equal(XocDiaBetFate.Taken, placement.Answer!.Fate);
        Assert.True(placement.AfterItsRound);
    }

    [Fact]
    public async Task Requests_of_another_round_start_the_next_batch()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var posted = new List<XocDiaBetBatch>();
        await using var writer = await StartAsync(
            async (batch, _) =>
            {
                posted.Add(batch);
                if (posted.Count == 1)
                {
                    entered.SetResult();
                    await release.Task;
                }

                return Answer(batch, XocDiaBetFate.Taken);
            },
            NoFate);

        var blocker = writer.PlaceAsync(7, Request(player: 9));
        await entered.Task.WaitAsync(Patience, Ct);
        var mine = writer.PlaceAsync(7, Request());
        var next = writer.PlaceAsync(8, Request());
        var after = writer.PlaceAsync(7, Request(player: 3));
        release.SetResult();
        await Task.WhenAll(blocker, mine, next, after).WaitAsync(Patience, Ct);

        Assert.Equal([7, 7, 8, 7], posted.Select(batch => batch.RoundId));
        Assert.Equal([1, 1, 1, 1], posted.Select(batch => batch.Requests.Count));
    }

    /// <summary>
    /// The client sends increments, not totals: two SELF_BETs of a player on one gate are two requests, both posted — in one
    /// batch, in their order, each its own answer (the store charges the first first, and it counts for the second).
    /// </summary>
    [Fact]
    public async Task Two_increments_of_one_player_are_both_posted_in_their_order_each_with_its_own_answer()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var posted = new List<XocDiaBetBatch>();
        await using var writer = await StartAsync(
            async (batch, _) =>
            {
                posted.Add(batch);
                if (posted.Count == 1)
                {
                    entered.SetResult();
                    await release.Task;
                }

                return Answer(batch, XocDiaBetFate.Taken);
            },
            NoFate);

        var blocker = writer.PlaceAsync(7, Request(player: 9));
        await entered.Task.WaitAsync(Patience, Ct);
        var first = Request(amount: 1_000);
        var second = Request(amount: 5_000);
        var placements = new[] { writer.PlaceAsync(7, first), writer.PlaceAsync(7, second) };
        release.SetResult();
        await Task.WhenAll(placements.Append(blocker)).WaitAsync(Patience, Ct);

        Assert.Equal([first.RequestId, second.RequestId], posted[1].Requests.Select(request => request.RequestId));
        foreach (var placement in placements)
        {
            Assert.Equal(XocDiaBetFate.Taken, (await placement).Answer!.Fate);
        }
    }

    /// <summary>The writer stops: the queued requests answered busy (nothing of them was posted), the batch a COMMIT left unanswered unknown.</summary>
    [Fact]
    public async Task At_its_stop_the_queued_requests_are_busy_and_a_batch_that_may_be_applied_is_unknown()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writer = await StartAsync(
            (_, _) =>
            {
                entered.TrySetResult();
                throw new LedgerOutcomeUnknownException(IdempotencyKey.From("xd:bet:x"), new TimeoutException());
            },
            NoFate);

        var inFlight = writer.PlaceAsync(7, Request(player: 9));
        await entered.Task.WaitAsync(Patience, Ct);
        var queued = writer.PlaceAsync(7, Request());
        await writer.DisposeAsync();

        Assert.True((await inFlight.WaitAsync(Patience, Ct)).MayBeTaken);
        Assert.Equal("unknown", (await inFlight).Outcome);
        Assert.Equal("busy", (await queued.WaitAsync(Patience, Ct)).Outcome);
    }

    private static BetRequest Request(long player = 1, long amount = 1_000) =>
        new(Guid.NewGuid(), 100 + player, player, [new BetIncrement(2, amount)]);

    private static XocDiaBetBatchOutcome Answer(XocDiaBetBatch batch, XocDiaBetFate fate) =>
        new(batch.Requests.ToDictionary(r => r.RequestId, _ => new XocDiaBetAnswer(fate, null, Held, 9_000)));

    private static async Task<XocDiaBetWriter> StartAsync(
        Func<XocDiaBetBatch, CancellationToken, Task<XocDiaBetBatchOutcome>> post,
        Func<XocDiaBetBatch, CancellationToken, Task<XocDiaBetBatchOutcome?>> fate)
    {
        var writer = new XocDiaBetWriter(XocDiaTuLinhOptions.GameId, post, fate, RetryJitter.None, TimeProvider.System, XocDiaMetrics.Unread, NullLogger.Instance);
        await writer.StartAsync(Ct);
        return writer;
    }
}
