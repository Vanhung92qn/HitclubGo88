using System.Security.Cryptography;
using System.Text;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Correctness;

/// <summary>
/// The database refuses broken money by itself, with the C# ledger out of the way: raw SQL against the constraints,
/// triggers and privileges of V002_ledger_foundation.sql. Writes run as the RUNTIME role wherever that role can
/// attempt them — it is the role a bug or an injected statement in a host acts as. The OWNER is used only where the
/// point is that a constraint holds even for a role allowed to write anything.
/// </summary>
/// <remarks>
/// Appending entries to a committed transaction (LDG03) is covered by
/// <c>Security.LedgerBypassTests.Entries_cannot_be_appended_to_a_committed_transaction_even_with_a_matching_start_time</c>.
/// </remarks>
public sealed class DatabaseInvariantTests(PostgresFixture fixture)
{
    private const long Opening = 1_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_unbalanced_transaction_is_rejected_at_commit_with_LDG01()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var alice = await Accounts.PlayerAsync(db, 1, Opening, Ct);
        var bob = await Accounts.PlayerAsync(db, 2, 0, Ct);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        await using var connection = await db.App.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        var id = await InsertTransactionAsync(connection, transaction, "raw:unbalanced:0001");
        // Accepted as written (the zero-sum check is deferred to COMMIT): 100 leave, 99 arrive.
        await InsertEntriesAsync(connection, transaction, id, new Posting(alice, -100), new Posting(bob, 99));

        var error = await Assert.ThrowsAsync<PostgresException>(() => transaction.CommitAsync(Ct));

        Assert.Equal("LDG01", error.SqlState);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task A_transaction_with_fewer_than_two_entries_is_rejected_at_commit_with_LDG02(int entries)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var bob = await Accounts.PlayerAsync(db, 2, 0, Ct);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        await using var connection = await db.App.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        var id = await InsertTransactionAsync(connection, transaction, "raw:short:0001");
        if (entries == 1)
        {
            // Unbalanced as well; LDG02 still answers first because the transaction's check was queued first.
            await InsertEntriesAsync(connection, transaction, id, new Posting(bob, 100));
        }

        var error = await Assert.ThrowsAsync<PostgresException>(() => transaction.CommitAsync(Ct));

        Assert.Equal("LDG02", error.SqlState);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
    }

    [Fact]
    public async Task An_entry_for_an_account_that_does_not_exist_is_rejected()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var alice = await Accounts.PlayerAsync(db, 1, Opening, Ct);
        var missing = await LedgerProbe.MissingAccountAsync(db, Ct);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        await using var connection = await db.App.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        var id = await InsertTransactionAsync(connection, transaction, "raw:ghost:0001");

        var error = await Assert.ThrowsAsync<PostgresException>(
            () => InsertEntriesAsync(connection, transaction, id, new Posting(alice, -100), new Posting(missing, 100)));

        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, error.SqlState);
        await transaction.RollbackAsync(Ct);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
    }

    [Fact]
    public async Task The_database_itself_rejects_a_second_transaction_with_the_same_idempotency_key()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var alice = await Accounts.PlayerAsync(db, 1, 0, Ct);
        await db.Ledger.PostAsync(Commands.Issue("issue:unique:0001", issuance, alice, Opening), Ct);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        // A plain INSERT, no ON CONFLICT: what the UNIQUE constraint does on its own.
        await using var connection = await db.App.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        var error = await Assert.ThrowsAsync<PostgresException>(
            () => InsertTransactionAsync(connection, transaction, "issue:unique:0001"));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, error.SqlState);
        Assert.Equal("uq_transaction_idempotency_key", error.ConstraintName);
        await transaction.RollbackAsync(Ct);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
    }

    [Fact]
    public async Task A_transaction_without_an_idempotency_key_is_rejected()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        await using var connection = await db.App.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        var error = await Assert.ThrowsAsync<PostgresException>(() => InsertTransactionAsync(connection, transaction, null));

        Assert.Equal(PostgresErrorCodes.NotNullViolation, error.SqlState);
    }

    /// <summary>
    /// Runs as the OWNER on purpose: the runtime role cannot write a balance at all (privileges), so only a role that
    /// can write it shows the CHECK itself holds — for every kind, against the closed list of kinds that may go negative.
    /// </summary>
    [Fact]
    public async Task Only_house_capital_and_coin_issuance_can_hold_a_negative_balance_even_when_the_owner_writes_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var accepted = new List<AccountKind>();
        var refused = new List<AccountKind>();

        foreach (var kind in Enum.GetValues<AccountKind>())
        {
            var account = await AnAccountOfKindAsync(db, kind);
            await using var connection = await db.Admin.OpenConnectionAsync(Ct);
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            await using var update = new NpgsqlCommand("UPDATE ledger.account SET balance = -1 WHERE id = $1", connection, transaction);
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = account.Value });
            try
            {
                Assert.Equal(1, await update.ExecuteNonQueryAsync(Ct));
                accepted.Add(kind);
            }
            catch (PostgresException ex) when (ex is { SqlState: PostgresErrorCodes.CheckViolation, ConstraintName: "ck_account_balance_non_negative" })
            {
                refused.Add(kind);
            }

            await transaction.RollbackAsync(Ct);
        }

        // CLAUDE.md 3.1 #1: a closed list. Widening it must be a deliberate change, here too.
        AccountKind[] mayGoNegative = [AccountKind.HouseCapital, AccountKind.CoinIssuance];
        Assert.Equal(mayGoNegative, accepted);
        Assert.Equal(Enum.GetValues<AccountKind>().Except(mayGoNegative), refused);
    }

    /// <summary>The owner again: inserting a player account that starts below zero is refused by the CHECK, not by a privilege.</summary>
    [Fact]
    public async Task A_player_account_cannot_be_inserted_with_a_negative_balance_even_by_the_owner()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        await using var insert = db.Admin.CreateCommand(
            "INSERT INTO ledger.account (kind, allow_negative, singleton, owner_id, balance) VALUES (1, false, false, 4242, -1)");
        var error = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync(Ct));

        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        Assert.Equal("ck_account_balance_non_negative", error.ConstraintName);
    }

    /// <summary>
    /// The permission to go negative belongs to the KIND (composite foreign key), so not even the owner can grant it
    /// to one account.
    /// </summary>
    [Fact]
    public async Task An_account_cannot_be_flagged_to_go_negative_unless_its_kind_allows_it_even_by_the_owner()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var alice = await Accounts.PlayerAsync(db, 1, 0, Ct);

        await using var update = db.Admin.CreateCommand("UPDATE ledger.account SET allow_negative = true WHERE id = $1");
        update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = alice.Value });
        var error = await Assert.ThrowsAsync<PostgresException>(() => update.ExecuteNonQueryAsync(Ct));

        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, error.SqlState);
        Assert.Equal("fk_account_kind", error.ConstraintName);
    }

    /// <summary>A balance changes only through an entry; nor can the runtime role hand an account, money included, to someone else.</summary>
    [Theory]
    [InlineData("UPDATE ledger.account SET balance = balance + 1000000 WHERE id = $1")]
    [InlineData("UPDATE ledger.account SET owner_id = 999999 WHERE id = $1")]
    public async Task The_runtime_role_cannot_change_an_account_except_by_posting(string sql)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var alice = await Accounts.PlayerAsync(db, 1, Opening, Ct);

        await using var update = db.App.CreateCommand(sql);
        update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = alice.Value });
        var error = await Assert.ThrowsAsync<PostgresException>(() => update.ExecuteNonQueryAsync(Ct));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        Assert.Equal(Opening, await db.Ledger.GetBalanceAsync(alice, Ct));
    }

    /// <summary>System kinds have their single account from the migration; other kinds get one for an arbitrary owner.</summary>
    private static async Task<AccountId> AnAccountOfKindAsync(TestDatabase db, AccountKind kind)
    {
        await using var existing = db.Admin.CreateCommand("SELECT min(a.id) FROM ledger.account AS a WHERE a.kind = $1");
        existing.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)kind });
        return await existing.ExecuteScalarAsync(Ct) is long id
            ? new AccountId(id)
            : await db.Ledger.EnsureAccountAsync(kind, 4242, Ct);
    }

    private static async Task<long> InsertTransactionAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string? key)
    {
        await using var insert = new NpgsqlCommand(
            "INSERT INTO ledger.transaction (idempotency_key, kind, intent_hash) VALUES ($1, $2, $3) RETURNING id",
            connection,
            transaction);
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = key is null ? DBNull.Value : key });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)TransactionKind.Transfer });
        insert.Parameters.Add(new NpgsqlParameter
        {
            NpgsqlDbType = NpgsqlDbType.Bytea,
            Value = SHA256.HashData(Encoding.UTF8.GetBytes(key ?? "no key")),
        });
        return (long)(await insert.ExecuteScalarAsync(Ct))!;
    }

    /// <summary>One INSERT statement per call, all rows at once — no netting, no ordering, no checks of our own.</summary>
    private static async Task InsertEntriesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        long transactionId,
        params Posting[] entries)
    {
        var rows = string.Join(", ", entries.Select((_, i) => $"($1, ${(2 * i) + 2}, ${(2 * i) + 3})"));
        await using var insert = new NpgsqlCommand(
            $"INSERT INTO ledger.entry (transaction_id, account_id, amount) VALUES {rows}",
            connection,
            transaction);
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = transactionId });
        foreach (var entry in entries)
        {
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = entry.Account.Value });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = entry.Amount });
        }

        await insert.ExecuteNonQueryAsync(Ct);
    }
}
