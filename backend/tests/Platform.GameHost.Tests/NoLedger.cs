using Platform.Core.Ledger;

namespace Platform.GameHost.Tests;

/// <summary>A ledger nothing reads: the database work of tests that never ask for a balance.</summary>
internal sealed class NoLedger : ILedgerAccounts
{
    public Task<long?> FindBalanceAsync(AccountKind kind, long? ownerId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<AccountId> EnsureAccountAsync(AccountKind kind, long? ownerId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<long> GetBalanceAsync(AccountId account, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<PlayerBalances>> ReadPlayerBalancesAsync(IReadOnlyCollection<long> playerIds, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<PlayerBalances>> ReadPlayerBalancesTouchedByAsync(long transactionId, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}
