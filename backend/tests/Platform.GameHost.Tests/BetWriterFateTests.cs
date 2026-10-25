using Games.TaiXiu;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Ledger;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// The bet writer over the real store and PostgreSQL, for the one thing <see cref="BetWriterTests"/> takes on trust: that
/// the fate the store READS of a batch whose COMMIT had no answer is what the round really holds (review P5.6 round 2,
/// M2-1). The lost answer is made at the store's edge — the batch posted for real, or not at all, and "outcome unknown"
/// thrown in place of its answer; that the ledger itself reports a COMMIT without an answer that way is the ledger's
/// tests' (CrashInjectionTests, TaiXiuRaceTests). The writer's pauses run on a clock the test moves.
/// </summary>
public sealed class BetWriterFateTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private static readonly Dice Thirteen = new(2, 5, 6);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// A bet whose batch got no answer to its COMMIT, and whose round closes before the batch can be sent again. The
    /// writer reads the round: a bet that is in it is answered taken, with its receipt; one that is not, not taken — and
    /// the player's coins are where that answer says. The batch is not posted again, in either case.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_bet_whose_commit_had_no_answer_is_answered_from_what_its_closed_round_holds(bool committed)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.PlayerAsync(10_000, Ct);
        var clock = new StagedClock(DateTimeOffset.UtcNow);
        var posts = 0;
        var fates = 0;
        await using var writer = new BetWriter(
            async (batch, stop) =>
            {
                if (Interlocked.Increment(ref posts) > 1)
                {
                    return await world.Store.PostBetBatchAsync(batch, stop);
                }

                if (committed)
                {
                    await world.Store.PostBetBatchAsync(batch, stop);
                }

                throw new LedgerOutcomeUnknownException(IdempotencyKey.From($"tx:bet:{round.Id}:{batch.Key}"), new TimeoutException("no answer to COMMIT"));
            },
            (batch, stop) =>
            {
                Interlocked.Increment(ref fates);
                return world.Store.ReadBetBatchFateAsync(batch, stop);
            },
            RetryJitter.None,
            clock,
            TaiXiuMetrics.Unread,
            NullLogger.Instance);
        await writer.StartAsync(Ct);

        var bet = writer.PlaceAsync(round.Id, TaiXiuWorld.Bet(player, Side.Tai, 4_000));
        // In its pause after the COMMIT without an answer; the round closes meanwhile.
        await clock.AsleepAsync(1);
        Assert.False(bet.IsCompleted);
        await world.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        clock.Advance(TimeSpan.FromSeconds(0.5));

        var placed = await bet.WaitAsync(Patience, Ct);

        if (committed)
        {
            Assert.Equal(new BetReceipt(4_000, 4_000, 1), placed.Receipt);
        }
        else
        {
            Assert.Equal(BetPlacement.Busy, placed);
        }

        Assert.Equal(1, Volatile.Read(ref posts));
        Assert.Equal(1, Volatile.Read(ref fates));
        Assert.Equal(committed ? 6_000 : 10_000, await world.BalanceAsync(player.Main, Ct));
        // Not committed, the round has no escrow account at all: nothing was ever put in one.
        Assert.Equal(committed ? 4_000 : null, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(committed ? 1 : 0, await db.ScalarAsync<long>($"SELECT count(*) FROM game.bet WHERE round_id = {round.Id}"));
    }

    /// <summary>
    /// The same batch while its round is still OPEN: the fate is not sealed, the batch is sent again under its key, and
    /// the ledger answers what the first attempt did — the bet taken once, never twice.
    /// </summary>
    [Fact]
    public async Task A_bet_whose_commit_had_no_answer_is_sent_again_while_its_round_is_open_and_taken_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.PlayerAsync(10_000, Ct);
        var clock = new StagedClock(DateTimeOffset.UtcNow);
        var posts = 0;
        await using var writer = new BetWriter(
            async (batch, stop) =>
            {
                var outcome = await world.Store.PostBetBatchAsync(batch, stop);
                return Interlocked.Increment(ref posts) > 1
                    ? outcome
                    : throw new LedgerOutcomeUnknownException(IdempotencyKey.From($"tx:bet:{round.Id}:{batch.Key}"), new TimeoutException("no answer to COMMIT"));
            },
            world.Store.ReadBetBatchFateAsync,
            RetryJitter.None,
            clock,
            TaiXiuMetrics.Unread,
            NullLogger.Instance);
        await writer.StartAsync(Ct);

        var bet = writer.PlaceAsync(round.Id, TaiXiuWorld.Bet(player, Side.Tai, 4_000));
        await clock.AsleepAsync(1);
        clock.Advance(TimeSpan.FromSeconds(0.5));

        Assert.Equal(new BetReceipt(4_000, 4_000, 1), (await bet.WaitAsync(Patience, Ct)).Receipt);
        Assert.Equal(2, Volatile.Read(ref posts));
        Assert.Equal(6_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1, await db.ScalarAsync<long>($"SELECT count(*) FROM game.bet WHERE round_id = {round.Id}"));
    }
}
