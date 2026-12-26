using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// The admin's "Mùa &amp; link sảnh" page over HTTP through the real admin host and database (V830; the owner, 2026-12-26): a superadmin with the
/// CSRF token sets the season and the links, each audited with what it replaced; what the clients cannot use is refused by name; a write
/// without the token, or by an admin who is not a superadmin, writes nothing.
/// </summary>
public sealed class LobbyLookEndpointTests(PostgresFixture fixture)
{
    private const string Look = "/api/admin/lobby/look";
    private const string Season = "/api/admin/lobby/season";
    private const string Links = "/api/admin/lobby/links";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_season_and_the_links_are_set_shown_and_audited_with_what_they_replaced()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, TimeProvider.System);
        using var client = await admin.SignedInAsync(Ct);

        await SetAsync(client, admin, Season, new { season = 6 });
        // Typed as an admin types them: spaces around a link, one number a line.
        await SetAsync(client, admin, Links, new { liveChatUrl = " https://chat.example.com/live ", hotlines = "0901 234 567\n0907-654-321\n", telegramUrl = "", facebookUrl = "https://facebook.com/example" });

        using (var page = JsonDocument.Parse(await client.GetStringAsync(Look, Ct)))
        {
            Assert.Equal(5, page.RootElement.GetProperty("mostHotlines").GetInt32());
            Assert.NotEmpty(page.RootElement.GetProperty("pictures").GetString()!);
            var look = page.RootElement.GetProperty("look");
            Assert.Equal(6, look.GetProperty("season").GetInt32());
            Assert.Equal("https://chat.example.com/live", look.GetProperty("liveChatUrl").GetString());
            Assert.Equal("0901234567,0907654321", look.GetProperty("hotlines").GetString());
            Assert.Equal(JsonValueKind.Null, look.GetProperty("telegramUrl").ValueKind);
            Assert.Equal("https://facebook.com/example", look.GetProperty("facebookUrl").GetString());
            Assert.StartsWith("admin:", look.GetProperty("seasonBy").GetString(), StringComparison.Ordinal);
        }

        await SetAsync(client, admin, Links, new { });
        Assert.Equal(
            "lobby.look.season 3 6",
            await db.ScalarAsync<string>("SELECT action || ' ' || (detail::jsonb ->> 'was') || ' ' || (detail::jsonb ->> 'season') FROM audit.event WHERE action = 'lobby.look.season'"));
        // The second change of the links unset them all; its row keeps the ones it replaced.
        Assert.Equal(
            "0901234567,0907654321 -",
            await db.ScalarAsync<string>(
                "SELECT (detail::jsonb #>> '{was,hotlines}') || ' ' || coalesce(detail::jsonb ->> 'hotlines', '-') FROM audit.event WHERE action = 'lobby.look.links' ORDER BY id DESC LIMIT 1"));
    }

    [Fact]
    public async Task What_the_clients_cannot_use_is_refused_by_name_and_writes_nothing()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, TimeProvider.System);
        using var client = await admin.SignedInAsync(Ct);

        foreach (var (path, body, error) in new (string Path, object Body, string Error)[]
                 {
                     (Season, new { season = 8 }, "bad_season"),
                     (Season, new { season = "Noel" }, "bad_request"),
                     (Links, new { liveChatUrl = "https://chat.example.com/?s=[SESSION]" }, "live_chat_session"),
                     (Links, new { telegramUrl = "http://t.me/example" }, "telegram_not_https"),
                     (Links, new { facebookUrl = "https://facebook.com/" + new string('a', 500) }, "facebook_too_long"),
                     (Links, new { hotlines = "0901234567\ngọi tôi" }, "hotlines"),
                     (Links, new { hotlines = "1111111,2222222,3333333,4444444,5555555,6666666" }, "hotlines"),
                 })
        {
            using var refused = await PostAsync(client, admin.Csrf, path, body);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            using var answer = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Ct));
            Assert.Equal(error, answer.RootElement.GetProperty("error").GetString());
        }

        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lobby_look WHERE season_at IS NULL AND links_at IS NULL"));
    }

    [Fact]
    public async Task A_write_without_the_token_or_by_a_viewer_writes_nothing()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, TimeProvider.System);
        using var owner = await admin.SignedInAsync(Ct);
        using (var forged = await PostAsync(owner, null, Season, new { season = 6 }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forged.StatusCode);
        }

        await db.ScalarAsync<long>("INSERT INTO backoffice.role (name, description, is_superadmin) VALUES ('viewer', 'Reads', false) RETURNING id");
        using var viewer = await admin.SignedInAsync(Ct, "labviewer", "viewer");
        foreach (var (path, body) in new (string Path, object Body)[] { (Season, new { season = 6 }), (Links, new { telegramUrl = "https://t.me/example" }) })
        {
            using var denied = await PostAsync(viewer, admin.Csrf, path, body);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }

        using var page = await viewer.GetAsync(Look, Ct);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lobby_look WHERE season_at IS NULL AND links_at IS NULL"));
    }

    private static async Task SetAsync(HttpClient client, AdminOverDatabase admin, string path, object body)
    {
        using var set = await PostAsync(client, admin.Csrf, path, body);
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string? csrf, string path, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        if (csrf is not null)
        {
            request.Headers.Add("X-CSRF-Token", csrf);
        }

        return await client.SendAsync(request, Ct);
    }
}
