using Games.Slots.Witcher;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// V961 over a database that has rows (CLAUDE.md §4: a backfill tried on an empty template is a false green). The Witcher's sessions
/// of every status — open, finished — are written at three bet levels while V960's five pools stand, and then V961 runs: every
/// session keeps what it was opened with and gains <c>pool_level</c>, its own bet level; the four pools the version does not have go
/// away; and an extra pool that has been written to stops the migration instead of taking money with it.
///
/// The backfill is what needs a database with rows: trg_cc30_slot_session_guard refuses any update to a finished session, and the
/// migration turns that one trigger off around its UPDATE. On a template with no session the UPDATE touches nothing and the trigger
/// never fires (the V554 Sicbo lesson).
/// </summary>
public sealed class WitcherOnePoolMigrationTests(PostgresFixture fixture)
{
    private const string V960 = "20261228160000_Witcher";
    private const string V961 = "20261228161000_WitcherOnePool";
    private const string Script = "V961_witcher_one_pool.sql";

    /// <summary>An empty state object, written out here so the raw string below needs no brace of its own.</summary>
    private const string EmptyState = "'{}'";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_session_gains_its_own_bet_level_as_its_pool_level_and_the_witcher_keeps_one_pool()
    {
        var opened = 0L;
        var finished = 0L;
        await fixture.MigrateThroughWithStoresAsync(
            V960,
            async db =>
            {
                Assert.False(await HasPoolLevelAsync(db));
                Assert.Equal(5L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = {WitcherGame.Gid}"));

                var player = await new TaiXiuWorld(db).PlayerAsync(1_000, Ct);
                Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(WitcherGame.Gid, open: true, "the tests", "open for the tests", Ct));

                // One of each status, at four bet levels - the tenth included (V390: the family's levels run to 10, and the
                // backfill must carry that one too) - and the finished ones are what the guard would refuse to touch.
                opened = await SessionAsync(db, player, betLevel: 1, coin: 50, open: true);
                finished = await SessionAsync(db, player, betLevel: 5, coin: 5_000, open: false);
                await SessionAsync(db, player, betLevel: 3, coin: 500, open: false);
                await SessionAsync(db, player, betLevel: 10, coin: 25_000, open: false);
            },
            async db =>
            {
                Assert.True(await HasPoolLevelAsync(db));

                // Every session's pool level is its own bet level: the versions before the Witcher keep a pool at each level.
                Assert.Equal(
                    "1:1,3:3,5:5,10:10",
                    await db.ScalarAsync<string>(
                        $"SELECT string_agg(bet_level || ':' || pool_level, ',' ORDER BY bet_level) FROM game.cc30_slot_session WHERE game_id = {WitcherGame.Gid}"));

                // And nothing else of them moved: the open one is still open at version 1, the finished ones still finished.
                Assert.Equal("1:1", await db.ScalarAsync<string>($"SELECT status || ':' || version FROM game.cc30_slot_session WHERE id = {opened}"));
                Assert.Equal("2:1", await db.ScalarAsync<string>($"SELECT status || ':' || version FROM game.cc30_slot_session WHERE id = {finished}"));
                Assert.Equal(3L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_session WHERE game_id = {WitcherGame.Gid} AND finished_at IS NOT NULL"));

                // The one pool the version has, of bet level 1 - and no pool of another game was touched.
                Assert.Equal(
                    $"{WitcherGame.PoolLevel}",
                    await db.ScalarAsync<string>($"SELECT string_agg(bet_level::text, ',' ORDER BY bet_level) FROM game.cc30_slot_pool WHERE game_id = {WitcherGame.Gid}"));
                Assert.Equal(
                    0L,
                    await db.ScalarAsync<long>("SELECT count(*) FROM ledger.account AS a WHERE a.kind = 67 AND NOT EXISTS (SELECT 1 FROM game.cc30_slot_pool AS p WHERE p.id = a.owner_id)"));

                // The guard holds the new column as it holds the rest of what a session was opened with.
                await using var connection = await db.Admin.OpenConnectionAsync(Ct);
                await using var move = new NpgsqlCommand($"UPDATE game.cc30_slot_session SET version = 2, pool_level = 2 WHERE id = {opened}", connection);
                var refused = await Assert.ThrowsAsync<PostgresException>(() => move.ExecuteNonQueryAsync(Ct));
                Assert.Equal("trg_cc30_slot_session_guard", refused.ConstraintName);
            },
            end: V961);
    }

    [Fact]
    public async Task An_extra_pool_that_has_been_written_to_stops_the_version_with_its_money_where_it_is()
    {
        await fixture.MigrateThroughWithStoresAsync(
            V960,
            async db =>
            {
                // A pool of bet level 5 with a coin on it - which V961 is not the place to give back. Rolled back with the hand run,
                // so the migration that follows sees the database as it really is.
                await using var connection = await db.Admin.OpenConnectionAsync(Ct);
                await using var transaction = await connection.BeginTransactionAsync(Ct);
                await using (var account = new NpgsqlCommand(
                    $"""
                    INSERT INTO ledger.account (kind, allow_negative, singleton, owner_id, balance, entry_seq)
                    SELECT {(short)AccountKind.Cc30SlotJackpot}, false, false, p.id, 1, 1
                      FROM game.cc30_slot_pool AS p WHERE p.game_id = {WitcherGame.Gid} AND p.bet_level = 5
                    """,
                    connection,
                    transaction))
                {
                    Assert.Equal(1, await account.ExecuteNonQueryAsync(Ct));
                }

                await using (var script = new NpgsqlCommand(EmbeddedSql.Read(Script), connection, transaction))
                {
                    var stop = await Assert.ThrowsAsync<PostgresException>(() => script.ExecuteNonQueryAsync(Ct));
                    Assert.StartsWith("V961: 1 of the Witcher's pools at bet levels 2-5 have been written to.", stop.MessageText, StringComparison.Ordinal);
                }

                await transaction.RollbackAsync(Ct);
            },
            async db => Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = {WitcherGame.Gid}")),
            end: V961);
    }

    private static Task<bool> HasPoolLevelAsync(TestDatabase db) => db.ScalarAsync<bool>(
        "SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'game' AND table_name = 'cc30_slot_session' AND column_name = 'pool_level')");

    /// <summary>A session as V960's schema holds one: no pool_level yet, and the runtime role writing it.</summary>
    private static async Task<long> SessionAsync(TestDatabase db, TestPlayer player, int betLevel, long coin, bool open)
    {
        await using var command = db.App.CreateCommand(
            $"""
            INSERT INTO game.cc30_slot_session (id, public_id, game_id, player_id, login_id, bet_level, extra_level, coin, total_bet, version,
                                                status, next_command, state, won, outcome_from, business_day, finished_at)
            VALUES (nextval('game.cc30_slot_session_id_seq'), gen_random_uuid(), {WitcherGame.Gid}, {player.Id}, {player.LoginId}, {betLevel}, 0, {coin}, {coin * 20}, 1,
                    {(open ? 1 : 2)}, {(open ? "3" : "NULL")}, {EmptyState}, 0, 1, DATE '2026-12-28', {(open ? "NULL" : "now()")})
            RETURNING id
            """);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }
}
