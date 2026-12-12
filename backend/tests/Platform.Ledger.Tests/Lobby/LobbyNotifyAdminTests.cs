using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Lobby;

/// <summary>
/// The admin's lobby ticker lines ("Notify", V483; the owner, 2026-11-23) against real PostgreSQL: the admin adds, changes, moves and
/// removes lines through the SECURITY DEFINER functions, each with its audit row; the game hosts read only the enabled ones, in order;
/// an eleventh line, an emoji, a new line, an overlong or domainless line is never written — the table's own CHECK holding even past the
/// admin host's check; and the admin host cannot touch the table directly.
/// </summary>
public sealed class LobbyNotifyAdminTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Domain = "VARDER4.ONLINE";

    [Fact]
    public async Task The_admin_adds_changes_moves_and_removes_lines_each_with_an_audit_row()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var admin = new LobbyNotifyAdmin(backoffice, Domain);
        var actor = await AdminUserAsync(db);

        var first = await admin.AddAsync("  Xu ảo, bảo mật tối đa tại DOMAIN.COM ", actor, "owner", null, Ct);
        var second = await admin.AddAsync("Trải nghiệm và xem trực tiếp bóng đá tại DOMAIN.COM", actor, "owner", null, Ct);
        var third = await admin.AddAsync("Chúc may mắn!", actor, "owner", null, Ct);
        Assert.All([first, second, third], result => Assert.Equal(LobbyNotifyOutcome.Done, result.Outcome));
        // Stored trimmed, the placeholder kept: a new domain changes every line by itself.
        Assert.Equal(
            ["Xu ảo, bảo mật tối đa tại DOMAIN.COM", "Trải nghiệm và xem trực tiếp bóng đá tại DOMAIN.COM", "Chúc may mắn!"],
            await TextsAsync(db));

        // The third line up twice: first; a third time it is already first.
        Assert.Equal(LobbyNotifyOutcome.Done, (await admin.MoveAsync(third.Id!.Value, up: true, actor, "owner", null, Ct)).Outcome);
        Assert.Equal(LobbyNotifyOutcome.Done, (await admin.MoveAsync(third.Id!.Value, up: true, actor, "owner", null, Ct)).Outcome);
        Assert.Equal(LobbyNotifyOutcome.NotFound, (await admin.MoveAsync(third.Id!.Value, up: true, actor, "owner", null, Ct)).Outcome);
        Assert.Equal(
            ["Chúc may mắn!", "Xu ảo, bảo mật tối đa tại DOMAIN.COM", "Trải nghiệm và xem trực tiếp bóng đá tại DOMAIN.COM"],
            await TextsAsync(db));

        // The second line changed and turned off; the first removed (once).
        Assert.Equal(
            LobbyNotifyOutcome.Done,
            (await admin.UpdateAsync(second.Id!.Value, "Xem bóng đá trực tiếp tại DOMAIN.COM", enabled: false, actor, "owner", null, Ct)).Outcome);
        Assert.Equal(LobbyNotifyOutcome.Done, (await admin.DeleteAsync(first.Id!.Value, actor, null, Ct)).Outcome);
        Assert.Equal(LobbyNotifyOutcome.NotFound, (await admin.DeleteAsync(first.Id!.Value, actor, null, Ct)).Outcome);

        // The page's list has both lines, on and off; the game hosts read only the enabled one.
        var list = (await admin.ListAsync(Ct)).Replace(" ", "", StringComparison.Ordinal);
        Assert.Contains("\"enabled\":false", list, StringComparison.Ordinal);
        Assert.Contains("Xembóngđátrựctiếp", list, StringComparison.Ordinal);
        Assert.Equal(["Chúc may mắn!"], await new LobbyTickerStore(db.App, Platform.Core.Time.BusinessCalendar.FromTimeZoneId(Platform.Core.Time.BusinessCalendar.DefaultTimeZoneId)).ReadLinesAsync(Ct));

        // Every change audited: three adds, two moves, one update, one removal (the refused move and removal wrote nothing).
        Assert.Equal(7L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action LIKE 'lobby.notify.%'"));
        Assert.Equal(
            "Xu ảo, bảo mật tối đa tại DOMAIN.COM", // the removal's row keeps what the line said
            await db.ScalarAsync<string>("SELECT (detail::jsonb)->>'text' FROM audit.event WHERE action = 'lobby.notify.delete'"));
    }

    [Fact]
    public async Task An_eleventh_line_and_a_line_that_cannot_be_shown_are_never_written()
    {
        // Dropping the add function's cap of 10 turns the first assertion RED.
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var admin = new LobbyNotifyAdmin(backoffice, Domain);
        var actor = await AdminUserAsync(db);

        for (var i = 1; i <= LobbyTickerLines.MostLines; i++)
        {
            Assert.Equal(LobbyNotifyOutcome.Done, (await admin.AddAsync($"Thông báo {i}", actor, "owner", null, Ct)).Outcome);
        }

        Assert.Equal(LobbyNotifyOutcome.Full, (await admin.AddAsync("Thông báo 11", actor, "owner", null, Ct)).Outcome);
        Assert.Equal(10L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lobby_notify_line"));

        await using (var clear = db.Admin.CreateCommand("DELETE FROM game.lobby_notify_line"))
        {
            await clear.ExecuteNonQueryAsync(Ct);
        }

        Assert.Equal(new LobbyNotifyResult(LobbyNotifyOutcome.Refused, Reason: "not_plain"), await admin.AddAsync("Chúc may mắn \U0001F600", actor, "owner", null, Ct));
        Assert.Equal(new LobbyNotifyResult(LobbyNotifyOutcome.Refused, Reason: "too_long"), await admin.AddAsync(new string('x', 101), actor, "owner", null, Ct));
        Assert.Equal(new LobbyNotifyResult(LobbyNotifyOutcome.Refused, Reason: "empty"), await admin.AddAsync("   ", actor, "owner", null, Ct));
        // No domain configured at the admin host: a line naming it cannot be previewed, so it is not saved.
        Assert.Equal(
            new LobbyNotifyResult(LobbyNotifyOutcome.Refused, Reason: "no_domain"),
            await new LobbyNotifyAdmin(backoffice, null).AddAsync("Xu ảo tại DOMAIN.COM", actor, "owner", null, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lobby_notify_line"));
    }

    [Fact]
    public async Task The_table_refuses_an_emoji_or_a_new_line_even_past_the_admin_hosts_check()
    {
        // The table's CHECK is the last word: dropping ck_lobby_notify_plain turns this RED.
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        foreach (var text in new[] { "Chúc may mắn \U0001F600", "hai\ndòng" })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(async () =>
            {
                await using var command = backoffice.CreateCommand("SELECT game.admin_add_notify_line($1, 'admin:owner')");
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = text });
                await command.ExecuteScalarAsync(Ct);
            });
            Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        }
    }

    [Fact]
    public async Task The_admin_host_never_touches_the_table_directly()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        foreach (var sql in new[] { "SELECT count(*) FROM game.lobby_notify_line", "INSERT INTO game.lobby_notify_line (text, position, created_by) VALUES ('x', 1, 'x')" })
        {
            await using var command = backoffice.CreateCommand(sql);
            var denied = await Assert.ThrowsAsync<PostgresException>(async () => await command.ExecuteNonQueryAsync(Ct));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
        }
    }

    private static NpgsqlDataSource Backoffice(TestDatabase db) => NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));

    private static async Task<List<string>> TextsAsync(TestDatabase db)
    {
        await using var command = db.Admin.CreateCommand("SELECT text FROM game.lobby_notify_line ORDER BY position, id");
        var texts = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            texts.Add(reader.GetString(0));
        }

        return texts;
    }

    private static async Task<long> AdminUserAsync(TestDatabase db)
    {
        await using var command = db.Admin.CreateCommand(
            """
            WITH made AS (
                INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret)
                VALUES ('owner', 'Owner', repeat('h', 20), decode(repeat('00', 40), 'hex'))
                ON CONFLICT (username) DO NOTHING
                RETURNING id)
            SELECT id FROM made UNION ALL SELECT id FROM backoffice.admin_user WHERE username = 'owner' LIMIT 1
            """);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }
}
