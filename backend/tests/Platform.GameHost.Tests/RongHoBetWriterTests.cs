using Games.RongHo;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Ledger;
using Platform.GameHost.Games.RongHo;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.RongHo;

namespace Platform.GameHost.Tests;

/// <summary>Rồng Hổ's bet writer against a store the test scripts: one key per batch whatever its resends, fates read, never twice.</summary>
public sealed class RongHoBetWriterTests
{
    /// <summary>A writer that never answers fails the test here, not by hanging the run.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly IReadOnlyDictionary<int, long> Held = new Dictionary<int, long> { [3] = 1_000 };

    [Fact]
    public async Task A_request_gets_the_answer_of_its_batch()
    {
        var posted = new List<RongHoBetBatch>();
        await using var writer = await StartAsync(
            (batch, _) =>
            {
                posted.Add(batch);
                return Task.FromResult(Answer(batch, RongHoBetFate.Taken));
            },
            NoFate);

        var placement = await writer.PlaceAsync(7, Request(1)).WaitAsync(Patience, Ct);

        Assert.Equal(RongHoBetFate.Taken, placement.Answer!.Fate);
        Assert.Equal(Held, placement.Answer.Stakes);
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
                    ? throw new LedgerUnavailableException(IdempotencyKey.From("rh:bet:x"), new TimeoutException())
                    : Task.FromResult(Answer(batch, RongHoBetFate.Taken));
            },
            NoFate);

        var placement = await writer.PlaceAsync(7, Request(1)).WaitAsync(Patience, Ct);

        Assert.Equal(RongHoBetFate.Taken, placement.Answer!.Fate);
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
                throw new LedgerOutcomeUnknownException(IdempotencyKey.From("rh:bet:x"), new TimeoutException());
            },
            (batch, _) =>
            {
                fates++;
                return Task.FromResult<RongHoBetBatchOutcome?>(Answer(batch, RongHoBetFate.Taken));
            });

        var placement = await writer.PlaceAsync(7, Request(1)).WaitAsync(Patience, Ct);

        Assert.Equal(RongHoBetFate.Taken, placement.Answer!.Fate);
        Assert.True(placement.AfterItsRound);
        Assert.Equal(1, posts);
        Assert.Equal(1, fates);
    }

    [Fact]
    public async Task A_failure_that_will_not_pass_on_a_batch_nothing_of_which_can_be_applied_answers_busy()
    {
        await using var writer = await StartAsync((_, _) => throw new InvalidOperationException("a bug"), NoFate);

        var placement = await writer.PlaceAsync(7, Request(1)).WaitAsync(Patience, Ct);

        Assert.Null(placement.Answer);
        Assert.False(placement.MayBeTaken);
        Assert.Equal("busy", placement.Outcome);
    }

    [Fact]
    public async Task The_same_request_sent_twice_into_one_batch_is_posted_once_and_both_get_its_answer()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var posted = new List<RongHoBetBatch>();
        await using var writer = await StartAsync(
            async (batch, _) =>
            {
                posted.Add(batch);
                if (posted.Count == 1)
                {
                    entered.SetResult();
                    // The first batch holds the writer while the next requests queue behind it.
                    await release.Task;
                }

                return Answer(batch, RongHoBetFate.Taken);
            },
            NoFate);

        var blocker = writer.PlaceAsync(7, Request(1, player: 9));
        await entered.Task.WaitAsync(Patience, Ct);
        var first = writer.PlaceAsync(7, Request(5));
        var again = writer.PlaceAsync(7, Request(5));
        release.SetResult();

        await blocker.WaitAsync(Patience, Ct);
        Assert.Equal(RongHoBetFate.Taken, (await first).Answer!.Fate);
        Assert.Equal(RongHoBetFate.Taken, (await again).Answer!.Fate);
        Assert.Equal(2, posted.Count);
        Assert.Single(posted[1].Requests);
    }

    [Fact]
    public async Task Another_request_under_the_same_number_in_one_batch_is_refused_never_given_the_first_ones_answer()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var posted = new List<RongHoBetBatch>();
        await using var writer = await StartAsync(
            async (batch, _) =>
            {
                posted.Add(batch);
                if (posted.Count == 1)
                {
                    entered.SetResult();
                    await release.Task;
                }

                return Answer(batch, RongHoBetFate.Taken);
            },
            NoFate);

        var blocker = writer.PlaceAsync(7, Request(1, player: 9));
        await entered.Task.WaitAsync(Patience, Ct);
        var first = writer.PlaceAsync(7, Request(5));
        var other = writer.PlaceAsync(7, new BetRequest(Guid.NewGuid(), 101, 1, 5, [new BetStake(4, 1_000)]));
        release.SetResult();

        await Task.WhenAll(blocker, first, other).WaitAsync(Patience, Ct);
        Assert.Equal(RongHoBetFate.Taken, (await first).Answer!.Fate);
        Assert.Equal((RongHoBetFate.Refused, (BetRefusal?)BetRefusal.Malformed), ((await other).Answer!.Fate, (await other).Answer!.Refusal));
        Assert.Single(posted[1].Requests);
    }

    [Fact]
    public async Task Requests_of_another_round_start_the_next_batch()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var posted = new List<RongHoBetBatch>();
        await using var writer = await StartAsync(
            async (batch, _) =>
            {
                posted.Add(batch);
                if (posted.Count == 1)
                {
                    entered.SetResult();
                    await release.Task;
                }

                return Answer(batch, RongHoBetFate.Taken);
            },
            NoFate);

        var blocker = writer.PlaceAsync(7, Request(1, player: 9));
        await entered.Task.WaitAsync(Patience, Ct);
        var mine = writer.PlaceAsync(7, Request(2));
        var next = writer.PlaceAsync(8, Request(1));
        release.SetResult();
        await Task.WhenAll(blocker, mine, next).WaitAsync(Patience, Ct);

        Assert.Equal([7, 7, 8], posted.Select(batch => batch.RoundId));
        Assert.Equal([1, 1, 1], posted.Select(batch => batch.Requests.Count));
    }

    [Fact]
    public async Task A_request_naming_one_of_its_socket_answered_refused_or_busy_is_refused_unposted_and_one_naming_it_too()
    {
        var socket = Guid.NewGuid();
        var posted = new List<RongHoBetBatch>();
        await using var writer = await StartAsync(
            (batch, _) =>
            {
                posted.Add(batch);
                return batch.Requests[0].Index switch
                {
                    1 => Task.FromResult(Refused(batch, BetRefusal.BelowMinimum)),
                    6 => throw new InvalidOperationException("a bug: the batch is answered busy"),
                    _ => Task.FromResult(Answer(batch, RongHoBetFate.Taken)),
                };
            },
            NoFate);

        Assert.Equal("refused-belowminimum", (await writer.PlaceAsync(7, Request(1) with { Socket = socket }).WaitAsync(Patience, Ct)).Outcome);
        var naming = await writer.PlaceAsync(7, Request(2) with { Socket = socket, Remains = [1] }).WaitAsync(Patience, Ct);
        var namingThat = await writer.PlaceAsync(7, Request(3) with { Socket = socket, Remains = [2] }).WaitAsync(Patience, Ct);
        // Another socket's 1 is not that one; a request naming none is taken.
        var otherSocket = await writer.PlaceAsync(7, Request(4) with { Socket = Guid.NewGuid(), Remains = [1] }).WaitAsync(Patience, Ct);
        var namingNone = await writer.PlaceAsync(7, Request(5) with { Socket = socket }).WaitAsync(Patience, Ct);
        Assert.Equal("busy", (await writer.PlaceAsync(7, Request(6) with { Socket = socket }).WaitAsync(Patience, Ct)).Outcome);
        var namingBusy = await writer.PlaceAsync(7, Request(7) with { Socket = socket, Remains = [5, 6] }).WaitAsync(Patience, Ct);

        Assert.Equal(
            ["refused-namesarefusedrequest", "refused-namesarefusedrequest", "taken", "taken", "refused-namesarefusedrequest"],
            new[] { naming, namingThat, otherSocket, namingNone, namingBusy }.Select(placement => placement.Outcome));
        Assert.Equal([1L, 4, 5, 6], posted.Select(batch => batch.Requests.Single().Index));
    }

    [Fact]
    public async Task A_request_answered_taken_or_already_taken_refuses_none_naming_it()
    {
        var socket = Guid.NewGuid();
        await using var writer = await StartAsync(
            (batch, _) => Task.FromResult(Answer(batch, batch.Requests[0].Index == 2 ? RongHoBetFate.AlreadyTaken : RongHoBetFate.Taken)),
            NoFate);

        await writer.PlaceAsync(7, Request(1) with { Socket = socket }).WaitAsync(Patience, Ct);
        await writer.PlaceAsync(7, Request(2) with { Socket = socket }).WaitAsync(Patience, Ct);
        var naming = await writer.PlaceAsync(7, Request(3) with { Socket = socket, Remains = [1, 2] }).WaitAsync(Patience, Ct);

        Assert.Equal("taken", naming.Outcome);
    }

    [Fact]
    public async Task A_request_refused_before_the_writer_is_noted_for_its_round_and_the_next_round_forgets_it()
    {
        var socket = Guid.NewGuid();
        var posted = new List<RongHoBetBatch>();
        await using var writer = await StartAsync(
            (batch, _) =>
            {
                posted.Add(batch);
                return Task.FromResult(Answer(batch, RongHoBetFate.Taken));
            },
            NoFate);

        writer.NoteRefused(7, socket, 1);
        var naming = await writer.PlaceAsync(7, Request(2) with { Socket = socket, Remains = [1] }).WaitAsync(Patience, Ct);
        // The next round numbers anew: its 1 is not the last one's — and a refusal in it leaves the last round's behind.
        var nextRound = await writer.PlaceAsync(8, Request(2) with { Socket = socket, Remains = [1] }).WaitAsync(Patience, Ct);
        writer.NoteRefused(8, socket, 3);
        var stillNotThatOne = await writer.PlaceAsync(8, Request(4) with { Socket = socket, Remains = [1] }).WaitAsync(Patience, Ct);
        var namingThree = await writer.PlaceAsync(8, Request(5) with { Socket = socket, Remains = [3] }).WaitAsync(Patience, Ct);

        Assert.Equal(
            ["refused-namesarefusedrequest", "taken", "taken", "refused-namesarefusedrequest"],
            new[] { naming, nextRound, stillNotThatOne, namingThree }.Select(placement => placement.Outcome));
        Assert.Equal([(8L, 2L), (8L, 4L)], posted.Select(batch => (batch.RoundId, batch.Requests.Single().Index)));
    }

    [Fact]
    public async Task A_request_naming_one_answered_while_its_batch_formed_is_refused_and_left_out_of_it()
    {
        var socket = Guid.NewGuid();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var posted = new List<RongHoBetBatch>();
        await using var writer = await StartAsync(
            async (batch, _) =>
            {
                posted.Add(batch);
                if (posted.Count == 1)
                {
                    entered.SetResult();
                    await release.Task;
                    return Refused(batch, BetRefusal.BelowMinimum);
                }

                return Answer(batch, RongHoBetFate.Taken);
            },
            NoFate);

        // 1 in flight; behind it another player's request and 2, naming 1: 1 is refused before their batch is formed.
        var first = writer.PlaceAsync(7, Request(1) with { Socket = socket });
        await entered.Task.WaitAsync(Patience, Ct);
        var other = writer.PlaceAsync(7, Request(1, player: 9));
        var naming = writer.PlaceAsync(7, Request(2) with { Socket = socket, Remains = [1] });
        release.SetResult();
        await Task.WhenAll(first, other, naming).WaitAsync(Patience, Ct);

        Assert.Equal(["refused-belowminimum", "taken", "refused-namesarefusedrequest"], new[] { (await first).Outcome, (await other).Outcome, (await naming).Outcome });
        Assert.Equal([9L], posted[1].Requests.Select(request => request.PlayerId));
    }

    [Fact]
    public async Task A_request_answered_busy_by_a_full_queue_refuses_one_naming_it()
    {
        var socket = Guid.NewGuid();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var writer = await StartAsync(
            async (batch, _) =>
            {
                if (entered.TrySetResult())
                {
                    await release.Task;
                }

                return Answer(batch, RongHoBetFate.Taken);
            },
            NoFate);

        var blocker = writer.PlaceAsync(7, Request(1, player: 9));
        await entered.Task.WaitAsync(Patience, Ct);
        var queued = Enumerable.Range(0, RongHoBetWriter.Capacity).Select(i => writer.PlaceAsync(7, Request(1, player: 1_000 + i))).ToList();
        var busy = await writer.PlaceAsync(7, Request(1) with { Socket = socket }).WaitAsync(Patience, Ct);
        release.SetResult();
        // Once the queue has room again.
        await Task.WhenAll([blocker, .. queued]).WaitAsync(Patience, Ct);
        var naming = await writer.PlaceAsync(7, Request(2) with { Socket = socket, Remains = [1] }).WaitAsync(Patience, Ct);

        Assert.Equal(("busy", "refused-namesarefusedrequest"), (busy.Outcome, naming.Outcome));
    }

    [Fact]
    public async Task A_request_of_another_socket_under_a_number_in_the_batch_is_decided_in_the_next_one_on_its_own()
    {
        // Two tabs of player 1 number on their own. Tab A's 5, the same stakes as tab B's 5, must not take B's answer: its
        // 6 names it in its remains, and B's refusal is nothing the rules of that batch would know of.
        var tabA = Guid.NewGuid();
        var tabB = Guid.NewGuid();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var posted = new List<RongHoBetBatch>();
        await using var writer = await StartAsync(
            async (batch, _) =>
            {
                posted.Add(batch);
                if (posted.Count == 1)
                {
                    entered.SetResult();
                    await release.Task;
                }

                return new RongHoBetBatchOutcome(batch.Requests.ToDictionary(
                    r => r.RequestId,
                    r => r.Socket == tabB
                        ? new RongHoBetAnswer(RongHoBetFate.Refused, BetRefusal.SessionEnded, new Dictionary<int, long>(), 9_000)
                        : new RongHoBetAnswer(RongHoBetFate.Taken, null, Held, 9_000)));
            },
            NoFate);

        var blocker = writer.PlaceAsync(7, Request(1, player: 9));
        await entered.Task.WaitAsync(Patience, Ct);
        var fromB = writer.PlaceAsync(7, Request(5) with { Socket = tabB });
        var fromA = writer.PlaceAsync(7, Request(5) with { Socket = tabA });
        var namingIt = writer.PlaceAsync(7, Request(6) with { Socket = tabA, Remains = [5] });
        release.SetResult();
        await Task.WhenAll(blocker, fromB, fromA, namingIt).WaitAsync(Patience, Ct);

        Assert.Equal(["refused-sessionended", "taken", "taken"], new[] { (await fromB).Outcome, (await fromA).Outcome, (await namingIt).Outcome });
        Assert.Equal([[tabB], [tabA, tabA]], posted.Skip(1).Select(batch => batch.Requests.Select(r => r.Socket).ToArray()));
    }

    [Fact]
    public async Task Another_tabs_request_under_a_number_in_the_batch_waits_with_its_sockets_later_ones_and_the_batch_fills_on()
    {
        // Tab B's 5 meets tab A's 5 in a batch. B's 5 and B's 6, which names it, wait for the next batch, in their order: B's 6
        // is never posted before B's 5. The batch takes everybody else's meanwhile, A's 7 among them: two tabs sending the
        // same numbers never cut it short.
        var tabA = Guid.NewGuid();
        var tabB = Guid.NewGuid();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var posted = new List<RongHoBetBatch>();
        await using var writer = await StartAsync(
            async (batch, _) =>
            {
                posted.Add(batch);
                if (posted.Count == 1)
                {
                    entered.SetResult();
                    await release.Task;
                }

                return new RongHoBetBatchOutcome(batch.Requests.ToDictionary(
                    r => r.RequestId,
                    r => r.Socket == tabB
                        ? new RongHoBetAnswer(RongHoBetFate.Refused, BetRefusal.SessionEnded, new Dictionary<int, long>(), 9_000)
                        : new RongHoBetAnswer(RongHoBetFate.Taken, null, Held, 9_000)));
            },
            NoFate);

        var blocker = writer.PlaceAsync(7, Request(1, player: 9));
        await entered.Task.WaitAsync(Patience, Ct);
        var fromA = writer.PlaceAsync(7, Request(5) with { Socket = tabA });
        var fromB = writer.PlaceAsync(7, Request(5) with { Socket = tabB });
        var namingB = writer.PlaceAsync(7, Request(6) with { Socket = tabB, Remains = [5] });
        var another = writer.PlaceAsync(7, Request(1, player: 2));
        var nextOfA = writer.PlaceAsync(7, Request(7) with { Socket = tabA });
        release.SetResult();
        await blocker.WaitAsync(Patience, Ct);
        var placements = await Task.WhenAll(fromA, fromB, namingB, another, nextOfA).WaitAsync(Patience, Ct);

        Assert.Equal(["taken", "refused-sessionended", "refused-sessionended", "taken", "taken"], placements.Select(placement => placement.Outcome));
        Assert.Equal(
            [[(1L, 5L, tabA), (2, 1, null), (1, 7, tabA)], [(1, 5, tabB), (1, 6, tabB)]],
            posted.Skip(1).Select(batch => batch.Requests.Select(r => (r.PlayerId, r.Index, r.Socket)).ToArray()));
    }

    [Fact]
    public async Task Requests_set_aside_go_before_those_a_full_batch_never_reached_every_sockets_in_its_order()
    {
        // Tabs A, B and C of player 1 each send a 5, B and C more behind it. The first batch takes A's 5 and sets B's and C's
        // aside, tails and all; the next starts with B's 5, sets C's 5 aside again and fills up with B's tail before it
        // reaches the rest of what waits — which C's 5 must still come before.
        var tabA = Guid.NewGuid();
        var tabB = Guid.NewGuid();
        var tabC = Guid.NewGuid();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var posted = new List<RongHoBetBatch>();
        await using var writer = await StartAsync(
            async (batch, _) =>
            {
                posted.Add(batch);
                if (posted.Count == 1)
                {
                    entered.SetResult();
                    await release.Task;
                }

                return Answer(batch, RongHoBetFate.Taken);
            },
            NoFate);

        var blocker = writer.PlaceAsync(7, Request(1, player: 9));
        await entered.Task.WaitAsync(Patience, Ct);
        List<Task<RongHoBetPlacement>> placed =
        [
            writer.PlaceAsync(7, Request(5) with { Socket = tabA }),
            writer.PlaceAsync(7, Request(5) with { Socket = tabB }),
            writer.PlaceAsync(7, Request(5) with { Socket = tabC }),
            .. Enumerable.Range(6, RongHoBetWriter.MaxBatch).Select(index => writer.PlaceAsync(7, Request(index) with { Socket = tabB })),
            writer.PlaceAsync(7, Request(6) with { Socket = tabC, Remains = [5] }),
        ];
        release.SetResult();
        await Task.WhenAll([blocker, .. placed]).WaitAsync(Patience, Ct);

        Assert.Equal(RongHoBetWriter.MaxBatch, posted[2].Requests.Count);
        foreach (var tab in new[] { tabA, tabB, tabC })
        {
            var indexes = posted.SelectMany(batch => batch.Requests).Where(r => r.Socket == tab).Select(r => r.Index).ToList();
            Assert.Equal(indexes.Order(), indexes);
        }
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
                if (++posts == 1)
                {
                    entered.SetResult();
                    await release.Task;
                    return Answer(batch, RongHoBetFate.Taken);
                }

                // The batch holding tab A's 5 is in flight when the writer stops; tab B's 5 waits behind it.
                second.SetResult();
                await Task.Delay(Timeout.Infinite, token);
                return Answer(batch, RongHoBetFate.Taken);
            },
            NoFate);

        var blocker = writer.PlaceAsync(7, Request(1, player: 9));
        await entered.Task.WaitAsync(Patience, Ct);
        var fromA = writer.PlaceAsync(7, Request(5) with { Socket = Guid.NewGuid() });
        var fromB = writer.PlaceAsync(7, Request(5) with { Socket = Guid.NewGuid() });
        release.SetResult();
        await second.Task.WaitAsync(Patience, Ct);
        await writer.DisposeAsync();

        Assert.Equal(("busy", "busy"), ((await fromA.WaitAsync(Patience, Ct)).Outcome, (await fromB.WaitAsync(Patience, Ct)).Outcome));
        await blocker.WaitAsync(Patience, Ct);
    }

    [Fact]
    public async Task A_copy_of_a_request_answered_not_taken_is_refused_unposted_and_one_of_a_request_taken_is_posted()
    {
        // The client resends a command it has no ack for — the same idx, the same remains: answered refused, its copy
        // must never be taken (the client took its chips back); answered taken, the store answers its copy.
        var socket = Guid.NewGuid();
        var posted = new List<RongHoBetBatch>();
        await using var writer = await StartAsync(
            (batch, _) =>
            {
                posted.Add(batch);
                return Task.FromResult(batch.Requests[0].Index == 20 && posted.Count == 1
                    ? Refused(batch, BetRefusal.InsufficientFunds)
                    : Answer(batch, RongHoBetFate.Taken));
            },
            NoFate);

        var refused = Request(20) with { Socket = socket, Remains = [19] };
        Assert.Equal("refused-insufficientfunds", (await writer.PlaceAsync(7, refused).WaitAsync(Patience, Ct)).Outcome);
        var itsCopy = await writer.PlaceAsync(7, refused with { RequestId = Guid.NewGuid() }).WaitAsync(Patience, Ct);
        var taken = Request(21) with { Socket = socket };
        Assert.Equal("taken", (await writer.PlaceAsync(7, taken).WaitAsync(Patience, Ct)).Outcome);
        var takenCopy = await writer.PlaceAsync(7, taken with { RequestId = Guid.NewGuid() }).WaitAsync(Patience, Ct);

        Assert.Equal(("refused-namesarefusedrequest", "taken"), (itsCopy.Outcome, takenCopy.Outcome));
        Assert.Equal([20L, 21, 21], posted.Select(batch => batch.Requests.Single().Index));
    }

    private static readonly Func<RongHoBetBatch, CancellationToken, Task<RongHoBetBatchOutcome?>> NoFate =
        (_, _) => Task.FromResult<RongHoBetBatchOutcome?>(null);

    private static BetRequest Request(long index, long player = 1) =>
        new(Guid.NewGuid(), 100 + player, player, index, [new BetStake(3, 1_000)]);

    private static RongHoBetBatchOutcome Answer(RongHoBetBatch batch, RongHoBetFate fate) =>
        new(batch.Requests.ToDictionary(r => r.RequestId, _ => new RongHoBetAnswer(fate, null, Held, 9_000)));

    private static RongHoBetBatchOutcome Refused(RongHoBetBatch batch, BetRefusal refusal) =>
        new(batch.Requests.ToDictionary(r => r.RequestId, _ => new RongHoBetAnswer(RongHoBetFate.Refused, refusal, new Dictionary<int, long>(), 9_000)));

    private static async Task<RongHoBetWriter> StartAsync(
        Func<RongHoBetBatch, CancellationToken, Task<RongHoBetBatchOutcome>> post,
        Func<RongHoBetBatch, CancellationToken, Task<RongHoBetBatchOutcome?>> fate)
    {
        var writer = new RongHoBetWriter(post, fate, RetryJitter.None, TimeProvider.System, RongHoMetrics.Unread, NullLogger.Instance);
        await writer.StartAsync(Ct);
        return writer;
    }
}
