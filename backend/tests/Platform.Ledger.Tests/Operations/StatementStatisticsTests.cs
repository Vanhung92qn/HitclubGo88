using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// V503 (docs/THIET-KE-VONG-DOI-DU-LIEU.md §8 #11): the migrations leave pg_stat_statements installed, owned by the cluster's owner, with no
/// grant to the runtime role. Its library is the server's (deploy/compose.yml, DeployConsistencyTests); a test cluster need not load it.
/// </summary>
public sealed class StatementStatisticsTests(PostgresFixture fixture)
{
    [Fact]
    public async Task The_migrations_install_the_statement_statistics_and_grant_the_runtime_role_nothing_of_them()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM pg_extension WHERE extname = 'pg_stat_statements'"));
        Assert.False(await db.ScalarAsync<bool>("SELECT has_function_privilege('platform_app', 'pg_stat_statements_reset(oid, oid, bigint, boolean)', 'EXECUTE')"));
    }
}
