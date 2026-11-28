using Npgsql;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// V503 and V516 (docs/THIET-KE-VONG-DOI-DU-LIEU.md §8 #11): the migrations leave pg_stat_statements installed, owned by the cluster's owner,
/// and the owner's alone — PUBLIC holds nothing of its views and functions (V503's CREATE EXTENSION kept the extension's own SELECT and
/// EXECUTE for PUBLIC; V516 takes them away), no other role holds anything, and a role logged in, the runtime role or the live monitor's,
/// is refused the views and the function under them. Its library is the server's (deploy/compose.yml, DeployConsistencyTests); a test
/// cluster need not load it — a role allowed in would be told so (55000), one refused is refused first (42501).
/// </summary>
public sealed class StatementStatisticsTests(PostgresFixture fixture)
{
    // Every view and function of the extension, with each entry of its ACL (a NULL ACL is the default one: EXECUTE for PUBLIC on a function).
    private const string MembersAcl =
        """
        SELECT coalesce(c.oid::regclass::text, p.oid::regprocedure::text) AS member,
               CASE WHEN c.oid IS NOT NULL THEN c.relowner ELSE p.proowner END AS owner,
               a.grantee, a.privilege_type
          FROM pg_depend AS d
          JOIN pg_extension AS e ON e.oid = d.refobjid
          LEFT JOIN pg_class AS c ON d.classid = 'pg_class'::regclass AND c.oid = d.objid
          LEFT JOIN pg_proc AS p ON d.classid = 'pg_proc'::regclass AND p.oid = d.objid
         CROSS JOIN LATERAL aclexplode(coalesce(c.relacl, acldefault('r', c.relowner), p.proacl, acldefault('f', p.proowner))) AS a
         WHERE d.refclassid = 'pg_extension'::regclass AND d.deptype = 'e' AND e.extname = 'pg_stat_statements'
           AND d.classid IN ('pg_class'::regclass, 'pg_proc'::regclass)
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_migrations_install_the_statement_statistics_and_grant_the_runtime_role_nothing_of_them()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM pg_extension WHERE extname = 'pg_stat_statements'"));
        Assert.False(await db.ScalarAsync<bool>("SELECT has_function_privilege('platform_app', 'pg_stat_statements_reset(oid, oid, bigint, boolean)', 'EXECUTE')"));
    }

    [Fact]
    public async Task Public_holds_nothing_of_the_views_and_functions_and_no_role_but_the_owner_anything()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        // The check saw the extension's members: the two views and the three functions of the image's version (1.12) at least.
        Assert.Equal("pg_stat_statements,pg_stat_statements_info", await db.ScalarAsync<string>(
            $"SELECT string_agg(DISTINCT member, ',' ORDER BY member) FROM ({MembersAcl}) AS m WHERE member NOT LIKE '%(%'"));
        Assert.True(await db.ScalarAsync<long>($"SELECT count(DISTINCT member) FROM ({MembersAcl}) AS m WHERE member LIKE '%(%'") >= 3);

        Assert.False(await db.ScalarAsync<bool>("SELECT has_table_privilege('public', 'pg_stat_statements', 'SELECT')"));
        Assert.False(await db.ScalarAsync<bool>("SELECT has_table_privilege('public', 'pg_stat_statements_info', 'SELECT')"));
        Assert.False(await db.ScalarAsync<bool>("SELECT has_function_privilege('public', 'pg_stat_statements(boolean)', 'EXECUTE')"));
        Assert.False(await db.ScalarAsync<bool>("SELECT has_function_privilege('public', 'pg_stat_statements_info()', 'EXECUTE')"));
        // Every entry of every ACL is the owner's own: PUBLIC is grantee 0, any other role another oid.
        Assert.Equal("", await db.ScalarAsync<string>(
            $"SELECT coalesce(string_agg(format('%s: %s %s', member, grantee::regrole, privilege_type), '; ' ORDER BY member), '') FROM ({MembersAcl}) AS m WHERE grantee <> owner"));
    }

    [Fact]
    public async Task A_role_logged_in_is_refused_the_views_and_the_function_under_them()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var monitor = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(db.AppConnectionString)
        {
            Username = "live_monitor_reader",
            Password = PostgresFixture.LiveMonitorRolePassword,
            Pooling = false,
        }.ConnectionString);

        foreach (var (role, source) in new[] { ("platform_app", db.App), ("live_monitor_reader", monitor) })
        {
            foreach (var read in new[]
            {
                "SELECT count(*) FROM pg_stat_statements",
                "SELECT count(*) FROM pg_stat_statements_info",
                "SELECT count(*) FROM pg_stat_statements(true)",
                "SELECT count(*) FROM pg_stat_statements_info()",
            })
            {
                await using var command = source.CreateCommand(read);
                var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteScalarAsync(Ct));
                Assert.True(refused.SqlState == PostgresErrorCodes.InsufficientPrivilege, $"{role}: {read} gave {refused.SqlState} {refused.MessageText}");
            }
        }
    }
}
