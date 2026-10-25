using Npgsql;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// Holds ONE posting of a ledger at a <see cref="LedgerFaultPoint"/> — its transaction open, its locks held — until the
/// test lets it go: what makes two transactions meet in the order a test names, with no sleep. <see cref="Reached"/>
/// gives the backend's process id, so that a test can SEE who waits behind it (pg_blocking_pids).
/// </summary>
internal sealed class HeldPosting(LedgerFaultPoint point)
{
    private readonly TaskCompletionSource<int> _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _held;

    /// <summary>Completes when the posting stands at the point: the process id of its session.</summary>
    public Task<int> Reached => _reached.Task;

    public void Release() => _released.TrySetResult();

    public Task InjectAsync(LedgerFaultPoint at, NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        if (at != point || Interlocked.Exchange(ref _held, 1) == 1)
        {
            return Task.CompletedTask;
        }

        _reached.TrySetResult(connection.ProcessID);
        return _released.Task;
    }

    /// <summary>A store whose ledger stops its FIRST posting at the point; everything else of it runs as in a host.</summary>
    public CardTableStore StoreOver(CardTableWorld world)
    {
        var ledger = TestDatabase.LedgerOver(world.Db.App);
        ledger.FaultInjector = InjectAsync;
        return world.AnotherStore(world.Db.App, ledger);
    }
}
