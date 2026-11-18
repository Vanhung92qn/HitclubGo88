using Npgsql;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Live;

/// <summary>
/// The live monitor's own login role, live_monitor_reader (V355; docs/THIET-KE-LIVE.md §4.7 (a)): lowered and bounded, a member of
/// nothing and with no members, SELECT on game.live_round and game.volta_match (V457: the Volta tiles' clip and start) and on nothing
/// else, no SECURITY DEFINER function it can run; logged in,
/// it reads the tiles' rows, writes nothing — not by default, not when it asks to —, and reads no other table. And a password
/// cleared (what the migrator does when the VPS sets none) logs in no more.
/// </summary>
public sealed class LiveMonitorReaderTests(PostgresFixture fixture)
{
    private const string Role = "live_monitor_reader";

    private static readonly DateTimeOffset At = new(2026, 11, 12, 8, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_role_is_a_lowered_bounded_read_only_login_a_member_of_nothing_and_with_no_members()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.True(await db.ScalarAsync<bool>(
            $"""
            SELECT rolcanlogin AND NOT rolsuper AND NOT rolcreatedb AND NOT rolcreaterole AND NOT rolreplication AND NOT rolbypassrls
                   AND NOT rolinherit AND rolconnlimit = 3
              FROM pg_roles WHERE rolname = '{Role}'
            """));
        Assert.Equal(
            "default_transaction_read_only=on,idle_in_transaction_session_timeout=5s,lock_timeout=1s,statement_timeout=2s",
            await db.ScalarAsync<string>(
                $"""
                SELECT string_agg(setting, ',' ORDER BY setting)
                  FROM pg_db_role_setting AS s, unnest(s.setconfig) AS setting
                 WHERE s.setrole = '{Role}'::regrole AND s.setdatabase = 0
                """));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM pg_auth_members AS m WHERE m.member = '{Role}'::regrole OR m.roleid = '{Role}'::regrole"));
    }

    [Fact]
    public async Task It_may_read_the_round_mirror_and_nothing_else_and_run_no_definer_function()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        // Every relation of every schema: exactly the two it may read — the round mirror and the Volta tiles' clip and start (V457,
        // Lõi Live 2026-11-18) — and none it may write.
        Assert.Equal("game.live_round,game.volta_match", await db.ScalarAsync<string>(
            $"""
            SELECT string_agg(format('%s.%s', n.nspname, c.relname), ',' ORDER BY 1)
              FROM pg_class AS c JOIN pg_namespace AS n ON n.oid = c.relnamespace
             WHERE c.relkind IN ('r', 'p', 'v', 'm', 'f') AND n.nspname NOT IN ('pg_catalog', 'information_schema')
               AND has_table_privilege('{Role}', c.oid, 'SELECT')
            """));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            $"""
            SELECT count(*)
              FROM pg_class AS c JOIN pg_namespace AS n ON n.oid = c.relnamespace
             WHERE c.relkind IN ('r', 'p', 'v', 'm', 'f') AND n.nspname NOT IN ('pg_catalog', 'information_schema')
               AND has_table_privilege('{Role}', c.oid, 'INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER')
            """));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            $"""
            SELECT count(*)
              FROM pg_class AS c JOIN pg_namespace AS n ON n.oid = c.relnamespace
             WHERE n.nspname NOT IN ('pg_catalog', 'information_schema')
               AND CASE WHEN c.relkind = 'S' THEN has_sequence_privilege('{Role}', c.oid, 'USAGE, SELECT, UPDATE') ELSE false END
            """));

        // The SECURITY DEFINER functions are many (the check saw them) and none is the role's to run.
        Assert.True(await db.ScalarAsync<long>(
            "SELECT count(*) FROM pg_proc AS p JOIN pg_namespace AS n ON n.oid = p.pronamespace WHERE p.prosecdef AND n.nspname NOT IN ('pg_catalog', 'information_schema')") > 10);
        Assert.Equal(0L, await db.ScalarAsync<long>(
            $"""
            SELECT count(*)
              FROM pg_proc AS p JOIN pg_namespace AS n ON n.oid = p.pronamespace
             WHERE p.prosecdef AND n.nspname NOT IN ('pg_catalog', 'information_schema')
               AND has_function_privilege('{Role}', p.oid, 'EXECUTE')
            """));
    }

    [Fact]
    public async Task Logged_in_it_reads_the_tiles_rows_writes_nothing_even_when_it_asks_and_reads_no_other_table()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new LiveRoundStore(db.App);
        await store.OpenAsync(305, 41, At, At.AddSeconds(35), 35, false, null, Ct);
        await store.SettleAsync(305, 41, "345", null, null, null, false, At.AddSeconds(50), Ct);
        await store.OpenAsync(305, 42, At.AddSeconds(60), At.AddSeconds(95), 35, false, null, Ct);
        await using var reader = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(db.AppConnectionString)
        {
            Username = Role,
            Password = PostgresFixture.LiveMonitorRolePassword,
            Pooling = false,
        }.ConnectionString);

        // The tile's query (docs/THIET-KE-LIVE.md §4.7): the newest round of each game, and its history.
        Assert.Equal("305 42 1", await ScalarAsync<string>(
            reader,
            "SELECT string_agg(game_id || ' ' || session_id || ' ' || phase, ',') FROM (SELECT DISTINCT ON (game_id) game_id, session_id, phase FROM game.live_round WHERE game_id IN (305, 306) ORDER BY game_id, session_id DESC) AS tile"));
        Assert.Equal("345", await ScalarAsync<string>(
            reader, "SELECT string_agg(result_raw, ',' ORDER BY session_id DESC) FROM game.live_round WHERE game_id = 305 AND phase = 2"));
        Assert.Equal("2s", await ScalarAsync<string>(reader, "SHOW statement_timeout"));

        var byDefault = await Assert.ThrowsAsync<PostgresException>(() => ScalarAsync<object>(reader, "UPDATE game.live_round SET dealer_name = 'x'"));
        Assert.Equal(PostgresErrorCodes.ReadOnlySqlTransaction, byDefault.SqlState);
        var asked = await Assert.ThrowsAsync<PostgresException>(() => ScalarAsync<object>(
            reader, "BEGIN READ WRITE; UPDATE game.live_round SET dealer_name = 'x'; COMMIT"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, asked.SqlState);
        var other = await Assert.ThrowsAsync<PostgresException>(() => ScalarAsync<object>(reader, "SELECT count(*) FROM game.live_round_conflict"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, other.SqlState);
        var money = await Assert.ThrowsAsync<PostgresException>(() => ScalarAsync<object>(reader, "SELECT count(*) FROM ledger.account"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, money.SqlState);
    }

    [Fact]
    public async Task A_cleared_password_logs_in_no_more()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        // A login role of the test's own (roles are the cluster's: the monitor's role stays as the fixture set it).
        var role = $"cleared_{Guid.NewGuid():N}";
        await using (var create = db.Admin.CreateCommand($"CREATE ROLE \"{role}\" LOGIN NOINHERIT"))
        {
            await create.ExecuteNonQueryAsync(Ct);
        }

        try
        {
            await RuntimeRolePassword.SetAsync(db.Admin, "Cleared-Password-1", role, Ct);
            Assert.Equal(1, await LoggedInScalarAsync<int>(db, role, "Cleared-Password-1", "SELECT 1"));

            await RuntimeRolePassword.ClearAsync(db.Admin, role, Ct);

            var refused = await Assert.ThrowsAsync<PostgresException>(() => LoggedInScalarAsync<int>(db, role, "Cleared-Password-1", "SELECT 1"));
            Assert.Equal(PostgresErrorCodes.InvalidPassword, refused.SqlState);
        }
        finally
        {
            await using var drop = db.Admin.CreateCommand($"DROP ROLE IF EXISTS \"{role}\"");
            await drop.ExecuteNonQueryAsync(Ct);
        }
    }

    private static async Task<T> LoggedInScalarAsync<T>(TestDatabase db, string role, string password, string sql)
    {
        await using var login = NpgsqlDataSource.Create(
            new NpgsqlConnectionStringBuilder(db.AppConnectionString) { Username = role, Password = password, Pooling = false }.ConnectionString);
        return await ScalarAsync<T>(login, sql);
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlDataSource dataSource, string sql)
    {
        await using var command = dataSource.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }
}
