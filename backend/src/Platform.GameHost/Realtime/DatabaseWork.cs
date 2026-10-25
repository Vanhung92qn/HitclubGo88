using Platform.Core.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.GameHost.Realtime;

/// <summary>
/// The database work sockets cause — a LogIn's reads, the balances' reads (<see cref="BalanceReader"/>), the lobbies'
/// resync — each query bounded on its own, and all of it through the host's <see cref="DatabaseGate"/>
/// (docs/THIET-KE-P4.md §4.3).
/// </summary>
internal sealed class DatabaseWork(ILedgerAccounts ledger, TimeProvider time, DatabaseGate gate)
{
    /// <summary>
    /// The time ONE database query of a frame's work may take: each query has its own (review round 4: one budget over a
    /// lobby LogIn's three reads never ended on a database answering each in 2 s). Pongs never wait on it.
    /// </summary>
    public static readonly TimeSpan DatabaseBudget = TimeSpan.FromSeconds(5);

    /// <summary>A database that did not answer in time (our budget), timed out, or failed for a reason that passes.</summary>
    public static bool IsTransient(Exception exception) =>
        exception is OperationCanceledException || DatabaseErrors.IsTransient(exception);

    public static string Describe(Exception exception) =>
        exception is OperationCanceledException ? "no answer within the database budget" : DatabaseErrors.Describe(exception);

    /// <summary>
    /// One database query within <see cref="DatabaseBudget"/>; past it, it fails like a query that timed out. The wait for a
    /// permit of the gate counts against the budget: a database too slow to free one fails the same way.
    /// </summary>
    public async Task<T> BoundedAsync<T>(Func<CancellationToken, Task<T>> query, CancellationToken cancellationToken)
    {
        using var budget = new CancellationTokenSource(DatabaseBudget, time);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
        return await gate.RunAsync(query, bounded.Token);
    }

    /// <summary>
    /// One read of a player's standing with the card tables (a LogIn of the card-game zone on a host that holds tables),
    /// within ONE <see cref="DatabaseBudget"/>: the wait for a lane of the standing reads
    /// (<see cref="DatabaseGate.StandingPermits"/>), the wait for a permit and the read itself all count against it.
    /// </summary>
    public async Task<T> StandingAsync<T>(Func<CancellationToken, Task<T>> read, CancellationToken cancellationToken)
    {
        using var budget = new CancellationTokenSource(DatabaseBudget, time);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
        return await gate.RunStandingAsync(read, bounded.Token);
    }

    /// <summary>
    /// One query of background work (the sweep, the lobbies' resync), on the gate's background lane, within
    /// <see cref="DatabaseBudget"/>.
    /// </summary>
    public async Task<T> BackgroundAsync<T>(Func<CancellationToken, Task<T>> query, CancellationToken cancellationToken)
    {
        using var budget = new CancellationTokenSource(DatabaseBudget, time);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
        return await gate.RunBackgroundAsync(query, bounded.Token);
    }

    /// <summary>Several players' balances in one query (a resync of the lobbies), on the background lane.</summary>
    public Task<IReadOnlyList<PlayerBalances>> BackgroundBalancesAsync(IReadOnlyCollection<long> playerIds, CancellationToken cancellationToken) =>
        BackgroundAsync(token => ledger.ReadPlayerBalancesAsync(playerIds, token), cancellationToken);
}
