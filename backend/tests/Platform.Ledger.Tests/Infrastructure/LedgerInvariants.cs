using System.Data;
using System.Globalization;
using Npgsql;

namespace Platform.Ledger.Tests.Infrastructure;

/// <summary>
/// The reconciliation invariants of the ledger (plan section 5), checked with SQL on the real database as the
/// owner, in one snapshot. Each check lists its offending rows and every count it looked at is reported, so a check
/// that scanned the wrong place cannot pass by seeing nothing.
/// </summary>
/// <remarks>
/// Deliberately independent of the production <c>LedgerReconciler</c>: a test that judged the ledger with the
/// ledger's own reconciliation code would go blind together with it.
/// </remarks>
internal static class LedgerInvariants
{
    private const int ListedOffenders = 10;

    public static async Task<InvariantReport> CheckAsync(TestDatabase db, CancellationToken cancellationToken)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(cancellationToken);
        await using var snapshot = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var violations = new List<string>();

        var accounts = await ScalarAsync(connection, "SELECT count(*) FROM ledger.account", cancellationToken);
        var transactions = await ScalarAsync(connection, "SELECT count(*) FROM ledger.transaction", cancellationToken);
        var entries = await ScalarAsync(connection, "SELECT count(*) FROM ledger.entry", cancellationToken);
        var messages = await ScalarAsync(connection, "SELECT count(*) FROM outbox.message", cancellationToken);

        var balanceSum = await ScalarAsync(connection, "SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account", cancellationToken);
        if (balanceSum != 0)
        {
            violations.Add($"the sum of all balances is {balanceSum}, not 0");
        }

        await CollectAsync(
            connection,
            "account balance differs from the sum of its entries (account, balance, sum of entries)",
            """
            SELECT a.id, a.balance, coalesce(e.total, 0)
              FROM ledger.account AS a
              LEFT JOIN (SELECT account_id, sum(amount) AS total FROM ledger.entry GROUP BY account_id) AS e
                ON e.account_id = a.id
             WHERE a.balance <> coalesce(e.total, 0)
             ORDER BY a.id
            """,
            violations,
            cancellationToken);

        // Each account's history, in account_seq order (assigned under the row lock; entry ids are not, so they do
        // not follow the order balances changed in), must be one unbroken chain: seq 1, 2, 3...; the first
        // balance_after equals its amount; each next one adds its amount. Same rule as
        // ConcurrencyDesignTests.Every_account_history_is_an_unbroken_chain_in_account_seq_order_under_contention.
        await CollectAsync(
            connection,
            "entry breaks its account's account_seq chain (account, seq, amount, balance_after, previous balance_after, previous seq)",
            """
            SELECT h.account_id, h.account_seq, h.amount, h.balance_after, h.previous, h.previous_seq
              FROM (SELECT e.account_id, e.account_seq, e.amount, e.balance_after,
                           lag(e.balance_after) OVER (PARTITION BY e.account_id ORDER BY e.account_seq) AS previous,
                           lag(e.account_seq) OVER (PARTITION BY e.account_id ORDER BY e.account_seq) AS previous_seq
                      FROM ledger.entry AS e) AS h
             WHERE h.balance_after <> coalesce(h.previous, 0) + h.amount
                OR h.account_seq <> coalesce(h.previous_seq, 0) + 1
             ORDER BY h.account_id, h.account_seq
            """,
            violations,
            cancellationToken);

        // ... and the chain must end where the account stands: last balance_after = balance, last seq = entry_seq.
        await CollectAsync(
            connection,
            "account balance or entry_seq differs from the end of its account_seq chain (account, balance, entry_seq, last balance_after, last seq)",
            """
            SELECT a.id, a.balance, a.entry_seq, last.balance_after, last.account_seq
              FROM ledger.account AS a
              LEFT JOIN LATERAL (SELECT e.balance_after, e.account_seq FROM ledger.entry AS e
                                  WHERE e.account_id = a.id ORDER BY e.account_seq DESC LIMIT 1) AS last ON true
             WHERE a.balance <> coalesce(last.balance_after, 0) OR a.entry_seq <> coalesce(last.account_seq, 0)
             ORDER BY a.id
            """,
            violations,
            cancellationToken);

        await CollectAsync(
            connection,
            "transaction does not sum to zero or has fewer than two entries (transaction, entries, sum)",
            """
            SELECT t.id, coalesce(e.lines, 0), coalesce(e.total, 0)
              FROM ledger.transaction AS t
              LEFT JOIN (SELECT transaction_id, count(*) AS lines, sum(amount) AS total
                           FROM ledger.entry GROUP BY transaction_id) AS e
                ON e.transaction_id = t.id
             WHERE coalesce(e.lines, 0) < 2 OR coalesce(e.total, 0) <> 0
             ORDER BY t.id
            """,
            violations,
            cancellationToken);

        await CollectAsync(
            connection,
            "negative balance on an account kind that does not allow it (account, kind, balance)",
            """
            SELECT a.id, a.kind, a.balance
              FROM ledger.account AS a
              JOIN ledger.account_kind AS k ON k.code = a.kind
             WHERE NOT k.allow_negative AND a.balance < 0
             ORDER BY a.id
            """,
            violations,
            cancellationToken);

        if (messages != transactions)
        {
            violations.Add($"{messages} outbox messages for {transactions} ledger transactions");
        }

        await CollectAsync(
            connection,
            "transaction without exactly one outbox message (transaction, messages)",
            """
            SELECT t.id, coalesce(m.messages, 0)
              FROM ledger.transaction AS t
              LEFT JOIN (SELECT (payload ->> 'transactionId')::bigint AS transaction_id, count(*) AS messages
                           FROM outbox.message GROUP BY 1) AS m
                ON m.transaction_id = t.id
             WHERE coalesce(m.messages, 0) <> 1
             ORDER BY t.id
            """,
            violations,
            cancellationToken);

        await CollectAsync(
            connection,
            "outbox message for a transaction that does not exist (message, transactionId)",
            """
            SELECT m.id, m.payload ->> 'transactionId'
              FROM outbox.message AS m
             WHERE NOT EXISTS (SELECT 1 FROM ledger.transaction AS t
                                WHERE t.id = (m.payload ->> 'transactionId')::bigint)
             ORDER BY m.id
            """,
            violations,
            cancellationToken);

        return new InvariantReport(accounts, transactions, entries, messages, violations);
    }

    private static async Task CollectAsync(
        NpgsqlConnection connection,
        string description,
        string sql,
        List<string> violations,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var offenders = new List<string>();
        var count = 0;
        while (await reader.ReadAsync(cancellationToken))
        {
            if (++count <= ListedOffenders)
            {
                var values = new object[reader.FieldCount];
                reader.GetValues(values);
                offenders.Add("(" + string.Join(", ", values.Select(v => Convert.ToString(v, CultureInfo.InvariantCulture))) + ")");
            }
        }

        if (count > 0)
        {
            violations.Add($"{count} x {description}: {string.Join(" ", offenders)}{(count > ListedOffenders ? " ..." : "")}");
        }
    }

    private static async Task<long> ScalarAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }
}

/// <param name="Violations">Empty when every invariant holds.</param>
internal sealed record InvariantReport(
    long Accounts,
    long Transactions,
    long Entries,
    long OutboxMessages,
    IReadOnlyList<string> Violations)
{
    public override string ToString() =>
        $"checked {Accounts} accounts, {Transactions} transactions, {Entries} entries, {OutboxMessages} outbox messages";
}
