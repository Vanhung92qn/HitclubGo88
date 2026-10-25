using System.Data;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Correctness;

/// <summary>Row counts and every balance, read at one instant.</summary>
internal sealed class LedgerSnapshot(
    long transactions,
    long entries,
    long outboxMessages,
    IReadOnlyList<KeyValuePair<long, long>> balances)
{
    public long Transactions { get; } = transactions;

    public long Entries { get; } = entries;

    public long OutboxMessages { get; } = outboxMessages;

    /// <summary>(account id, balance) of every account, ascending id.</summary>
    public IReadOnlyList<KeyValuePair<long, long>> Balances { get; } = balances;

    public (long Transactions, long Entries, long OutboxMessages) Counts => (Transactions, Entries, OutboxMessages);

    public long BalanceOf(AccountId account) => Balances.Single(b => b.Key == account.Value).Value;
}

/// <summary>
/// The reconciliation invariants of the plan (docs/KE-HOACH-NEN-TANG.md section 5) plus the outbox rule — "the event
/// exists if and only if money moved" — each as a count of offending rows.
/// </summary>
internal readonly record struct Reconciliation(
    long Transactions,
    long SumOfAllBalances,
    long AccountsDifferingFromTheirEntries,
    long UnbalancedTransactions,
    long TransactionsWithFewerThanTwoEntries,
    long TransactionsWithoutExactlyOneOutboxMessage,
    long OutboxMessagesWithoutTransaction);

/// <summary>
/// Reads the ledger for assertions. Always as the OWNER: an assertion must see every row, whatever the runtime role
/// happens to be allowed to read.
/// </summary>
internal static class LedgerProbe
{
    private const string CountsSql = """
        SELECT (SELECT count(*) FROM ledger.transaction),
               (SELECT count(*) FROM ledger.entry),
               (SELECT count(*) FROM outbox.message)
        """;

    private const string ReconciliationSql = """
        SELECT (SELECT count(*) FROM ledger.transaction),
               (SELECT coalesce(sum(a.balance), 0)::bigint FROM ledger.account AS a),
               (SELECT count(*)
                  FROM ledger.account AS a
                 WHERE a.balance <> (SELECT coalesce(sum(e.amount), 0) FROM ledger.entry AS e WHERE e.account_id = a.id)),
               (SELECT count(*)
                  FROM (SELECT e.transaction_id
                          FROM ledger.entry AS e
                         GROUP BY e.transaction_id
                        HAVING sum(e.amount) <> 0) AS unbalanced),
               (SELECT count(*)
                  FROM ledger.transaction AS t
                 WHERE (SELECT count(*) FROM ledger.entry AS e WHERE e.transaction_id = t.id) < 2),
               (SELECT count(*)
                  FROM ledger.transaction AS t
                 WHERE (SELECT count(*)
                          FROM outbox.message AS m
                         WHERE m.topic = $1 AND (m.payload ->> 'transactionId')::bigint = t.id) <> 1),
               (SELECT count(*)
                  FROM outbox.message AS m
                 WHERE m.topic = $1
                   AND NOT EXISTS (SELECT 1
                                     FROM ledger.transaction AS t
                                    WHERE t.id = (m.payload ->> 'transactionId')::bigint))
        """;

    public static async Task<LedgerSnapshot> SnapshotAsync(TestDatabase db, CancellationToken cancellationToken)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(cancellationToken);
        // REPEATABLE READ: the counts and the balances come from the same instant.
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        long transactions;
        long entries;
        long messages;
        await using (var counts = new NpgsqlCommand(CountsSql, connection, transaction))
        {
            await using var reader = await counts.ExecuteReaderAsync(cancellationToken);
            Assert.True(await reader.ReadAsync(cancellationToken));
            transactions = reader.GetInt64(0);
            entries = reader.GetInt64(1);
            messages = reader.GetInt64(2);
        }

        var balances = new List<KeyValuePair<long, long>>();
        await using (var accounts = new NpgsqlCommand(
            "SELECT a.id, a.balance FROM ledger.account AS a ORDER BY a.id",
            connection,
            transaction))
        {
            await using var reader = await accounts.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                balances.Add(new KeyValuePair<long, long>(reader.GetInt64(0), reader.GetInt64(1)));
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return new LedgerSnapshot(transactions, entries, messages, balances);
    }

    /// <summary>An account id that no row has: the lowest free id of the ordinary range.</summary>
    public static async Task<AccountId> MissingAccountAsync(TestDatabase db, CancellationToken cancellationToken)
    {
        await using var command = db.Admin.CreateCommand(
            """
            SELECT min(s.id)
              FROM generate_series(1::bigint, 1000::bigint) AS s(id)
             WHERE NOT EXISTS (SELECT 1 FROM ledger.account AS a WHERE a.id = s.id)
            """);
        return new AccountId((long)(await command.ExecuteScalarAsync(cancellationToken))!);
    }

    /// <summary>Nothing was applied: same row counts, same balance on every account.</summary>
    public static void AssertUnchanged(LedgerSnapshot before, LedgerSnapshot after)
    {
        Assert.Equal(before.Counts, after.Counts);
        Assert.Equal(before.Balances, after.Balances);
    }

    /// <summary>
    /// Every reconciliation invariant holds. <paramref name="expectedTransactions"/> proves the audit looked at the rows
    /// it vouches for: an audit of an empty or wrong table would also find "no offending row".
    /// </summary>
    public static async Task AssertReconciledAsync(TestDatabase db, long expectedTransactions, CancellationToken cancellationToken)
    {
        await using var command = db.Admin.CreateCommand(ReconciliationSql);
        command.Parameters.Add(new NpgsqlParameter { Value = PostgresLedger.OutboxTopic });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));
        var actual = new Reconciliation(
            reader.GetInt64(0),
            reader.GetInt64(1),
            reader.GetInt64(2),
            reader.GetInt64(3),
            reader.GetInt64(4),
            reader.GetInt64(5),
            reader.GetInt64(6));

        Assert.Equal(new Reconciliation(expectedTransactions, 0, 0, 0, 0, 0, 0), actual);
    }
}
