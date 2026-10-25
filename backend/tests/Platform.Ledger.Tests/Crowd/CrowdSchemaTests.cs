using Npgsql;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Crowd;

/// <summary>
/// The crowd tier's schema (P7c, V019; docs/THIET-KE-P7C.md §14.1): the owner's numbers as Tài Xỉu's starting settings, the
/// bounds no setting may leave, a pool that is a crowd player, a chunk's shares that add up to something, and chunks the
/// runtime role can write once and never rewrite.
/// </summary>
public sealed class CrowdSchemaTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Tai_Xius_crowd_starts_off_with_the_owners_numbers()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        await using var command = db.Admin.CreateCommand(
            """
            SELECT enabled, peak_bettors, peak_stake, cardinality(hourly_percent), hourly_percent[22], jitter_percent, chunk_ms,
                   share_max, counter_cap, counter_step_max, counter_percent, counter_quiet_ms
              FROM game.crowd_settings WHERE game_id = 100
            """);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));

        Assert.False(reader.GetBoolean(0));
        Assert.Equal(2_500, reader.GetInt32(1));
        Assert.Equal(1_000_000_000L, reader.GetInt64(2));
        Assert.Equal(24, reader.GetInt32(3));
        Assert.Equal((short)100, reader.GetInt16(4)); // 21 h, the peak (arrays count from 1)
        Assert.Equal((short)8, reader.GetInt16(5));
        Assert.Equal(2_500, reader.GetInt32(6));
        Assert.Equal(10_000_000L, reader.GetInt64(7));
        Assert.Equal(5_000_000_000L, reader.GetInt64(8)); // the owner's loss ceiling of a round
        Assert.Equal(500_000_000L, reader.GetInt64(9));
        Assert.Equal((short)40, reader.GetInt16(10));
        Assert.Equal(3_000, reader.GetInt32(11));
        Assert.False(await reader.ReadAsync(Ct));
    }

    [Theory]
    [InlineData("counter_cap = -1")]
    [InlineData("counter_cap = 100000000001")]
    [InlineData("counter_percent = 101")]
    [InlineData("chunk_ms = 100")]
    [InlineData("peak_bettors = 20001")]
    [InlineData("share_max = 1")]
    [InlineData("hourly_percent = array_fill(50::smallint, ARRAY[23])")]
    [InlineData("hourly_percent = array_fill(101::smallint, ARRAY[24])")]
    [InlineData("changed_by = ' '")]
    public async Task A_setting_out_of_its_bounds_is_refused(string assignment)
    {
        await using var db = await fixture.CreateDatabaseAsync();

        // The runtime role may change the settings (the operator's command, the admin pages later) — within the bounds only.
        await using var command = db.App.CreateCommand($"UPDATE game.crowd_settings SET {assignment} WHERE game_id = 100");
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));

        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
    }

    [Fact]
    public async Task A_setting_within_its_bounds_is_taken()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        await using var command = db.App.CreateCommand(
            "UPDATE game.crowd_settings SET enabled = true, counter_cap = 3000000000, changed_at = now(), changed_by = 'owner' WHERE game_id = 100");

        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        Assert.Equal(3_000_000_000L, await db.ScalarAsync<long>("SELECT counter_cap FROM game.crowd_settings WHERE game_id = 100"));
    }

    [Fact]
    public async Task A_pool_is_a_crowd_player_one_side_one_pool()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var person = await world.PlayerAsync(1_000, Ct);
        var tai = await CrowdPlayerAsync(world, db);
        var xiu = await CrowdPlayerAsync(world, db);

        Assert.Equal("GAM17", (await InsertPoolAsync(db, side: 1, person.Id))?.SqlState);
        Assert.Null(await InsertPoolAsync(db, side: 1, tai));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, (await InsertPoolAsync(db, side: 1, xiu))?.SqlState); // a side has one pool
        Assert.Equal(PostgresErrorCodes.UniqueViolation, (await InsertPoolAsync(db, side: 2, tai))?.SqlState); // a pool has one side
        Assert.Null(await InsertPoolAsync(db, side: 2, xiu));
    }

    [Theory]
    [InlineData("ARRAY[]::bigint[]", "ARRAY[]::bigint[]")]
    [InlineData("ARRAY[1, 2]::bigint[]", "ARRAY[10000]::bigint[]")]
    [InlineData("ARRAY[1]::bigint[]", "ARRAY[0]::bigint[]")]
    public async Task A_chunks_shares_must_be_paired_and_worth_something(string identities, string amounts)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var round = await OpenRoundAsync(db);

        var error = await InsertChunkAsync(db, round, chunkNo: 0, Guid.NewGuid(), identities, amounts);

        Assert.Equal(PostgresErrorCodes.CheckViolation, error?.SqlState);
    }

    [Fact]
    public async Task A_chunk_is_written_once_and_never_rewritten()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var round = await OpenRoundAsync(db);
        var request = Guid.NewGuid();

        Assert.Null(await InsertChunkAsync(db, round, chunkNo: 0, request, "ARRAY[7, 8]::bigint[]", "ARRAY[50000, 20000]::bigint[]"));
        // The same chunk number, or the same bet: one chunk each.
        Assert.Equal(PostgresErrorCodes.UniqueViolation, (await InsertChunkAsync(db, round, chunkNo: 0, Guid.NewGuid(), "ARRAY[7]::bigint[]", "ARRAY[1000]::bigint[]"))?.SqlState);
        Assert.Equal(PostgresErrorCodes.UniqueViolation, (await InsertChunkAsync(db, round, chunkNo: 1, request, "ARRAY[7]::bigint[]", "ARRAY[1000]::bigint[]"))?.SqlState);

        // What is shown never changes after it was written: the runtime role cannot rewrite or delete a chunk.
        foreach (var sql in new[]
                 {
                     $"UPDATE game.crowd_chunk SET amounts = ARRAY[1, 1]::bigint[] WHERE round_id = {round}",
                     $"DELETE FROM game.crowd_chunk WHERE round_id = {round}",
                 })
        {
            await using var command = db.App.CreateCommand(sql);
            var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        }
    }

    private static async Task<long> CrowdPlayerAsync(TaiXiuWorld world, TestDatabase db)
    {
        var player = await world.PlayerAsync(1_000, Ct);
        await using var crowd = db.Admin.CreateCommand($"UPDATE identity.player SET kind = 3 WHERE id = {player.Id}");
        Assert.Equal(1, await crowd.ExecuteNonQueryAsync(Ct));
        return player.Id;
    }

    private static async Task<long> OpenRoundAsync(TestDatabase db)
    {
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        return (await world.OpenAsync(lease, Ct)).Id;
    }

    private static async Task<PostgresException?> InsertPoolAsync(TestDatabase db, short side, long player)
    {
        await using var command = db.App.CreateCommand($"INSERT INTO game.crowd_pool (game_id, side, player_id) VALUES (100, {side}, {player})");
        try
        {
            await command.ExecuteNonQueryAsync(Ct);
            return null;
        }
        catch (PostgresException ex)
        {
            return ex;
        }
    }

    private static async Task<PostgresException?> InsertChunkAsync(TestDatabase db, long round, int chunkNo, Guid request, string identities, string amounts)
    {
        await using var command = db.App.CreateCommand(
            $"""
            INSERT INTO game.crowd_chunk (round_id, side, chunk_no, request_id, identity_ids, amounts, created_at)
            VALUES ({round}, 1, {chunkNo}, '{request}', {identities}, {amounts}, now())
            """);
        try
        {
            await command.ExecuteNonQueryAsync(Ct);
            return null;
        }
        catch (PostgresException ex)
        {
            return ex;
        }
    }
}
