using Npgsql;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// A Tài Xỉu round's crowd chunks (P7c, V019's game.crowd_chunk) leave with it when it is compacted (V020): counted with its
/// game rows, recorded in its batch, deleted. Their foreign key to the round has no cascade, on purpose — a round whose
/// chunks were not counted cannot be deleted at all, and the batch fails rather than drop rows nobody counted.
/// </summary>
public sealed class CrowdCompactionTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_tai_xiu_rounds_crowd_chunks_are_counted_and_go_with_it_and_the_kept_round_keeps_its_own()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        // Written as the director writes them: through the runtime role, with the foreign key on.
        await AddChunksAsync(db, world.TaiXiuSettled, count: 2);
        await AddChunksAsync(db, world.TaiXiuNewest, count: 1);
        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        Assert.Equal(world.RoundsExpectedAfterCompaction(), await world.RoundsLeftAsync());
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());
        Assert.Equal(2L, summary.Compacted.Single(kind => kind.ReferenceKind == 2).RowsDeleted["game.crowd_chunk"]);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.crowd_chunk"));
        Assert.Equal(world.TaiXiuNewest, await db.ScalarAsync<long>("SELECT round_id FROM game.crowd_chunk"));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
    }

    private static async Task AddChunksAsync(TestDatabase db, long roundId, int count)
    {
        for (var chunk = 0; chunk < count; chunk++)
        {
            await using var insert = db.App.CreateCommand(
                """
                INSERT INTO game.crowd_chunk (round_id, side, chunk_no, request_id, identity_ids, amounts, created_at)
                VALUES ($1, 1, $2, $3, ARRAY[1, 2]::bigint[], ARRAY[10000, 20000]::bigint[], clock_timestamp())
                """);
            insert.Parameters.Add(new NpgsqlParameter { Value = roundId });
            insert.Parameters.Add(new NpgsqlParameter { Value = chunk });
            insert.Parameters.Add(new NpgsqlParameter { Value = Guid.NewGuid() });
            await insert.ExecuteNonQueryAsync(Ct);
        }
    }
}
