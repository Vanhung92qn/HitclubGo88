using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Lobby;

/// <summary>
/// The lobby's season and support links (V830) against real PostgreSQL, through the functions the admin host calls as backoffice_app: they start
/// as the portals look today, change with what they replaced told for the audit row, and the table refuses — even past the admin host's own
/// checks — a season the clients do not have, a link they could not follow and one that would carry a player's login away.
/// </summary>
public sealed class LobbyLookSchemaTests(PostgresFixture fixture)
{
    private const string Chat = "https://chat.example.com/live?room=1";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_look_starts_as_noel_with_no_link_and_each_change_tells_what_it_replaced()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);

        using (var start = JsonDocument.Parse(await ScalarAsync<string>(backoffice, "SELECT game.admin_lobby_look()::text")))
        {
            Assert.Equal(3, start.RootElement.GetProperty("season").GetInt32());
            Assert.All(start.RootElement.EnumerateObject().Where(p => p.Name != "season"), p => Assert.Equal(JsonValueKind.Null, p.Value.ValueKind));
        }

        Assert.Equal((short)3, await SeasonAsync(backoffice, 6));
        Assert.Equal((short)6, await SeasonAsync(backoffice, 0));
        await LinksAsync(backoffice, Chat, "0901234567,+84907654321", null, null);
        using (var was = JsonDocument.Parse(await LinksAsync(backoffice, null, null, "https://t.me/example", "https://facebook.com/example")))
        {
            Assert.Equal(Chat, was.RootElement.GetProperty("liveChatUrl").GetString());
            Assert.Equal("0901234567,+84907654321", was.RootElement.GetProperty("hotlines").GetString());
        }

        using var now = JsonDocument.Parse(await ScalarAsync<string>(backoffice, "SELECT game.admin_lobby_look()::text"));
        Assert.Equal(0, now.RootElement.GetProperty("season").GetInt32());
        Assert.Equal(JsonValueKind.Null, now.RootElement.GetProperty("liveChatUrl").ValueKind);
        Assert.Equal("https://t.me/example", now.RootElement.GetProperty("telegramUrl").GetString());
        Assert.Equal("admin:owner", now.RootElement.GetProperty("linksBy").GetString());
    }

    [Fact]
    public async Task The_table_refuses_what_the_clients_cannot_follow_or_should_not()
    {
        // Each refusal is one CHECK of V830: dropping it turns its line RED.
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);

        await RefusedAsync(() => SeasonAsync(backoffice, 8));
        await RefusedAsync(() => SeasonAsync(backoffice, -1));
        foreach (var link in new[] { "http://example.com", "https://", "https://exa mple.com", "javascript:alert(1)", "https://example.com/?id=[SESSION]", "https://example.com/" + new string('a', 481) })
        {
            await RefusedAsync(() => LinksAsync(backoffice, link, null, null, null));
            await RefusedAsync(() => LinksAsync(backoffice, null, null, link, null));
            await RefusedAsync(() => LinksAsync(backoffice, null, null, null, link));
        }

        foreach (var hotlines in new[] { "", "hotline", "0901234567,", "0901 234 567", "1111111,2222222,3333333,4444444,5555555,6666666" })
        {
            await RefusedAsync(() => LinksAsync(backoffice, null, hotlines, null, null));
        }

        await RefusedAsync(() => ScalarAsync<object?>(db.Admin, "INSERT INTO game.lobby_look (id) VALUES (2)"));
    }

    [Fact]
    public async Task The_api_only_reads_it_and_the_admin_host_only_calls_its_functions()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);

        Assert.Equal((short)3, await ScalarAsync<short>(db.App, "SELECT season FROM game.lobby_look"));
        await DeniedAsync(db.App, "UPDATE game.lobby_look SET season = 0");
        await DeniedAsync(db.App, "SELECT game.admin_set_lobby_season(0::smallint, 'x')");
        await DeniedAsync(db.App, "SELECT game.admin_set_lobby_links(NULL, NULL, NULL, NULL, 'x')");
        await DeniedAsync(backoffice, "SELECT season FROM game.lobby_look");
        await DeniedAsync(backoffice, "UPDATE game.lobby_look SET season = 0");
    }

    private static NpgsqlDataSource Backoffice(TestDatabase db) => NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));

    private static Task<short> SeasonAsync(NpgsqlDataSource backoffice, short season) =>
        ScalarAsync<short>(backoffice, "SELECT game.admin_set_lobby_season($1, 'admin:owner')", new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = season });

    private static Task<string> LinksAsync(NpgsqlDataSource backoffice, string? liveChat, string? hotlines, string? telegram, string? facebook) =>
        ScalarAsync<string>(
            backoffice, "SELECT game.admin_set_lobby_links($1, $2, $3, $4, 'admin:owner')::text", Text(liveChat), Text(hotlines), Text(telegram), Text(facebook));

    private static NpgsqlParameter Text(string? value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)value ?? DBNull.Value };

    private static async Task<T> ScalarAsync<T>(NpgsqlDataSource source, string sql, params NpgsqlParameter[] parameters)
    {
        await using var command = source.CreateCommand(sql);
        command.Parameters.AddRange(parameters);
        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task RefusedAsync(Func<Task> write)
    {
        var refused = await Assert.ThrowsAsync<PostgresException>(write);
        Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
    }

    private static async Task DeniedAsync(NpgsqlDataSource source, string sql)
    {
        var denied = await Assert.ThrowsAsync<PostgresException>(() => ScalarAsync<object?>(source, sql));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
    }
}
