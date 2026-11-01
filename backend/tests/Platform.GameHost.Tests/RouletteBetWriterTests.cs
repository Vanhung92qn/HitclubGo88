using Games.Roulette;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Roulette;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Roulette;

namespace Platform.GameHost.Tests;

/// <summary>
/// What Roulette's writer adds to Sicbo's (SicboBetWriterTests holds the rest of its shape): the cancel, in its order among the bets, alone in its transaction, sent again under
/// the same request id (CLAUDE.md rule 10), never called failed while it may be done (docs/THIET-KE-ROULETTE.md §4.6).
/// </summary>
public sealed class RouletteBetWriterTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static readonly IReadOnlyDictionary<int, long> Back = new Dictionary<int, long> { [155] = 5_000 };

    private static readonly RouletteCancelOutcome Done = new(null, Back, new Dictionary<int, long>());

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_cancel_gets_its_answer()
    {
        await using var writer = await StartAsync(cancel: (_, _) => Task.FromResult(Done));

        var placement = await writer.CancelAsync(Cancel()).WaitAsync(Patience, Ct);

        Assert.Same(Done, placement.Answer);
        Assert.False(placement.MayBeDone);
    }

    [Fact]
    public async Task A_cancel_that_failed_in_a_way_that_passes_goes_again_under_the_same_request_id()
    {
        var ids = new List<Guid>();
        await using var writer = await StartAsync(cancel: (request, _) =>
        {
            ids.Add(request.RequestId);
            return ids.Count switch
            {
                1 => throw new LedgerUnavailableException(IdempotencyKey.From("rl:cancel:x"), new TimeoutException()),
                2 => throw new LedgerOutcomeUnknownException(IdempotencyKey.From("rl:cancel:x"), new TimeoutException()),
                _ => Task.FromResult(Done),
            };
        });

        var request = Cancel();
        var placement = await writer.CancelAsync(request).WaitAsync(Patience, Ct);

        Assert.Same(Done, placement.Answer);
        Assert.Equal([request.RequestId, request.RequestId, request.RequestId], ids);
    }

    /// <summary>A failure that will not pass, with nothing applied: answered busy, which is true, and the client hears 0049.</summary>
    [Fact]
    public async Task A_cancel_that_failed_with_nothing_applied_is_answered_busy()
    {
        var attempts = 0;
        await using var writer = await StartAsync(cancel: (_, _) =>
        {
            attempts++;
            throw new InvalidOperationException("a bug");
        });

        var placement = await writer.CancelAsync(Cancel()).WaitAsync(Patience, Ct);

        Assert.Equal(RouletteCancelPlacement.Busy, placement);
        Assert.Equal(1, attempts);
    }

    /// <summary>🔴 After a COMMIT without an answer the money may be back: a later failure says nothing about that, and only an answer ends it.</summary>
    [Fact]
    public async Task A_cancel_that_may_be_done_is_asked_until_it_is_answered_whatever_fails_meanwhile()
    {
        var attempts = 0;
        await using var writer = await StartAsync(cancel: (_, _) =>
        {
            attempts++;
            return attempts switch
            {
                1 => throw new LedgerOutcomeUnknownException(IdempotencyKey.From("rl:cancel:x"), new TimeoutException()),
                2 => throw new InvalidOperationException("the second attempt broke differently"),
                _ => Task.FromResult(Done),
            };
        });

        var placement = await writer.CancelAsync(Cancel()).WaitAsync(Patience, Ct);

        Assert.Same(Done, placement.Answer);
        Assert.Equal(3, attempts);
    }

    /// <summary>🔴 Stopped with the outcome unknown, it says so: never "not done", which the client would hear as 0049 while the money may be back.</summary>
    [Fact]
    public async Task A_writer_stopped_while_a_cancel_may_be_done_says_it_is_not_known()
    {
        var writer = await StartAsync(cancel: (_, _) => throw new LedgerOutcomeUnknownException(IdempotencyKey.From("rl:cancel:x"), new TimeoutException()));
        var cancel = writer.CancelAsync(Cancel());
        await Task.Delay(50, Ct);

        await writer.DisposeAsync();

        var placement = await cancel.WaitAsync(Patience, Ct);
        Assert.Null(placement.Answer);
        Assert.True(placement.MayBeDone);
        Assert.Equal("unknown", placement.Outcome);
    }

    /// <summary>
    /// 🔴 A cancel is in its place among the bets: the bet before it is in the round when it runs, and the bet after it goes after it, in a batch of its own. Together in a batch,
    /// the cancel would run first or last whatever the client sent, and take back a later bet or miss an earlier one.
    /// </summary>
    [Fact]
    public async Task A_cancel_keeps_its_place_among_the_bets_and_closes_the_batch()
    {
        var order = new List<string>();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var writer = await StartAsync(
            post: async (batch, _) =>
            {
                await gate.Task;
                lock (order)
                {
                    order.Add("bets " + string.Join(',', batch.Requests.Select(request => request.Index)));
                }

                return new RouletteBetBatchOutcome(batch.Requests.ToDictionary(
                    request => request.RequestId,
                    _ => new RouletteBetAnswer(RouletteBetFate.Taken, null, Back, 1_000)));
            },
            cancel: (_, _) =>
            {
                lock (order)
                {
                    order.Add("cancel");
                }

                return Task.FromResult(Done);
            });

        // The first batch holds the writer while the rest queue up behind it, in the client's order.
        var first = writer.PlaceAsync(7, Request(1));
        await Task.Delay(50, Ct);
        var second = writer.PlaceAsync(7, Request(2));
        var third = writer.PlaceAsync(7, Request(3));
        var cancel = writer.CancelAsync(Cancel());
        var fourth = writer.PlaceAsync(7, Request(4));
        var fifth = writer.PlaceAsync(7, Request(5));
        gate.SetResult();

        await Task.WhenAll(first, second, third, fourth, fifth).WaitAsync(Patience, Ct);
        await cancel.WaitAsync(Patience, Ct);

        Assert.Equal(["bets 1", "bets 2,3", "cancel", "bets 4,5"], order);
    }

    /// <summary>The queue full: at once, and busy (the client hears 0049), as a bet is.</summary>
    [Fact]
    public async Task A_cancel_while_the_writer_is_stopped_is_answered_busy()
    {
        var writer = await StartAsync(cancel: (_, _) => Task.FromResult(Done));
        await writer.DisposeAsync();

        var placement = await writer.CancelAsync(Cancel()).WaitAsync(Patience, Ct);

        Assert.Equal(RouletteCancelPlacement.Busy, placement);
    }

    private static RouletteCancelRequest Cancel() => new(Guid.NewGuid(), 7, 11, 22, "c-1");

    private static BetRequest Request(long index) => new(Guid.NewGuid(), 11, 22, index, [new BetStake(155, 1_000)]) { Socket = Guid.Empty };

    private static async Task<RouletteBetWriter> StartAsync(
        Func<RouletteBetBatch, CancellationToken, Task<RouletteBetBatchOutcome>>? post = null,
        Func<RouletteCancelRequest, CancellationToken, Task<RouletteCancelOutcome>>? cancel = null)
    {
        var writer = new RouletteBetWriter(
            post ?? ((_, _) => throw new InvalidOperationException("No bet in this test.")),
            (_, _) => Task.FromResult<RouletteBetBatchOutcome?>(null),
            cancel ?? ((_, _) => throw new InvalidOperationException("No cancel in this test.")),
            RetryJitter.None,
            TimeProvider.System,
            RouletteMetrics.Unread,
            NullLogger.Instance);
        await writer.StartAsync(Ct);
        return writer;
    }
}
