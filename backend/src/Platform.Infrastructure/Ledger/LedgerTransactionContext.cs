using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;

namespace Platform.Infrastructure.Ledger;

/// <summary>
/// The open database transaction of one posting, as seen by the work passed to
/// <see cref="PostgresLedger.PostWithinAsync"/>. Writes made through it commit together with the postings, or roll back
/// with them. Valid only while that work runs: the connection goes back to the pool right after.
/// </summary>
public sealed class LedgerTransactionContext
{
    /// <summary>
    /// The read of <see cref="CompactionReachedAsync"/>: a batch of the kind that ends at the id or past it — one probe of
    /// <c>ix_compaction_batch_kind_last</c> (V558).
    /// </summary>
    public const string CompactionReachedSql =
        "SELECT EXISTS (SELECT 1 FROM ledger.compaction_batch AS b WHERE b.reference_kind = $1 AND b.last_round_id >= $2)";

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

    /// <summary>
    /// Whether the ledger compaction (P7b, docs/THIET-KE-P7B.md §3) has reached <paramref name="reference"/>: a batch of its kind
    /// ends at its id or past it. For work that CREATES the reference's row under an id it drew from a sequence before the
    /// transaction (a slot spin, an X2 gamble, a cc30 session): the compaction takes rows thirty days old, and a sequence hands ids
    /// out in order, so a new id is past every id it took. A reached one is a request asked again after its row and its key were
    /// compacted: the claim of the key succeeded, and only this says the request was played once already — refuse it, nothing
    /// written. Asked AFTER the work wrote the reference's row: the row's unique keys wait for a compaction still deleting the old
    /// one, which this read then sees committed (READ COMMITTED: each statement its own snapshot).
    /// </summary>
    public async Task<bool> CompactionReachedAsync(LedgerReference reference, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        await using var command = new NpgsqlCommand(CompactionReachedSql, _connection, _transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = reference.Kind });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = reference.Id });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    internal void Close() => _closed = true;
}
