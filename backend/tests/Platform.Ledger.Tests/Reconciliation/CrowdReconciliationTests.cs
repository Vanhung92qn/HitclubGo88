using Games.TaiXiu;
using Microsoft.Extensions.Options;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Classic;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// The reconciler's check of the Tài Xỉu crowd (P7c §6.2, <see cref="ReconciliationCheck.CrowdShownAsItBet"/>): a round whose
/// pool bets are each the chunk stored for them is clean; a pool's bet without its chunk, or a chunk that is not its bet, is
/// reported — naming the round — as a check about what players see, which does not hold up a compaction.
/// </summary>
public sealed class CrowdReconciliationTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 10, 14, 1, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_round_whose_pool_bets_are_their_chunks_reconciles_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, round, pools, players) = await RoundWithPoolsAsync(db);
        var chunk = await new TaiXiuClassicCrowdStore(db.App).WriteChunkAsync(round.Id, pools, Side.Tai, 1_000_000_000, _ => Shares(50_000, 20_000), Now, Ct);
        await BetAsync(world, round.Id, players.Tai, Side.Tai, chunk!.RequestId, chunk.Amount);
        // A chunk whose bet never landed is not a break: it is simply never shown.
        await new TaiXiuClassicCrowdStore(db.App).WriteChunkAsync(round.Id, pools, Side.Xiu, 1_000_000_000, _ => Shares(10_000), Now, Ct);

        var report = await CreateReconciler(db).RunAsync(Ct);

        Assert.DoesNotContain(report.Violations, v => v.Check == ReconciliationCheck.CrowdShownAsItBet);
    }

    [Fact]
    public async Task A_pool_bet_without_its_chunk_or_a_chunk_that_is_not_its_bet_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, round, pools, players) = await RoundWithPoolsAsync(db);
        var store = new TaiXiuClassicCrowdStore(db.App);
        await BetAsync(world, round.Id, players.Xiu, Side.Xiu, Guid.NewGuid(), 30_000); // no chunk
        var chunk = await store.WriteChunkAsync(round.Id, pools, Side.Tai, 1_000_000_000, _ => Shares(50_000), Now, Ct);
        await BetAsync(world, round.Id, players.Tai, Side.Tai, chunk!.RequestId, 60_000); // not its shares

        var report = await CreateReconciler(db).RunAsync(Ct);

        var violation = Assert.Single(report.Violations, v => v.Check == ReconciliationCheck.CrowdShownAsItBet);
        Assert.Equal(round.Id, violation.Subject);
        Assert.Contains("2 crowd bet(s)", violation.Detail, StringComparison.Ordinal);
        Assert.True(ReconciliationChecks.IsOperational(ReconciliationCheck.CrowdShownAsItBet));
    }

    /// <summary>
    /// Only the rounds opened in the last two hours are read: what a round shows never changes once it has ended, so a round
    /// was checked for good while it was recent — and a run reads hours of rows, not 30 days of them. Two hours before the last run
    /// that completed, which here is five minutes old, as the worker's runs go (step M5b: ReconciliationWindowTests).
    /// </summary>
    [Fact]
    public async Task A_round_opened_before_the_window_is_not_read_again()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await ReconcileRunRows.CompletedAsync(db, "5 minutes");
        var (world, round, _, players) = await RoundWithPoolsAsync(db);
        await BetAsync(world, round.Id, players.Xiu, Side.Xiu, Guid.NewGuid(), 30_000); // no chunk
        await using (var connection = await db.Admin.OpenConnectionAsync(Ct))
        await using (var transaction = await connection.BeginTransactionAsync(Ct))
        {
            await using (var replica = new Npgsql.NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var age = new Npgsql.NpgsqlCommand(
                $"UPDATE game.round SET opens_at = opens_at - interval '3 hours', closes_at = closes_at - interval '3 hours' WHERE id = {round.Id}", connection, transaction))
            {
                Assert.Equal(1, await age.ExecuteNonQueryAsync(Ct));
            }

            await transaction.CommitAsync(Ct);
        }

        var report = await CreateReconciler(db).RunAsync(Ct);

        Assert.DoesNotContain(report.Violations, v => v.Check == ReconciliationCheck.CrowdShownAsItBet);
    }

    private static CrowdShares Shares(params long[] amounts) => new([.. amounts.Select((_, i) => 900L + i)], amounts);

    internal static async Task BetAsync(TaiXiuWorld world, long roundId, TestPlayer pool, Side side, Guid request, long amount) =>
        Assert.Empty((await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(roundId, new BetRequest(request, pool.LoginId, pool.Id, side, amount)), Ct)).Refused);

    internal static async Task<(TaiXiuWorld World, Platform.Infrastructure.Games.TaiXiu.RoundRecord Round, CrowdPools Pools, (TestPlayer Tai, TestPlayer Xiu) Players)> RoundWithPoolsAsync(TestDatabase db)
    {
        var world = new TaiXiuWorld(db);
        var tai = await world.PlayerAsync(10_000_000, Ct);
        var xiu = await world.PlayerAsync(10_000_000, Ct);
        await using (var crowd = db.Admin.CreateCommand($"UPDATE identity.player SET kind = 3 WHERE id IN ({tai.Id}, {xiu.Id})"))
        {
            Assert.Equal(2, await crowd.ExecuteNonQueryAsync(Ct));
        }

        await using (var pools = db.App.CreateCommand($"INSERT INTO game.crowd_pool (game_id, side, player_id) VALUES (100, 1, {tai.Id}), (100, 2, {xiu.Id})"))
        {
            Assert.Equal(2, await pools.ExecuteNonQueryAsync(Ct));
        }

        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        return (world, round, new CrowdPools(new CrowdPool(tai.Id, tai.LoginId), new CrowdPool(xiu.Id, xiu.LoginId)), (tai, xiu));
    }

    private static LedgerReconciler CreateReconciler(TestDatabase db) =>
        // A threshold no test reaches: no relay runs here, and the outbox fills with the rounds' balance changes.
        new(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }), new RecordingLogger<LedgerReconciler>());
}
