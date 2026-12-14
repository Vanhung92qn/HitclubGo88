using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Outbox;

namespace Platform.Ledger.Tests.Infrastructure;

/// <summary>
/// One migrated database. <see cref="Ledger"/> connects as the RUNTIME role (platform_app), exactly like the
/// hosts, and its outbox wake-up loop runs as in a host; <see cref="Admin"/> connects as the owner, for assertions
/// and for setting up states the runtime role is not allowed to create.
/// </summary>
public sealed class TestDatabase : IAsyncDisposable
{
    private readonly string _name;
    private readonly string _serverConnectionString;
    private readonly OutboxWakeUp _wakeUp;
    private readonly bool _dropOnDispose;

    internal TestDatabase(string name, string serverConnectionString, string adminConnectionString, string appConnectionString, bool dropOnDispose = true)
    {
        _name = name;
        _dropOnDispose = dropOnDispose;
        _serverConnectionString = serverConnectionString;
        AppConnectionString = appConnectionString;
        Admin = NpgsqlDataSource.Create(adminConnectionString);
        App = NpgsqlDataSource.Create(appConnectionString);
        _wakeUp = new OutboxWakeUp(App, NullLogger<OutboxWakeUp>.Instance);
        // Returns once the loop waits for its first signal.
        _wakeUp.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
        Ledger = new PostgresLedger(App, _wakeUp, NullLogger<PostgresLedger>.Instance);
    }

    /// <summary>
    /// A ledger over another data source of the RUNTIME role (a bounded pool, a proxy in the path...). Its wake-up
    /// loop is not started: nothing is notified, and a relay would find the messages on its next poll.
    /// </summary>
    public static PostgresLedger LedgerOver(NpgsqlDataSource dataSource) =>
        new(dataSource, new OutboxWakeUp(dataSource, NullLogger<OutboxWakeUp>.Instance), NullLogger<PostgresLedger>.Instance);

    /// <summary>Runtime-role connection string WITH its password (NpgsqlDataSource.ConnectionString strips it).</summary>
    public string AppConnectionString { get; }

    public NpgsqlDataSource Admin { get; }

    public NpgsqlDataSource App { get; }

    public PostgresLedger Ledger { get; }

    public async Task<T> ScalarAsync<T>(string sql)
    {
        await using var command = Admin.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync())!;
    }

    public async ValueTask DisposeAsync()
    {
        await _wakeUp.StopAsync(CancellationToken.None);
        _wakeUp.Dispose();
        await App.DisposeAsync();
        await Admin.DisposeAsync();
        if (_dropOnDispose)
        {
            await PostgresFixture.DropDatabaseAsync(_serverConnectionString, _name);
        }
    }
}
