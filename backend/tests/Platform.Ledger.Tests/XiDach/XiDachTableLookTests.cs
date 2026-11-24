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

    /// <summary>The look reads a few tables, their seats and at most one round each by key: tens of buffers. The walk took thousands.</summary>
    private const long MostBuffers = 1_000;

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
