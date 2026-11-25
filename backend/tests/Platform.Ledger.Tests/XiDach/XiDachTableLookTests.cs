using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.XiDach;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.XiDach.XiDachWorld;

namespace Platform.Ledger.Tests.XiDach;

/// <summary>
/// The driver's look at the tables (docs/THIET-KE-VONG-DOI-DU-LIEU.md §8 #2, V501). Each table's newest round is the one the table names,
/// read by its primary key. On production a LATERAL "newest round of the table" walked the rounds of the table that always plays for every
/// other table: 104 ms and 224,371 buffers a look, five looks a second. Measured here in buffers, over as many rounds as production had.
/// </summary>
public sealed class XiDachTableLookTests(PostgresFixture fixture)
{
    private const int Rounds = 100_000;

    /// <summary>The look reads a few tables, their seats and at most one round each by key: 4 buffers measured; the walk took 10,474.</summary>
    private const long MostBuffers = 100;

    private const long Funds = 10_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_look_reads_each_tables_newest_round_in_a_few_buffers_however_many_rounds_the_table_that_always_plays_holds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XiDachWorld.CreateAsync(db, Ct);
        var always = await db.ScalarAsync<long>($"SELECT id FROM game.xidach_table WHERE game_id = {GameId} AND always_on");
        await SeedEndedRoundsAsync(db, always, Rounds);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var opened = await world.Store.OpenAsync(lease, always, Ct) ?? throw new InvalidOperationException("The round did not open.");
        await AdminAsync(db, "ANALYZE game.xidach_round, game.xidach_table, game.xidach_seat");

        var buffers = await PlanBuffers.OfAsync(
            db.App,
            XiDachRoundStore.LookAtTablesSql,
            [
                new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = GameId },
                new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = 60_000L },
            ],
            Ct);
        Assert.True(buffers < MostBuffers, $"the look touched {buffers} buffers over {Rounds} rounds of table {always} (at most {MostBuffers})");

        var look = await world.Store.LookAtTablesAsync(Ct);
        Assert.Equal(6, look.Tables.Count);
        Assert.Equal(opened, look.Tables.Single(table => table.TableId == always).RoundId);
        Assert.All(look.Tables.Where(table => table.TableId != always), table => Assert.Null(table.RoundId));
    }

    [Fact]
    public async Task Both_ways_a_round_opens_make_it_its_tables_newest_and_a_compacted_newest_reads_as_no_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XiDachWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        // The driver's way, at a public table someone sits at.
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        await world.SeatedAsync(table, Funds, Ct);
        var first = await world.Store.OpenAsync(lease, table, Ct) ?? throw new InvalidOperationException("The round did not open.");
        Assert.Equal(first, await LatestAsync(db, table));

        // Compaction deletes a table's newest round once it is 30 days old and not the game's newest (P7b, kind 23): the table's id then
        // finds nothing, and the look reads no round there.
        await AdminAsync(db, $"DELETE FROM game.xidach_round WHERE id = {first}");
        Assert.Null((await world.Store.LookAtTablesAsync(Ct)).Tables.Single(look => look.TableId == table).RoundId);

        // The owner's way at a solo table ("Ván mới").
        var (player, solo) = await world.SoloAsync(Funds, Ct);
        var next = await world.Store.OpenNextSoloAsync(solo, player.Id, Ct) ?? throw new InvalidOperationException("The solo round did not open.");
        Assert.Equal(next, await LatestAsync(db, solo));
        Assert.Equal(next, (await world.Store.LookAtTablesAsync(Ct)).Tables.Single(look => look.TableId == solo).RoundId);
    }

    [Fact]
    public async Task A_round_the_code_before_V501_opened_is_named_again_when_a_driver_takes_the_lease()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XiDachWorld.CreateAsync(db, Ct);
        var old = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        await world.SeatedAsync(table, Funds, Ct);

        // A host of the old code, still driving after the migration, opens a round: its table does not name it.
        var orphan = await XiDachBeforeV501.OpenAsync(world, old, table, Ct);
        Assert.Null(await LatestAsync(db, table));
        var seq = await SeqAsync(db, table);

        // It gives the lease up; the next driver takes it and the tables catch up — that one only, its narrators told (its seq).
        Assert.True(await world.Store.OfferLeaseAsync(old, Ct));
        Assert.NotNull(await world.Store.TryAcquireLeaseAsync("host-b", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct));
        Assert.Equal(1, await world.Store.CatchUpNewestRoundsAsync(Ct));
        Assert.Equal(orphan, await LatestAsync(db, table));
        Assert.Equal(seq + 1, await SeqAsync(db, table));

        // A table that names its newest round already is left alone.
        Assert.Equal(0, await world.Store.CatchUpNewestRoundsAsync(Ct));
        Assert.Equal(seq + 1, await SeqAsync(db, table));
    }

    [Fact]
    public async Task A_solo_round_opened_without_the_lease_after_the_catch_up_is_found_by_the_look()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XiDachWorld.CreateAsync(db, Ct);
        Assert.Equal(0, await world.Store.CatchUpNewestRoundsAsync(Ct));
        var (player, solo) = await world.SoloAsync(Funds, Ct);

        // "Ván mới" on a host of the old code asks no lease, so it can come after the catch-up: its table does not name the round.
        var orphan = await XiDachBeforeV501.OpenNextSoloAsync(world, solo, player.Id, Ct);
        Assert.Null(await LatestAsync(db, solo));

        // The look reads it all the same — to be driven, not opened over.
        var look = (await world.Store.LookAtTablesAsync(Ct)).Tables.Single(table => table.TableId == solo);
        Assert.Equal(orphan, look.RoundId);
        Assert.Equal(XiDachRoundStatus.Betting, look.Status);
    }

    [Fact]
    public async Task A_round_written_while_its_table_is_held_is_named_once_it_commits()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XiDachWorld.CreateAsync(db, Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);

        // An open of the old code under way when its lease went: its table locked, its round in, not committed.
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var locked = new NpgsqlCommand($"SELECT id FROM game.xidach_table WHERE id = {table} FOR UPDATE", connection, transaction))
        {
            await locked.ExecuteNonQueryAsync(Ct);
        }

        long round;
        await using (var insert = new NpgsqlCommand(
            $"""
            INSERT INTO game.xidach_round (game_id, table_id, gn, rules_version, solo, stake, main_most, side_least, side_most, opens_at, betting_at, closes_at)
            SELECT {GameId}, {table}, nextval('game.xidach_round_gn'), 1, false, 1000, 200000, 1000, 20000,
                   c.at, c.at + interval '1 second', c.at + interval '2 seconds'
              FROM (SELECT clock_timestamp() AS at) AS c
            RETURNING id
            """,
            connection,
            transaction))
        {
            round = (long)(await insert.ExecuteScalarAsync(Ct))!;
        }

        // The catch-up waits for the table, and reads the newest once that round is in.
        var catchUp = world.Store.CatchUpNewestRoundsAsync(Ct);
        await LockWaits.UntilOneAsync(db, Ct);
        Assert.False(catchUp.IsCompleted);
        await transaction.CommitAsync(Ct);

        Assert.Equal(1, await catchUp);
        Assert.Equal(round, await LatestAsync(db, table));
    }

    private static Task<long> SeqAsync(TestDatabase db, long tableId) => db.ScalarAsync<long>($"SELECT seq FROM game.xidach_table WHERE id = {tableId}");

    /// <summary>Ended rounds nobody bet in (status 5), as the table that always plays leaves them, written as the owner.</summary>
    private static async Task SeedEndedRoundsAsync(TestDatabase db, long tableId, int count)
    {
        await using var command = db.Admin.CreateCommand(
            $"""
            INSERT INTO game.xidach_round (game_id, table_id, gn, status, rules_version, solo, stake, main_most, side_least, side_most,
                                           opens_at, betting_at, closes_at, ends_at)
            SELECT {GameId}, {tableId}, nextval('game.xidach_round_gn'), 5, 1, false, 1000, 200000, 1000, 20000,
                   c.at, c.at + interval '1 second', c.at + interval '2 seconds', c.at + interval '3 seconds'
              FROM generate_series(1, {count}) AS g, (SELECT clock_timestamp() - interval '1 day' AS at) AS c
            """);
        Assert.Equal(count, await command.ExecuteNonQueryAsync(Ct));
    }

    private static async Task<long?> LatestAsync(TestDatabase db, long tableId)
    {
        await using var command = db.Admin.CreateCommand($"SELECT latest_round_id FROM game.xidach_table WHERE id = {tableId}");
        return await command.ExecuteScalarAsync(Ct) is long id ? id : null;
    }

    private static async Task AdminAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
