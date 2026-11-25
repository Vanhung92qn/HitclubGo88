namespace Platform.Ledger.Tests.Infrastructure;

/// <summary>What a race test waits for before it lets the other side go: a session of the test database waiting on a lock.</summary>
internal static class LockWaits
{
    /// <summary>Until some session of the test database waits on a lock — 10 s at most, or the test fails.</summary>
    public static async Task UntilOneAsync(TestDatabase db, CancellationToken cancellationToken)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (await db.ScalarAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'") == 0)
        {
            Assert.True(DateTime.UtcNow < until, "nothing waited on a lock");
            await Task.Delay(TimeSpan.FromMilliseconds(20), cancellationToken);
        }
    }
}
