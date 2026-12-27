using Npgsql;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// What the database guarantees about the lobby schema (V035, docs/HOP-DONG-TAI-KHOAN-SANH.md §2-§3), whatever the host code
/// does: the runtime role reads it and writes exactly the columns its commands write — a mail's read and deleted marks, the
/// news's retraction, a player's own settings — and never deletes a row, never rewrites who a mail is for or what it says,
/// never sets the database's clock columns. The admin role may name the schema since V841 and touches none of its tables but the
/// promo budget's requests (V842): its pages go through SECURITY DEFINER functions.
/// </summary>
public sealed class LobbySchemaTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("platform_app", "USAGE", true)]
    [InlineData("backoffice_app", "USAGE", true)]
    [InlineData("platform_app", "CREATE", false)]
    [InlineData("backoffice_app", "CREATE", false)]
    public async Task Schema_privileges_of_the_two_application_roles_are_the_current_set(string role, string privilege, bool expected)
    {
        await using var db = await fixture.ReadOnlyDatabaseAsync();
        Assert.Equal(expected, await db.ScalarAsync<bool>($"SELECT has_schema_privilege('{role}', 'lobby', '{privilege}')"));
    }

    /// <summary>
    /// The admin role holds a privilege, on the table or on a column of it, on the promo budget's requests alone (V842): it reads no
    /// player's mail nor settings, and changes a quest through its functions only.
    /// </summary>
    [Fact]
    public async Task The_admin_role_reaches_no_table_of_the_schema_but_the_promo_budgets_requests()
    {
        await using var db = await fixture.ReadOnlyDatabaseAsync();
        Assert.Equal(
            "promo_budget_move",
            await db.ScalarAsync<string>(
                """
                SELECT string_agg(c.relname, ' ' ORDER BY c.relname)
                FROM pg_class AS c
                WHERE c.relnamespace = 'lobby'::regnamespace AND c.relkind IN ('r', 'p', 'v', 'm')
                  AND (has_table_privilege('backoffice_app', c.oid, 'SELECT, INSERT, UPDATE, DELETE, TRUNCATE')
                       OR has_any_column_privilege('backoffice_app', c.oid, 'SELECT, INSERT, UPDATE'))
                """));
        Assert.False(await db.ScalarAsync<bool>("SELECT has_any_column_privilege('backoffice_app', 'lobby.promo_budget_move', 'UPDATE')"));
        Assert.False(await db.ScalarAsync<bool>("SELECT has_table_privilege('backoffice_app', 'lobby.promo_budget_move', 'DELETE, TRUNCATE')"));

        // The look at the catalogue saw the tables: the player's own among them.
        Assert.True(await db.ScalarAsync<long>("SELECT count(*) FROM pg_class WHERE relnamespace = 'lobby'::regnamespace AND relkind = 'r'") >= 9);
    }

    [Theory]
    // Read every table; write only column by column (below); never delete or truncate.
    [InlineData("lobby.player_setting", "SELECT", true)]
    [InlineData("lobby.player_setting", "INSERT", false)]
    [InlineData("lobby.player_setting", "UPDATE", false)]
    [InlineData("lobby.player_setting", "DELETE", false)]
    [InlineData("lobby.mail", "SELECT", true)]
    [InlineData("lobby.mail", "INSERT", false)]
    [InlineData("lobby.mail", "UPDATE", false)]
    [InlineData("lobby.mail", "DELETE", false)]
    [InlineData("lobby.mail", "TRUNCATE", false)]
    [InlineData("lobby.news", "SELECT", true)]
    [InlineData("lobby.news", "INSERT", false)]
    [InlineData("lobby.news", "UPDATE", false)]
    [InlineData("lobby.news", "DELETE", false)]
    public async Task Table_privileges_of_the_runtime_role_are_the_current_set(string table, string privilege, bool expected)
    {
        await using var db = await fixture.ReadOnlyDatabaseAsync();
        Assert.Equal(expected, await db.ScalarAsync<bool>($"SELECT has_table_privilege('platform_app', '{table}', '{privilege}')"));
    }

    [Theory]
    // A mail is written once — who it is for, from whom, what it says — and only its marks change after.
    [InlineData("lobby.mail", "player_id", "INSERT", true)]
    [InlineData("lobby.mail", "content", "INSERT", true)]
    [InlineData("lobby.mail", "sent_by", "INSERT", true)]
    [InlineData("lobby.mail", "id", "INSERT", false)]
    [InlineData("lobby.mail", "sent_at", "INSERT", false)]
    [InlineData("lobby.mail", "read_at", "INSERT", false)]
    [InlineData("lobby.mail", "read_at", "UPDATE", true)]
    [InlineData("lobby.mail", "deleted_at", "UPDATE", true)]
    [InlineData("lobby.mail", "player_id", "UPDATE", false)]
    [InlineData("lobby.mail", "title", "UPDATE", false)]
    [InlineData("lobby.mail", "content", "UPDATE", false)]
    [InlineData("lobby.mail", "sent_at", "UPDATE", false)]
    // The news: published once, retracted at most.
    [InlineData("lobby.news", "title", "INSERT", true)]
    [InlineData("lobby.news", "published_at", "INSERT", false)]
    [InlineData("lobby.news", "retracted_at", "UPDATE", true)]
    [InlineData("lobby.news", "retracted_by", "UPDATE", true)]
    [InlineData("lobby.news", "content", "UPDATE", false)]
    [InlineData("lobby.news", "published_at", "UPDATE", false)]
    // A player's settings: its own row, made and changed — never moved to another player.
    [InlineData("lobby.player_setting", "player_id", "INSERT", true)]
    [InlineData("lobby.player_setting", "history_keep_minutes", "UPDATE", true)]
    [InlineData("lobby.player_setting", "history_hidden_before", "UPDATE", true)]
    [InlineData("lobby.player_setting", "news_seen_at", "UPDATE", true)]
    [InlineData("lobby.player_setting", "player_id", "UPDATE", false)]
    public async Task Column_privileges_of_the_runtime_role_are_the_current_set(string table, string column, string privilege, bool expected)
    {
        await using var db = await fixture.ReadOnlyDatabaseAsync();
        Assert.Equal(
            expected,
            await db.ScalarAsync<bool>($"SELECT has_column_privilege('platform_app', '{table}', '{column}', '{privilege}')"));
    }

    [Theory]
    [InlineData("INSERT INTO lobby.player_setting (player_id, history_keep_minutes) VALUES (1, 5)")]
    [InlineData("INSERT INTO lobby.mail (player_id, sender, title, content, sent_by) VALUES (1, 'Hệ thống', '  ', 'x', 'owner')")]
    [InlineData("INSERT INTO lobby.mail (player_id, sender, title, content, sent_by) VALUES (1, 'Hệ thống', 't', '', 'owner')")]
    [InlineData("INSERT INTO lobby.news (title, content, published_by) VALUES (repeat('t', 201), 'x', 'owner')")]
    public async Task What_the_client_cannot_show_is_refused_by_the_database(string sql)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await PlayerAsync(db);

        await using var command = db.App.CreateCommand(sql);
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));

        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
    }

    [Fact]
    public async Task The_runtime_role_cannot_delete_a_mail_nor_backdate_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await PlayerAsync(db);
        await using (var insert = db.App.CreateCommand(
            "INSERT INTO lobby.mail (player_id, sender, title, content, sent_by) VALUES (1, 'Hệ thống', 'Chào', 'Nội dung', 'owner')"))
        {
            await insert.ExecuteNonQueryAsync(Ct);
        }

        foreach (var sql in new[]
        {
            "DELETE FROM lobby.mail",
            "UPDATE lobby.mail SET sent_at = now() - interval '1 day'",
            "UPDATE lobby.mail SET player_id = 2",
        })
        {
            await using var command = db.App.CreateCommand(sql);
            var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        }

        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.mail"));
    }

    /// <summary>Players 1 and 2, as the owner writes them.</summary>
    private static async Task PlayerAsync(TestDatabase db)
    {
        await using var insert = db.Admin.CreateCommand(
            """
            INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
            VALUES (1, 1, 'lobbyowner1', 'lobbyshow01', repeat('h', 20), 'mbyabcd2', '1'),
                   (2, 1, 'lobbyowner2', 'lobbyshow02', repeat('h', 20), 'mbyabcd3', '2')
            """);
        await insert.ExecuteNonQueryAsync(Ct);
    }
}
