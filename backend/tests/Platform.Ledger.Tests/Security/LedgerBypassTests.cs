using System.Globalization;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Security;

/// <summary>
/// Attacks on the ledger by the RUNTIME role through raw SQL, bypassing PostgresLedger. The database itself
/// must make each of them impossible; the C# code being correct is not enough. Found by adversarial review.
/// </summary>
public sealed class LedgerBypassTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// INSERT ... ON CONFLICT DO NOTHING fires BEFORE ROW triggers for the proposed row and only then discards
    /// it on conflict. A trigger with side effects in BEFORE would change the balance of a row never inserted.
    /// </summary>
    [Fact]
    public async Task On_conflict_do_nothing_cannot_change_a_balance_without_an_entry()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var player = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 7, Ct);

        await using (var connection = await db.App.OpenConnectionAsync(Ct))
        await using (var transaction = await connection.BeginTransactionAsync(Ct))
        {
            var ledgerTransaction = await ScalarAsync<long>(connection, transaction,
                "INSERT INTO ledger.transaction (idempotency_key, kind, intent_hash) " +
                "VALUES ('probe:on-conflict:0001', 10, decode(repeat('00', 32), 'hex')) RETURNING id");
            await ExecuteAsync(connection, transaction,
                $"INSERT INTO ledger.entry (transaction_id, account_id, amount) VALUES " +
                $"({ledgerTransaction}, {player}, 1), ({ledgerTransaction}, {issuance}, -1)");

            try
            {
                // The probe targets the HIGHEST account of the transaction, so it passes every BEFORE check
                // (ascending order included) and reaches the conflict that discards it.
                await ExecuteAsync(connection, transaction,
                    $"INSERT INTO ledger.entry (transaction_id, account_id, amount) " +
                    $"VALUES ({ledgerTransaction}, {issuance}, 1000000000) ON CONFLICT DO NOTHING");
                await transaction.CommitAsync(Ct);
            }
            catch (PostgresException)
            {
                // Rejecting the statement is a correct outcome; the invariant below is what must hold.
            }
        }

        Assert.Equal(0L, await AccountsOutOfBalanceAsync(db));
        Assert.True(await db.Ledger.GetBalanceAsync(issuance, Ct) >= -1);
        Assert.True(await db.Ledger.GetBalanceAsync(player, Ct) <= 1);
    }

    /// <summary>
    /// A second issuance account would mint coins invisible on the canonical one. Every way of declaring the
    /// row must be refused by a CONSTRAINT (not merely by a missing column), so the rule cannot be bypassed.
    /// </summary>
    [Theory]
    [InlineData((short)AccountKind.CoinIssuance, true, 424242L, PostgresErrorCodes.CheckViolation)]
    [InlineData((short)AccountKind.CoinIssuance, false, 424242L, PostgresErrorCodes.ForeignKeyViolation)]
    [InlineData((short)AccountKind.HouseCapital, true, 424242L, PostgresErrorCodes.CheckViolation)]
    [InlineData((short)AccountKind.HouseCapital, false, 424242L, PostgresErrorCodes.ForeignKeyViolation)]
    [InlineData((short)AccountKind.CoinIssuance, true, null, PostgresErrorCodes.UniqueViolation)]
    public async Task Runtime_role_cannot_open_a_second_account_that_may_go_negative(
        short kind, bool singleton, long? owner, string expectedSqlState)
    {
        await using var db = await fixture.CreateDatabaseAsync();

        await using var command = db.App.CreateCommand(
            "INSERT INTO ledger.account (kind, allow_negative, singleton, owner_id, asset) VALUES ($1, true, $2, $3, 1)");
        command.Parameters.Add(new NpgsqlParameter { Value = kind });
        command.Parameters.Add(new NpgsqlParameter { Value = singleton });
        command.Parameters.Add(new NpgsqlParameter { Value = owner is { } o ? o : DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Bigint });
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));

        Assert.Equal(expectedSqlState, error.SqlState);
    }

    /// <summary>Minting must be recognisable: only coin_issue transactions may touch coin_issuance.</summary>
    [Fact]
    public async Task Coin_issuance_can_only_be_used_by_coin_issue_transactions()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var player = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 7, Ct);

        var disguised = LedgerCommand.Create(
            IdempotencyKey.From("transfer:disguised-mint:0001"),
            TransactionKind.Transfer,
            [new Posting(issuance, -500), new Posting(player, 500)]);

        // Final, not "retry": a caller following the error contract must stop here, not resend forever.
        var error = await Assert.ThrowsAsync<LedgerInvariantViolationException>(() => db.Ledger.PostAsync(disguised, Ct));
        Assert.Equal("LDG05", Assert.IsType<PostgresException>(error.InnerException).SqlState);
        Assert.Equal(0, await db.Ledger.GetBalanceAsync(player, Ct));
    }

    /// <summary>
    /// The "same database transaction" guard must not be a timestamp: transaction start times are not unique.
    /// Simulate a collision by giving a committed ledger transaction the start time of another session.
    /// </summary>
    [Fact]
    public async Task Entries_cannot_be_appended_to_a_committed_transaction_even_with_a_matching_start_time()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var alice = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1, Ct);
        var bob = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 2, Ct);
        var committed = await db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From("issue:collision:0001"), TransactionKind.CoinIssue,
                [new Posting(issuance, -100), new Posting(alice, 100)]),
            Ct);

        await using var connection = await db.App.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        var sessionStart = await ScalarAsync<DateTime>(connection, transaction, "SELECT now()");
        await using (var forge = db.Admin.CreateCommand("UPDATE ledger.transaction SET created_at = $1 WHERE id = $2"))
        {
            forge.Parameters.Add(new NpgsqlParameter { Value = sessionStart });
            forge.Parameters.Add(new NpgsqlParameter { Value = committed.TransactionId });
            await forge.ExecuteNonQueryAsync(Ct);
        }

        var error = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connection, transaction,
            $"INSERT INTO ledger.entry (transaction_id, account_id, amount) VALUES " +
            $"({committed.TransactionId}, {alice}, -1), ({committed.TransactionId}, {bob}, 1)"));

        Assert.Equal("LDG03", error.SqlState);
    }

    /// <summary>
    /// xid8 values are unique only within one cluster's lifetime: after a logical restore into a new cluster, later
    /// transactions reach the created_xid of restored rows (round-2 review). Simulate it by giving a committed ledger
    /// transaction the xid8 of another session's open transaction: appending to it must still be refused.
    /// </summary>
    [Fact]
    public async Task Entries_cannot_be_appended_to_a_committed_transaction_even_with_a_matching_transaction_id()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var alice = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1, Ct);
        var bob = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 2, Ct);
        var committed = await db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From("issue:xid-reuse:0001"), TransactionKind.CoinIssue,
                [new Posting(issuance, -100), new Posting(alice, 100)]),
            Ct);

        await using var connection = await db.App.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        var sessionXid = await ScalarAsync<string>(connection, transaction, "SELECT pg_current_xact_id()::text");
        await using (var forge = db.Admin.CreateCommand("UPDATE ledger.transaction SET created_xid = $1::xid8 WHERE id = $2"))
        {
            forge.Parameters.Add(new NpgsqlParameter { Value = sessionXid });
            forge.Parameters.Add(new NpgsqlParameter { Value = committed.TransactionId });
            Assert.Equal(1, await forge.ExecuteNonQueryAsync(Ct));
        }

        var error = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connection, transaction,
            $"INSERT INTO ledger.entry (transaction_id, account_id, amount) VALUES " +
            $"({committed.TransactionId}, {alice}, -1), ({committed.TransactionId}, {bob}, 1)"));

        Assert.Equal("LDG03", error.SqlState);
    }

    /// <summary>
    /// Any role may fire pending deferred checks early with SET CONSTRAINTS ... IMMEDIATE. Round 3 queued the balance
    /// check once per ledger transaction: firing it while the transaction balanced, then appending an unpaid entry,
    /// minted 1,000,000 on a scratch database. Appended above every account of the transaction, the entry must be
    /// caught by its own balance check (LDG01); appended below, it would escape a check made only by the
    /// highest-account entry, so the ascending-order rule must refuse it (LDG06).
    /// </summary>
    [Theory]
    [InlineData(true, "LDG01")]
    [InlineData(false, "LDG06")]
    public async Task Firing_the_deferred_checks_early_cannot_let_an_unbalancing_entry_through(bool appendAbove, string refusal)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var victim = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1, Ct);
        var thief = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 2, Ct);
        var capital = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        var promo = await db.Ledger.EnsureAccountAsync(AccountKind.PromoBudget, null, Ct);
        Assert.True(victim.Value < thief.Value && thief.Value < capital.Value && capital.Value < promo.Value,
            "the attack needs these accounts in this order");
        var appended = appendAbove ? promo : thief;

        await using var connection = await db.App.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        var ledgerTransaction = await ScalarAsync<long>(connection, transaction,
            "INSERT INTO ledger.transaction (idempotency_key, kind, intent_hash) " +
            "VALUES ('transfer:early-check:0001', 1, decode(repeat('00', 32), 'hex')) RETURNING id");
        await ExecuteAsync(connection, transaction,
            $"INSERT INTO ledger.entry (transaction_id, account_id, amount) VALUES ({ledgerTransaction}, {victim}, 100)");
        await ExecuteAsync(connection, transaction,
            $"INSERT INTO ledger.entry (transaction_id, account_id, amount) VALUES ({ledgerTransaction}, {capital}, -100)");
        // The checks pending so far fire now, on a balanced transaction...
        await ExecuteAsync(connection, transaction, "SET CONSTRAINTS ALL IMMEDIATE");
        await ExecuteAsync(connection, transaction, "SET CONSTRAINTS ALL DEFERRED");

        // ...and nobody pays for this one: refused when inserted, or at COMMIT.
        var error = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await ExecuteAsync(connection, transaction,
                $"INSERT INTO ledger.entry (transaction_id, account_id, amount) VALUES ({ledgerTransaction}, {appended}, 1000000)");
            await transaction.CommitAsync(Ct);
        });

        Assert.Equal(refusal, error.SqlState);
        Assert.Equal(0, await db.Ledger.GetBalanceAsync(appended, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account"));
    }

    /// <summary>
    /// Entries of a ledger transaction arrive in ascending account order (LDG06): the deadlock-free lock order, and
    /// what lets only the highest-account entry's check sum the transaction.
    /// </summary>
    [Fact]
    public async Task Entries_must_arrive_in_ascending_account_order()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 1, Ct);
        var capital = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);

        await using var connection = await db.App.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        var ledgerTransaction = await ScalarAsync<long>(connection, transaction,
            "INSERT INTO ledger.transaction (idempotency_key, kind, intent_hash) " +
            "VALUES ('transfer:descending:0001', 1, decode(repeat('00', 32), 'hex')) RETURNING id");
        await ExecuteAsync(connection, transaction,
            $"INSERT INTO ledger.entry (transaction_id, account_id, amount) VALUES ({ledgerTransaction}, {capital}, -100)");

        var error = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connection, transaction,
            $"INSERT INTO ledger.entry (transaction_id, account_id, amount) VALUES ({ledgerTransaction}, {player}, 100)"));

        Assert.Equal("LDG06", error.SqlState);
    }

    /// <summary>SECURITY DEFINER code must not run with superuser rights: one future mistake would grant them.</summary>
    [Fact]
    public async Task No_security_definer_function_is_owned_by_a_superuser()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        var offenders = await db.ScalarAsync<long>(
            "SELECT count(*) FROM pg_proc AS p JOIN pg_roles AS r ON r.oid = p.proowner " +
            "WHERE p.prosecdef AND r.rolsuper");

        Assert.Equal(0L, offenders);
    }

    /// <summary>
    /// The runtime role is cluster-wide and may pre-exist: the migration must enforce its attributes and give it
    /// timeouts, so a stuck session cannot hold locks on shared accounts forever.
    /// </summary>
    [Fact]
    public async Task Runtime_role_is_demoted_limited_and_has_timeouts()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>(
            "SELECT rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls FROM pg_roles WHERE rolname = 'platform_app'"));
        Assert.True(await db.ScalarAsync<int>("SELECT rolconnlimit FROM pg_roles WHERE rolname = 'platform_app'") > 0);
        Assert.Equal(0L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM pg_auth_members WHERE member = 'platform_app'::regrole"));

        var settings = await db.ScalarAsync<string[]>(
            "SELECT coalesce(array_agg(s ORDER BY s), '{}') FROM pg_db_role_setting AS d, unnest(d.setconfig) AS s " +
            "WHERE d.setrole = 'platform_app'::regrole AND d.setdatabase = 0");
        Assert.Contains(settings, s => s.StartsWith("idle_in_transaction_session_timeout=", StringComparison.Ordinal));
        Assert.Contains(settings, s => s.StartsWith("lock_timeout=", StringComparison.Ordinal));
        Assert.Contains(settings, s => s.StartsWith("statement_timeout=", StringComparison.Ordinal));
    }

    /// <summary>
    /// The migration refuses a cluster where a ledger role has a membership in either direction (round-2 review: a
    /// member of ledger_definer inherits UPDATE on balances). Roles are cluster-wide, so the membership is given to
    /// a throwaway role, for the migration of a new database of the same cluster only, under the cluster setup lock
    /// (<see cref="PostgresFixture.MigrateNewDatabaseWhileAsync"/>). In this class because one case makes platform_app a
    /// member while it runs, which the demotion test above would see.
    /// </summary>
    [Theory]
    [InlineData("GRANT ledger_definer TO {0}", "REVOKE ledger_definer FROM {0}", "{0} is a member of ledger_definer")]
    [InlineData("GRANT platform_app TO {0}", "REVOKE platform_app FROM {0}", "{0} is a member of platform_app")]
    [InlineData("GRANT {0} TO platform_app", "REVOKE {0} FROM platform_app", "platform_app is a member of {0}")]
    public async Task Migration_refuses_a_ledger_role_membership_in_either_direction(string grant, string revoke, string expected)
    {
        var role = $"test_role_{Guid.NewGuid():N}";

        var error = await fixture.MigrateNewDatabaseWhileAsync(
            admin => ExecuteAsync(admin, $"CREATE ROLE {role} NOLOGIN; {string.Format(CultureInfo.InvariantCulture, grant, role)}"),
            admin => ExecuteAsync(admin, $"{string.Format(CultureInfo.InvariantCulture, revoke, role)}; DROP ROLE {role}"));

        var refusal = Assert.IsType<PostgresException>(error);
        Assert.Equal(PostgresErrorCodes.RaiseException, refusal.SqlState);
        Assert.Contains(string.Format(CultureInfo.InvariantCulture, expected, role), refusal.MessageText, StringComparison.Ordinal);
    }

    /// <summary>What keeps the cluster change of the test above from other assemblies' fixtures: the cluster setup lock, held throughout.</summary>
    [Fact]
    public async Task A_cluster_changed_for_a_migration_is_changed_and_restored_under_the_cluster_setup_lock()
    {
        bool? freeWhileChanging = null, freeWhileRestoring = null;

        await fixture.MigrateNewDatabaseWhileAsync(
            async admin => freeWhileChanging = await ClusterSetupLockFreeAsync(admin),
            async admin => freeWhileRestoring = await ClusterSetupLockFreeAsync(admin));

        Assert.Equal((false, false), (freeWhileChanging, freeWhileRestoring));
    }

    /// <summary>Whether another session could take the cluster setup lock now (released at once if it could).</summary>
    private static async Task<bool> ClusterSetupLockFreeAsync(NpgsqlDataSource admin)
    {
        await using var command = admin.CreateCommand(
            $"SELECT pg_try_advisory_lock({PostgresFixture.ClusterSetupLockKey}) AND pg_advisory_unlock({PostgresFixture.ClusterSetupLockKey})");
        return (bool)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task ExecuteAsync(NpgsqlDataSource dataSource, string sql)
    {
        await using var command = dataSource.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static Task<long> AccountsOutOfBalanceAsync(TestDatabase db) =>
        db.ScalarAsync<long>(
            "SELECT count(*) FROM ledger.account AS a WHERE a.balance <> " +
            "coalesce((SELECT sum(e.amount) FROM ledger.entry AS e WHERE e.account_id = a.id), 0)");

    private static async Task<T> ScalarAsync<T>(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
