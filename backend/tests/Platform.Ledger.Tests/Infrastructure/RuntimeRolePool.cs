using Npgsql;

namespace Platform.Ledger.Tests.Infrastructure;

/// <summary>
/// A connection pool of the RUNTIME role on a test database, sized for a load test. The fixture's pool is small on
/// purpose; a load test with more workers than pooled connections would measure the pool, not the ledger.
/// </summary>
internal static class RuntimeRolePool
{
    /// <summary>One connection per worker (a posting holds one), plus room for the outbox wake-up loop and helpers.</summary>
    public static int SizeFor(int workers) => workers + 8;

    public static NpgsqlDataSource Create(TestDatabase db, int maxPoolSize) =>
        NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(db.AppConnectionString) { MaxPoolSize = maxPoolSize }.ConnectionString);
}
