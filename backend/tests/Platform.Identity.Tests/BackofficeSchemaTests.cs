using Npgsql;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// What the database guarantees about the admin panel's login role (backoffice_app), whatever the host code does. It is a
/// hardened login role that is a member of nothing, and its grants are EXACTLY the current set:
///   * Phase 1 (V030): the backoffice tables and the append-only audit log.
///   * Phase 2 (V034): read-only on identity (players, kinds, labels) — but NEVER password_hash — and on ledger.account
///     for balances, with UPDATE only on identity.player.label.
///   * Phase 3 (V036): read game.game_switch and the openability signals (game.lease, game.card_game), with UPDATE only on
///     the switch's own columns — no other game table.
///   * Set-result (V037): read/create/cancel game.taixiu_result_override (column-level INSERT, UPDATE only its status), and
///     EXECUTE the narrow command-time gate game.live_round_has_real_bettor — still with NO direct read of the round or bet
///     tables (the gate is a SECURITY DEFINER function owned by the migrator).
/// Nothing wider: the audit log stays append-only, and the role still cannot write money, read a password hash, or reach
/// the game round tables.
///
/// When a later phase widens these grants (a ledger adjustment in Phase 4), this test is the place that says what changed.
/// </summary>
public sealed class BackofficeSchemaTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Backoffice_app_is_a_hardened_login_role_that_is_a_member_of_nothing()
    {
        await using var db = await fixture.ReadOnlyDatabaseAsync();

        var attributes = await db.ScalarAsync<string>(
            """
            SELECT format('login=%s super=%s createdb=%s createrole=%s repl=%s bypassrls=%s inherit=%s connlimit=%s',
                          rolcanlogin::text, rolsuper::text, rolcreatedb::text, rolcreaterole::text,
                          rolreplication::text, rolbypassrls::text, rolinherit::text, rolconnlimit)
              FROM pg_catalog.pg_roles WHERE rolname = 'backoffice_app'
            """);
        Assert.Equal("login=true super=false createdb=false createrole=false repl=false bypassrls=false inherit=false connlimit=20", attributes);

        // A member of backoffice_app would borrow its rights; backoffice_app a member of another role would borrow that role's.
        var memberships = await db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_catalog.pg_auth_members
             WHERE member = 'backoffice_app'::regrole OR roleid = 'backoffice_app'::regrole
            """);
        Assert.Equal(0, memberships);
    }

    [Theory]
    [InlineData("backoffice", true)]
    [InlineData("audit", true)]
    [InlineData("identity", true)]   // Phase 2: the player directory.
    [InlineData("ledger", true)]     // Phase 2: balances (read only).
    [InlineData("game", true)]       // Phase 3: game open/close.
    [InlineData("outbox", false)]
    [InlineData("report", true)]     // V212: the admin reads the reconciliation runs (report.reconcile_run).
    public async Task Schema_usage_is_the_current_set(string schema, bool expected)
    {
        await using var db = await fixture.ReadOnlyDatabaseAsync();
        Assert.Equal(expected, await db.ScalarAsync<bool>($"SELECT has_schema_privilege('backoffice_app', '{schema}', 'USAGE')"));
    }

    [Theory]
    // Closed lists and the role graph: read only.
    [InlineData("backoffice.permission", "SELECT", true)]
    [InlineData("backoffice.permission", "INSERT", false)]
    [InlineData("backoffice.role", "SELECT", true)]
    [InlineData("backoffice.role", "INSERT", false)]
    [InlineData("backoffice.role", "UPDATE", false)]
    [InlineData("backoffice.role", "DELETE", false)]
    [InlineData("backoffice.role_permission", "SELECT", true)]
    [InlineData("backoffice.role_permission", "INSERT", false)]
    // Who holds which role: read and assign (the bootstrap), never un-assign yet.
    [InlineData("backoffice.user_role", "SELECT", true)]
    [InlineData("backoffice.user_role", "INSERT", true)]
    [InlineData("backoffice.user_role", "DELETE", false)]
    // Admin users: read and create; no table-wide INSERT/UPDATE (column-only, below), never DELETE.
    [InlineData("backoffice.admin_user", "SELECT", true)]
    [InlineData("backoffice.admin_user", "INSERT", false)]
    [InlineData("backoffice.admin_user", "UPDATE", false)]
    [InlineData("backoffice.admin_user", "DELETE", false)]
    // Sessions: read, create (column-only), update (column-only), and delete (housekeeping).
    [InlineData("backoffice.session", "SELECT", true)]
    [InlineData("backoffice.session", "INSERT", false)]
    [InlineData("backoffice.session", "UPDATE", false)]
    [InlineData("backoffice.session", "DELETE", true)]
    // Audit: read and append (column-only), never change or remove.
    [InlineData("audit.event", "SELECT", true)]
    [InlineData("audit.event", "INSERT", false)]
    [InlineData("audit.event", "UPDATE", false)]
    [InlineData("audit.event", "DELETE", false)]
    [InlineData("audit.event", "TRUNCATE", false)]
    // Players (Phase 2): read the directory and the lookups; no table-wide SELECT (column-only, below), never insert,
    // update (except the label column, below) or delete a player.
    [InlineData("identity.player", "INSERT", false)]
    [InlineData("identity.player", "UPDATE", false)]
    [InlineData("identity.player", "DELETE", false)]
    [InlineData("identity.player_kind", "SELECT", true)]
    [InlineData("identity.player_label", "SELECT", true)]
    // Balances (Phase 2): read ledger.account; never write it (money moves only through the ledger's trigger).
    [InlineData("ledger.account", "SELECT", true)]
    [InlineData("ledger.account", "INSERT", false)]
    [InlineData("ledger.account", "UPDATE", false)]
    [InlineData("ledger.account", "DELETE", false)]
    // Games (Phase 3): read every switch and the openability signals; toggle is column-level UPDATE (below), so no
    // table-wide UPDATE; never insert or delete a switch; lease and card_game are read only.
    [InlineData("game.game_switch", "SELECT", true)]
    [InlineData("game.game_switch", "INSERT", false)]
    [InlineData("game.game_switch", "UPDATE", false)]
    [InlineData("game.game_switch", "DELETE", false)]
    [InlineData("game.lease", "SELECT", true)]
    [InlineData("game.lease", "UPDATE", false)]
    [InlineData("game.card_game", "SELECT", true)]
    // Set-result (V037): the override control table — read, with column-level writes (below); never table-wide INSERT/UPDATE or DELETE.
    [InlineData("game.taixiu_result_override", "SELECT", true)]
    [InlineData("game.taixiu_result_override", "INSERT", false)]
    [InlineData("game.taixiu_result_override", "UPDATE", false)]
    [InlineData("game.taixiu_result_override", "DELETE", false)]
    // The maintenance schedule (B10, V561): read both; written only through game.admin_*_maintenance_* (maintenance_admin), audited by the page.
    [InlineData("game.maintenance_window", "SELECT", true)]
    [InlineData("game.maintenance_window", "INSERT", false)]
    [InlineData("game.maintenance_window", "UPDATE", false)]
    [InlineData("game.maintenance_window", "DELETE", false)]
    [InlineData("game.maintenance_pass", "SELECT", true)]
    [InlineData("game.maintenance_pass", "INSERT", false)]
    [InlineData("game.maintenance_pass", "DELETE", false)]
    // The house funds (V582, kept until step 4): read the moves and write a waiting one column by column (below); never change or remove
    // one, never read a fund or a round's commitment — the windows are definer functions of admin_board_reader: game.house_fund_admin,
    // and since V770 (no fund: the house pays MD5 out of its capital) the page's, game.taixiu_md5_admin.
    [InlineData("game.house_fund_move", "SELECT", true)]
    [InlineData("game.house_fund_move", "INSERT", false)]
    [InlineData("game.house_fund_move", "UPDATE", false)]
    [InlineData("game.house_fund_move", "DELETE", false)]
    [InlineData("game.house_fund", "SELECT", false)]
    [InlineData("game.taixiu_md5_round", "SELECT", false)]
    [InlineData("game.taixiu_md5_closed", "SELECT", false)]
    public async Task Table_privileges_are_the_current_set(string table, string privilege, bool expected)
    {
        await using var db = await fixture.ReadOnlyDatabaseAsync();
        Assert.Equal(expected, await db.ScalarAsync<bool>($"SELECT has_table_privilege('backoffice_app', '{table}', '{privilege}')"));
    }

    [Theory]
    // admin_user is created column by column; its username (the login handle), id and created_at are never written by the role.
    [InlineData("backoffice.admin_user", "username", "INSERT", true)]
    [InlineData("backoffice.admin_user", "password_hash", "INSERT", true)]
    [InlineData("backoffice.admin_user", "totp_secret", "INSERT", true)]
    [InlineData("backoffice.admin_user", "status", "INSERT", true)]
    [InlineData("backoffice.admin_user", "id", "INSERT", false)]
    [InlineData("backoffice.admin_user", "created_at", "INSERT", false)]
    // ...and updated only in its mutable columns: never the username, id or created_at.
    [InlineData("backoffice.admin_user", "password_hash", "UPDATE", true)]
    [InlineData("backoffice.admin_user", "totp_secret", "UPDATE", true)]
    [InlineData("backoffice.admin_user", "status", "UPDATE", true)]
    [InlineData("backoffice.admin_user", "last_login_at", "UPDATE", true)]
    [InlineData("backoffice.admin_user", "totp_last_step", "UPDATE", true)]
    [InlineData("backoffice.admin_user", "totp_last_step", "INSERT", false)]
    [InlineData("backoffice.admin_user", "username", "UPDATE", false)]
    [InlineData("backoffice.admin_user", "created_at", "UPDATE", false)]
    // session: the token, its owner and the two ends are set once at creation; only the activity columns change after — and the end of a
    // step-up (B6, V559).
    [InlineData("backoffice.session", "token_hash", "INSERT", true)]
    [InlineData("backoffice.session", "absolute_expires_at", "INSERT", true)]
    [InlineData("backoffice.session", "created_at", "INSERT", false)]
    [InlineData("backoffice.session", "idle_expires_at", "UPDATE", true)]
    [InlineData("backoffice.session", "revoked_at", "UPDATE", true)]
    [InlineData("backoffice.session", "elevated_until", "UPDATE", true)]
    [InlineData("backoffice.session", "elevated_until", "INSERT", false)]
    [InlineData("backoffice.session", "token_hash", "UPDATE", false)]
    [InlineData("backoffice.session", "user_id", "UPDATE", false)]
    // audit.event: occurred_at is the server's clock, not the caller's — it is never writable, so no entry can be backdated.
    [InlineData("audit.event", "action", "INSERT", true)]
    [InlineData("audit.event", "actor_user_id", "INSERT", true)]
    [InlineData("audit.event", "detail", "INSERT", true)]
    [InlineData("audit.event", "occurred_at", "INSERT", false)]
    [InlineData("audit.event", "id", "INSERT", false)]
    // Players (Phase 2): read the non-secret columns and set only the label. The password hash is NEVER readable here.
    [InlineData("identity.player", "username", "SELECT", true)]
    [InlineData("identity.player", "display_name", "SELECT", true)]
    [InlineData("identity.player", "kind", "SELECT", true)]
    [InlineData("identity.player", "label", "SELECT", true)]
    [InlineData("identity.player", "password_hash", "SELECT", false)]
    [InlineData("identity.player", "label", "UPDATE", true)]
    [InlineData("identity.player", "username", "UPDATE", false)]
    [InlineData("identity.player", "status", "UPDATE", false)]
    [InlineData("identity.player", "label", "INSERT", false)]
    // game.game_switch (Phase 3): toggle the state and its stamp columns; never the game_id, and never insert.
    [InlineData("game.game_switch", "open", "UPDATE", true)]
    [InlineData("game.game_switch", "changed_by", "UPDATE", true)]
    [InlineData("game.game_switch", "note", "UPDATE", true)]
    [InlineData("game.game_switch", "game_id", "UPDATE", false)]
    [InlineData("game.game_switch", "open", "INSERT", false)]
    // Set-result (V037): a new override is always pending (status defaults) — the role writes the dice, who set it and the
    // note, never the status, id, created_at or the applied_* columns; and it may UPDATE only the status (to cancel).
    [InlineData("game.taixiu_result_override", "game_id", "INSERT", true)]
    [InlineData("game.taixiu_result_override", "die1", "INSERT", true)]
    [InlineData("game.taixiu_result_override", "created_by", "INSERT", true)]
    [InlineData("game.taixiu_result_override", "note", "INSERT", true)]
    [InlineData("game.taixiu_result_override", "status", "INSERT", false)]
    [InlineData("game.taixiu_result_override", "applied_round_id", "INSERT", false)]
    [InlineData("game.taixiu_result_override", "created_at", "INSERT", false)]
    [InlineData("game.taixiu_result_override", "status", "UPDATE", true)]
    [InlineData("game.taixiu_result_override", "die1", "UPDATE", false)]
    [InlineData("game.taixiu_result_override", "applied_round_id", "UPDATE", false)]
    // The card games' section (V210): read the tables, rounds (with their record), seats; never a seat's login address or
    // device, and never write any of it (its actions go through functions of their own).
    [InlineData("game.card_table", "status", "SELECT", true)]
    [InlineData("game.card_table", "close_requested_at", "UPDATE", false)]
    [InlineData("game.card_round", "record", "SELECT", true)]
    [InlineData("game.card_round", "status", "UPDATE", false)]
    [InlineData("game.card_round_seat", "net", "SELECT", true)]
    [InlineData("game.card_round_seat", "login_ip", "SELECT", false)]
    [InlineData("game.card_round_seat", "device_id", "SELECT", false)]
    [InlineData("game.card_seat", "left_at", "SELECT", true)]
    [InlineData("game.card_seat", "left_at", "UPDATE", false)]
    // The Slot section (V470–): everything through game.slot_admin_* (admin_board_reader); never a session's state or a step's shown
    // directly — what an open session drew ahead reaches the page through one function alone (docs/THIET-KE-ADMIN-SLOT.md §7).
    [InlineData("game.cc30_slot_session", "state", "SELECT", false)]
    [InlineData("game.cc30_slot_step", "shown", "SELECT", false)]
    [InlineData("game.slot_spin", "symbols", "SELECT", false)]
    // A house fund move: V582 gave the admin the five columns a request names; V770 revoked them all (Tài Xỉu MD5 has no fund; the lead's
    // money review of M1, 2026-12-17) — no move is written any more. Never its answer, its time, its id.
    [InlineData("game.house_fund_move", "game_id", "INSERT", false)]
    [InlineData("game.house_fund_move", "amount", "INSERT", false)]
    [InlineData("game.house_fund_move", "requested_by", "INSERT", false)]
    [InlineData("game.house_fund_move", "note", "INSERT", false)]
    [InlineData("game.house_fund_move", "request_id", "INSERT", false)]
    [InlineData("game.house_fund_move", "status", "INSERT", false)]
    [InlineData("game.house_fund_move", "fund_after", "INSERT", false)]
    [InlineData("game.house_fund_move", "answer", "INSERT", false)]
    [InlineData("game.house_fund_move", "done_at", "INSERT", false)]
    [InlineData("game.house_fund_move", "requested_at", "INSERT", false)]
    [InlineData("game.house_fund_move", "id", "INSERT", false)]
    [InlineData("game.house_fund_move", "status", "UPDATE", false)]
    public async Task Column_privileges_are_the_current_set(string table, string column, string privilege, bool expected)
    {
        await using var db = await fixture.ReadOnlyDatabaseAsync();
        Assert.Equal(expected, await db.ScalarAsync<bool>($"SELECT has_column_privilege('backoffice_app', '{table}', '{column}', '{privilege}')"));
    }

    [Fact]
    public async Task Backoffice_app_may_execute_the_set_result_gate_but_a_role_without_the_grant_may_not()
    {
        await using var db = await fixture.ReadOnlyDatabaseAsync();

        // The command-time gate (V037) is a SECURITY DEFINER function: EXECUTE was revoked from PUBLIC and granted only to
        // backoffice_app, so a role with no grant of its own (platform_app) cannot run it.
        Assert.True(await db.ScalarAsync<bool>(
            "SELECT has_function_privilege('backoffice_app', 'game.live_round_has_real_bettor(smallint)', 'EXECUTE')"));
        Assert.False(await db.ScalarAsync<bool>(
            "SELECT has_function_privilege('platform_app', 'game.live_round_has_real_bettor(smallint)', 'EXECUTE')"));
    }

    [Fact]
    public async Task Backoffice_app_can_connect_and_create_an_admin_user()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));

        await using (var insert = backoffice.CreateCommand(
            """
            INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
            VALUES ('rootadmin', 'rootadmin', 'AQAAAAIAAYagAAAAEPlaceholderHashForAdminTestsOnly==', decode(repeat('00', 40), 'hex'), 1)
            """))
        {
            await insert.ExecuteNonQueryAsync(Ct);
        }

        await using var read = backoffice.CreateCommand("SELECT count(*) FROM backoffice.admin_user WHERE username = 'rootadmin'");
        Assert.Equal(1L, (long)(await read.ExecuteScalarAsync(Ct))!);
    }

    [Fact]
    public async Task Backoffice_app_can_append_to_the_audit_log()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));

        // No occurred_at: it defaults to now() (the role has no grant to set it), so the entry cannot be backdated.
        await using var insert = backoffice.CreateCommand(
            "INSERT INTO audit.event (action, target, detail) VALUES ('login.failure', 'admin_user:rootadmin', '{\"ip\":\"203.0.113.7\"}'::jsonb)");
        await insert.ExecuteNonQueryAsync(Ct);

        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'login.failure'"));
    }

    [Fact]
    public async Task Backoffice_app_can_read_players_and_their_balances_but_not_password_hashes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));

        // The directory query the player list runs: the granted columns, the label (effective via COALESCE with kind), and
        // the balance join on ledger.account — all allowed.
        await using (var list = backoffice.CreateCommand(
            """
            SELECT p.id, p.username, p.display_name, p.kind, COALESCE(p.label, p.kind) AS label, p.status, p.created_at,
                   COALESCE(bal.balance, 0) AS balance
              FROM identity.player p
              LEFT JOIN (SELECT owner_id, sum(balance) AS balance FROM ledger.account WHERE kind IN (1, 2) GROUP BY owner_id) bal
                ON bal.owner_id = p.id
             ORDER BY p.id
             LIMIT 50
            """))
        {
            await list.ExecuteScalarAsync(Ct);   // no rows in a fresh db; the point is the grant lets the query run
        }

        // But the password hash is out of reach.
        await using var hash = backoffice.CreateCommand("SELECT password_hash FROM identity.player");
        var error = await Assert.ThrowsAsync<PostgresException>(() => hash.ExecuteNonQueryAsync(Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }

    [Theory]
    // The audit log is append-only to the runtime role.
    [InlineData("UPDATE audit.event SET action = 'tampered'")]
    [InlineData("DELETE FROM audit.event")]
    // Roles and permissions are read-only (management waits for its own phase).
    [InlineData("INSERT INTO backoffice.role (name, description, is_superadmin) VALUES ('editor', '', false)")]
    [InlineData("INSERT INTO backoffice.permission (code, name, description) VALUES (99, 'x.y', '')")]
    // The username is the stable login handle; an admin is never deleted (disabling is status = 2).
    [InlineData("UPDATE backoffice.admin_user SET username = 'other'")]
    [InlineData("DELETE FROM backoffice.admin_user")]
    // Players (Phase 2): read-only but for the label — the password hash is unreadable (so even SELECT * is refused), a
    // player is never inserted or rewritten here, and balances are never written.
    [InlineData("SELECT password_hash FROM identity.player")]
    [InlineData("SELECT * FROM identity.player")]
    [InlineData("UPDATE identity.player SET username = 'other0001'")]
    [InlineData("UPDATE identity.player SET status = 2")]
    [InlineData("DELETE FROM identity.player")]
    [InlineData("UPDATE ledger.account SET balance = 0")]
    // Games (Phase 3): toggle switches only — never write the lease, never read the round tables.
    [InlineData("UPDATE game.lease SET epoch = 0")]
    [InlineData("SELECT * FROM game.round")]
    // Set-result (V037): the role reaches the bet tables ONLY through the SECURITY DEFINER gate, never directly.
    [InlineData("SELECT * FROM game.round_player")]
    [InlineData("SELECT * FROM game.bet")]
    public async Task Backoffice_app_cannot_do_what_is_forbidden(string sql)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));

        await using var command = backoffice.CreateCommand(sql);
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }
}
