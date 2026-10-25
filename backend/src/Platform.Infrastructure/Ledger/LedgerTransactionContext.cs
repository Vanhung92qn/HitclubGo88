using Npgsql;
using Platform.Core.Ledger;

namespace Platform.Infrastructure.Ledger;

/// <summary>
/// The open database transaction of one posting, as seen by the work passed to
/// <see cref="PostgresLedger.PostWithinAsync"/>. Writes made through it commit together with the postings, or roll back
/// with them. Valid only while that work runs: the connection goes back to the pool right after.
/// </summary>
public sealed class LedgerTransactionContext
{
    private readonly NpgsqlConnection _connection;
    private readonly NpgsqlTransaction _transaction;
    private bool _closed;

    internal LedgerTransactionContext(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        _connection = connection;
        _transaction = transaction;
    }

    /// <summary>
    /// A command on this transaction, for the caller's own tables. Never transaction control (SAVEPOINT, COMMIT,
    /// ROLLBACK), a session setting (SET, SET LOCAL), a ledger table or another ledger call: the database stops some of
    /// them (a COMMIT here fails the claim's same-transaction proof), not all — a <c>SET LOCAL synchronous_commit = off</c>
    /// would let the ledger report a posting applied before it is durable. The command exposes its connection; using
    /// it any other way is outside this contract.
    /// </summary>
    public NpgsqlCommand CreateCommand(string commandText)
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        return new NpgsqlCommand(commandText, _connection, _transaction);
    }

    /// <summary>
    /// Returns the account of this kind and owner, opening it inside this transaction if needed: an account opened here
    /// exists only if the posting commits.
    /// </summary>
    public Task<AccountId> EnsureAccountAsync(AccountKind kind, long? ownerId, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        return PostgresLedger.EnsureAccountAsync(_connection, _transaction, kind, ownerId, cancellationToken);
    }

    internal void Close() => _closed = true;
}
