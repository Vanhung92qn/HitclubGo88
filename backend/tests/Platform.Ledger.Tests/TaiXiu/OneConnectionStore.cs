using Npgsql;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Games.TaiXiu.Classic;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// A store of the RUNTIME role whose every statement — its ledger's included — goes through a pool of ONE connection.
/// Two uses: a call that needs a second connection while it holds the first can only time out here; and whoever holds
/// the connection decides when the store's next statement runs, so a test can stop a call between two of its statements
/// and let the round change in between (through another store, on the fixture's pool).
/// </summary>
internal sealed class OneConnectionStore : IAsyncDisposable
{
    /// <summary>How long a statement waits for the connection before it gives up, in seconds.</summary>
    public const int PoolTimeoutSeconds = 10;

    private readonly NpgsqlDataSource _single;

    public OneConnectionStore(TestDatabase db)
    {
        ApplicationName = $"one-connection-{Guid.NewGuid():N}";
        _single = RuntimeLedger.CreateDataSource(db, builder =>
        {
            builder.MaxPoolSize = 1;
            builder.Timeout = PoolTimeoutSeconds;
            builder.ApplicationName = ApplicationName;
        });
        Store = new TaiXiuRoundStore(_single, TestDatabase.LedgerOver(_single), TimeProvider.System, TaiXiuClassicGame.GameId);
    }

    public TaiXiuRoundStore Store { get; }

    /// <summary>Names the one session in pg_stat_activity.</summary>
    public string ApplicationName { get; }

    /// <summary>
    /// Starts <paramref name="call"/> and stops it after its FIRST statement: that statement runs, then the returned
    /// connection — the pool's only one — is the test's, and the call's second statement waits until it is disposed.
    /// </summary>
    /// <remarks>
    /// Npgsql serves the callers waiting for a connection first come, first served (its pool is built on that). The test
    /// holds the connection; the call's first statement queues for it, then the test queues behind; released, the
    /// connection goes to the statement and, when the statement gives it back, to the test — before the call asks again.
    /// A caller must still assert that the call had NOT completed when it changed the round: were the order ever
    /// different, the test would otherwise pass without having stopped anything.
    /// </remarks>
    public async Task<(Task<T> Call, NpgsqlConnection Gate)> StopAfterFirstStatementAsync<T>(
        Func<TaiXiuRoundStore, Task<T>> call,
        CancellationToken cancellationToken)
    {
        var held = await _single.OpenConnectionAsync(cancellationToken);
        var running = call(Store);
        var gate = _single.OpenConnectionAsync(cancellationToken).AsTask();
        await held.DisposeAsync();
        return (running, await gate);
    }

    public ValueTask DisposeAsync() => _single.DisposeAsync();
}
