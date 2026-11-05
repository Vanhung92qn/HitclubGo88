using Games.Xeng;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Xeng;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Xeng;

namespace Platform.GameHost.Tests;

/// <summary>
/// Xèng's bet writer against a store the test scripts (docs/THIET-KE-XENG.md §4.5): one key per batch whatever its resends, fates read, never twice — and the
/// request known by its (player, command id), Xèng's client numbering none.
/// </summary>
public sealed class XengBetWriterTests
{
    /// <summary>A writer that never answers fails the test here, not by hanging the run.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static readonly IReadOnlyDictionary<int, long> Held = new Dictionary<int, long> { [7] = 1_000 };

    private static readonly Func<XengBetBatch, CancellationToken, Task<XengBetBatchOutcome?>> NoFate =
        (_, _) => Task.FromResult<XengBetBatchOutcome?>(null);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_request_gets_the_answer_of_its_batch()
    {
        var posted = new List<XengBetBatch>();
        await using var writer = await StartAsync(
            (batch, _) =>
            {
                posted.Add(batch);
                return Task.FromResult(Answer(batch, XengBetFate.Taken));
            },
            NoFate);

        var placement = await writer.PlaceAsync(7, Request("c-1")).WaitAsync(Patience, Ct);

        Assert.Equal(XengBetFate.Taken, placement.Answer!.Fate);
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
                    ? throw new LedgerUnavailableException(IdempotencyKey.From("xg:bet:x"), new TimeoutException())
                    : Task.FromResult(Answer(batch, XengBetFate.Taken));
            },
            NoFate);

        var placement = await writer.PlaceAsync(7, Request("c-1")).WaitAsync(Patience, Ct);

        Assert.Equal(XengBetFate.Taken, placement.Answer!.Fate);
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
                throw new LedgerOutcomeUnknownException(IdempotencyKey.From("xg:bet:x"), new TimeoutException());
            },
            (batch, _) =>
            {
                fates++;
                return Task.FromResult<XengBetBatchOutcome?>(Answer(batch, XengBetFate.Taken));
            });

        var placement = await writer.PlaceAsync(7, Request("c-1")).WaitAsync(Patience, Ct);

        Assert.Equal(XengBetFate.Taken, placement.Answer!.Fate);
        Assert.True(placement.AfterItsRound);
        Assert.Equal(1, posts);
        Assert.Equal(1, fates);
    }

    [Fact]
    public async Task A_failure_that_will_not_pass_on_a_batch_nothing_of_which_can_be_applied_answers_busy()
    {
        await using var writer = await StartAsync((_, _) => throw new InvalidOperationException("a bug"), NoFate);

        var placement = await writer.PlaceAsync(7, Request("c-1")).WaitAsync(Patience, Ct);

        Assert.Null(placement.Answer);
        Assert.False(placement.MayBeTaken);
        Assert.Equal("busy", placement.Outcome);
    }

    /// <summary>🔴 The writer stops while the ledger said the batch MAY be applied: nobody here knows, and nothing may say it failed (CLAUDE.md rule 10).</summary>
    [Fact]
    public async Task A_writer_stopped_while_a_batch_may_be_applied_says_it_is_not_known()
    {
        var posted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writer = await StartAsync(
            (_, _) =>
            {
                posted.TrySetResult();
                throw new LedgerOutcomeUnknownException(IdempotencyKey.From("xg:bet:x"), new TimeoutException());
            },
            NoFate);

        var placing = writer.PlaceAsync(7, Request("c-1"));
        await posted.Task.WaitAsync(Patience, Ct);
        await writer.DisposeAsync();

        var placement = await placing.WaitAsync(Patience, Ct);
        Assert.Equal(XengBetPlacement.Unknown, placement);
        Assert.True(placement.MayBeTaken);
        Assert.Equal("unknown", placement.Outcome);
    }

    [Fact]
    public async Task A_request_while_the_writer_is_stopped_is_answered_busy()
    {
        var writer = await StartAsync((batch, _) => Task.FromResult(Answer(batch, XengBetFate.Taken)), NoFate);
        await writer.DisposeAsync();

        var placement = await writer.PlaceAsync(7, Request("c-1")).WaitAsync(Patience, Ct);

        Assert.Equal(XengBetPlacement.Busy, placement);
    }

    /// <summary>
    /// The client's network layer sends a command again under its id when its ack is late — on this socket, or on the next one after a reconnection: the same
    /// request, posted once, both answered with its answer.
    /// </summary>
    [Fact]
    public async Task The_same_request_sent_twice_into_one_batch_is_posted_once_and_both_get_its_answer()
    {
        var (writer, posted, release) = await HeldOpenAsync();
        await using (writer)
        {
            var first = writer.PlaceAsync(7, Request("c-5"));
            var again = writer.PlaceAsync(7, Request("c-5"));
            release.SetResult();

            Assert.Equal(XengBetFate.Taken, (await first.WaitAsync(Patience, Ct)).Answer!.Fate);
            Assert.Equal(XengBetFate.Taken, (await again.WaitAsync(Patience, Ct)).Answer!.Fate);
            Assert.Equal(2, posted.Count);
            Assert.Single(posted[1].Requests);
        }
    }

    [Fact]
    public async Task Another_request_under_the_same_command_id_in_one_batch_is_refused_never_given_the_first_ones_answer()
    {
        var (writer, posted, release) = await HeldOpenAsync();
        await using (writer)
        {
            var first = writer.PlaceAsync(7, Request("c-5"));
            var other = writer.PlaceAsync(7, Request("c-5", gate: 4));
            release.SetResult();

            Assert.Equal(XengBetFate.Taken, (await first.WaitAsync(Patience, Ct)).Answer!.Fate);
            var refused = (await other.WaitAsync(Patience, Ct)).Answer!;
            Assert.Equal((XengBetFate.Refused, (BetRefusal?)BetRefusal.Malformed), (refused.Fate, refused.Refusal));
            Assert.Single(posted[1].Requests);
        }
    }

    /// <summary>The identity is the player's AND the command id: two players' requests under the same id are two requests.</summary>
    [Fact]
    public async Task Two_players_under_the_same_command_id_are_two_requests_in_one_batch()
    {
        var (writer, posted, release) = await HeldOpenAsync();
        await using (writer)
        {
            var mine = writer.PlaceAsync(7, Request("c-5", player: 1));
            var theirs = writer.PlaceAsync(7, Request("c-5", player: 2));
            release.SetResult();

            await Task.WhenAll(mine, theirs).WaitAsync(Patience, Ct);
            Assert.Equal(2, posted[1].Requests.Count);
        }
    }

    [Fact]
    public async Task Requests_of_another_round_start_the_next_batch_and_keep_their_order()
    {
        var (writer, posted, release) = await HeldOpenAsync();
        await using (writer)
        {
            var mine = writer.PlaceAsync(7, Request("c-2"));
            var next = writer.PlaceAsync(8, Request("c-1"));
            var later = writer.PlaceAsync(8, Request("c-3"));
            release.SetResult();
            await Task.WhenAll(mine, next, later).WaitAsync(Patience, Ct);

            Assert.Equal([7, 7, 8], posted.Select(batch => batch.RoundId));
            Assert.Equal(["c-1", "c-3"], posted[2].Requests.Select(request => request.CommandId));
        }
    }

    /// <summary>A writer whose first batch (player 9's) is held in flight: what is placed meanwhile forms the next batch.</summary>
    private static async Task<(XengBetWriter Writer, List<XengBetBatch> Posted, TaskCompletionSource Release)> HeldOpenAsync()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var posted = new List<XengBetBatch>();
        var writer = await StartAsync(
            async (batch, _) =>
            {
                posted.Add(batch);
                if (posted.Count == 1)
                {
                    entered.SetResult();
                    await release.Task;
                }

                return Answer(batch, XengBetFate.Taken);
            },
            NoFate);
        _ = writer.PlaceAsync(7, Request("blocker", player: 9));
        await entered.Task.WaitAsync(Patience, Ct);
        return (writer, posted, release);
    }

    private static BetRequest Request(string commandId, long player = 1, int gate = 7) =>
        new(Guid.NewGuid(), 100 + player, player, commandId, [new BetStake(gate, 1_000)]);

    private static XengBetBatchOutcome Answer(XengBetBatch batch, XengBetFate fate) =>
        new(batch.Requests.ToDictionary(r => r.RequestId, _ => new XengBetAnswer(fate, null, Held, 9_000)));

    private static async Task<XengBetWriter> StartAsync(
        Func<XengBetBatch, CancellationToken, Task<XengBetBatchOutcome>> post,
        Func<XengBetBatch, CancellationToken, Task<XengBetBatchOutcome?>> fate)
    {
        var writer = new XengBetWriter(post, fate, RetryJitter.None, TimeProvider.System, XengMetrics.Unread, NullLogger.Instance);
        await writer.StartAsync(Ct);
        return writer;
    }
}
