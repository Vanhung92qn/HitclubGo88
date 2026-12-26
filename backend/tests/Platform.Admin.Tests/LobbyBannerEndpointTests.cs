using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Lobby;

namespace Platform.Admin.Tests;

/// <summary>
/// The admin's "Banner &amp; CSKH" page over HTTP through the real admin host and database (V530, V531; the owner 2026-11-27): a superadmin with
/// the CSRF token uploads a picture (a banner off at the end), sets what a click does, turns it on, moves it, gives it a new picture, sets the
/// live-chat links and removes the banner — each audited; the page's preview reads the picture from the admin host; a picture, link or game
/// the client cannot follow is refused by name; a write without the token, or by an admin who is not a superadmin, writes nothing.
/// </summary>
public sealed class LobbyBannerEndpointTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_banner_is_uploaded_set_moved_replaced_and_removed_and_the_links_set_each_audited()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, TimeProvider.System);
        using var client = await admin.SignedInAsync(Ct);

        var first = await UploadAsync(client, admin, "/api/admin/lobby/banners", BannerPictures.Png(516, 846, 1), "image/png");
        var second = await UploadAsync(client, admin, "/api/admin/lobby/banners", BannerPictures.Jpeg(516, 846), "image/jpeg");

        using (var set = await PostAsync(client, admin, $"/api/admin/lobby/banners/{second}/update", new { action = 2, gameId = 422, enabled = true }))
        {
            Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        }

        using (var moved = await PostAsync(client, admin, $"/api/admin/lobby/banners/{second}/move", new { up = true }))
        {
            Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        }

        using (var edge = await PostAsync(client, admin, $"/api/admin/lobby/banners/{second}/move", new { up = true }))
        {
            Assert.Equal(HttpStatusCode.NotFound, edge.StatusCode); // already first: nothing written, nothing audited
        }

        var replaced = BannerPictures.Png(516, 846, 2);
        Assert.Equal(first, await UploadAsync(client, admin, $"/api/admin/lobby/banners/{first}/image", replaced, "image/png"));

        using (var links = await PostAsync(client, admin, "/api/admin/lobby/support", new { chatUrl = " https://chat.example.com/live ", vipChatUrl = "" }))
        {
            Assert.Equal(HttpStatusCode.OK, links.StatusCode);
        }

        using (var page = JsonDocument.Parse(await client.GetStringAsync("/api/admin/lobby/banners", Ct)))
        {
            var banners = page.RootElement.GetProperty("banners").EnumerateArray().ToList();
            Assert.Equal([second, first], banners.Select(b => b.GetProperty("id").GetInt64()));
            Assert.True(banners[0].GetProperty("showing").GetBoolean());
            Assert.Equal(422, banners[0].GetProperty("gameId").GetInt32());
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(replaced)), banners[1].GetProperty("imageHash").GetString());
            Assert.Equal("https://chat.example.com/live", page.RootElement.GetProperty("support").GetProperty("chatUrl").GetString());
            Assert.Equal(JsonValueKind.Null, page.RootElement.GetProperty("support").GetProperty("vipChatUrl").ValueKind);
            var rules = page.RootElement.GetProperty("rules");
            Assert.Equal(508, rules.GetProperty("suggestedWidth").GetInt32()); // twice the frame of the generation-B carousel
            Assert.Equal(500 * 1024, rules.GetProperty("heavyBytes").GetInt32());
            Assert.Contains(422, rules.GetProperty("lobbyGames").EnumerateArray().Select(g => g.GetInt32()));
            Assert.DoesNotContain(100, rules.GetProperty("lobbyGames").EnumerateArray().Select(g => g.GetInt32())); // Tài Xỉu opens as a mini game
        }

        // The preview: the picture, from the admin host.
        using (var preview = await client.GetAsync($"/api/admin/lobby/banners/{first}/image", Ct))
        {
            Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
            Assert.Equal("image/png", preview.Content.Headers.ContentType!.MediaType);
            Assert.Equal(replaced, await preview.Content.ReadAsByteArrayAsync(Ct));
        }

        using (var removed = await PostAsync(client, admin, $"/api/admin/lobby/banners/{first}/delete", new { }))
        {
            Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        }

        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lobby_banner"));
        // Two adds, one update, one move, one new picture, the links, one removal: seven rows; the refused move wrote none.
        Assert.Equal(
            "lobby.banner.add,lobby.banner.add,lobby.banner.delete,lobby.banner.image,lobby.banner.move,lobby.banner.update,lobby.support.links",
            await db.ScalarAsync<string>("SELECT string_agg(action, ',' ORDER BY action) FROM audit.event WHERE action LIKE 'lobby.banner.%' OR action LIKE 'lobby.support.%'"));
        Assert.Equal(
            "https://chat.example.com/live",
            await db.ScalarAsync<string>("SELECT (detail::jsonb)->>'chatUrl' FROM audit.event WHERE action = 'lobby.support.links'"));
    }

    [Fact]
    public async Task What_the_client_cannot_show_or_follow_is_refused_by_name_and_writes_nothing()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, TimeProvider.System);
        using var client = await admin.SignedInAsync(Ct);

        Assert.Equal("not_an_image", await RefusedAsync(client, admin, "/api/admin/lobby/banners", "<svg onload=x>"u8.ToArray(), "image/png"));
        Assert.Equal("bad_size", await RefusedAsync(client, admin, "/api/admin/lobby/banners", BannerPictures.Png(4000, 846), "image/png"));
        var big = new byte[(2 * 1024 * 1024) + 1];
        BannerPictures.Png(516, 846).CopyTo(big, 0);
        Assert.Equal("too_large", await RefusedAsync(client, admin, "/api/admin/lobby/banners", big, "image/png"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lobby_banner"));

        var id = await UploadAsync(client, admin, "/api/admin/lobby/banners", BannerPictures.Png(516, 846), "image/png");
        foreach (var (body, error) in new (object Body, string Error)[]
                 {
                     (new { action = 1, link = "http://a.vn", enabled = true }, "link_not_https"),
                     (new { action = 1, link = (string?)null, enabled = true }, "link_not_https"),
                     (new { action = 2, gameId = 100, enabled = true }, "not_a_lobby_game"),
                     (new { action = 2, gameId = 1305, enabled = true }, "not_a_lobby_game"),
                     (new { action = 9, enabled = true }, "bad_action"),
                     (new { action = 0, enabled = true, startsAt = "2026-12-01T10:00:00+07:00", endsAt = "2026-12-01T10:00:00+07:00" }, "bad_window"),
                 })
        {
            using var refused = await PostAsync(client, admin, $"/api/admin/lobby/banners/{id}/update", body);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal(error, await ErrorOf(refused));
        }

        using (var chat = await PostAsync(client, admin, "/api/admin/lobby/support", new { chatUrl = "https://chat.example.com", vipChatUrl = "javascript:alert(1)" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, chat.StatusCode);
            Assert.Equal("vip_not_https", await ErrorOf(chat));
        }

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lobby_banner WHERE action <> 0 OR enabled"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lobby_support WHERE chat_url IS NULL"));
    }

    [Fact]
    public async Task A_window_in_vietnam_time_is_saved_as_its_instant()
    {
        // The page sends the window as the admin typed it in Vietnam time; Npgsql writes a timestamptz only from offset 0. Dropping the
        // ToUniversalTime in LobbyBannerAdmin.UpdateAsync turns this RED (a 500, nothing saved) — the review's finding 1, 2026-11-27.
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, TimeProvider.System);
        using var client = await admin.SignedInAsync(Ct);
        var id = await UploadAsync(client, admin, "/api/admin/lobby/banners", BannerPictures.Png(516, 846), "image/png");

        using (var saved = await PostAsync(client, admin, $"/api/admin/lobby/banners/{id}/update",
                   new { action = 3, enabled = true, startsAt = "2026-12-01T10:00:00+07:00", endsAt = "2026-12-02T10:00:00+07:00" }))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        }

        Assert.Equal(
            "2026-12-01 03:00:00 2026-12-02 03:00:00",
            await db.ScalarAsync<string>(
                $"SELECT to_char(starts_at AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI:SS') || ' ' || to_char(ends_at AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI:SS') FROM game.lobby_banner WHERE id = {id}"));

        // Turned off as saved, the window kept.
        using (var off = await PostAsync(client, admin, $"/api/admin/lobby/banners/{id}/update",
                   new { action = 3, enabled = false, startsAt = "2026-12-01T03:00:00+00:00", endsAt = "2026-12-02T03:00:00Z" }))
        {
            Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        }

        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM game.lobby_banner WHERE id = {id} AND NOT enabled AND starts_at = '2026-12-01 03:00:00+00' AND ends_at = '2026-12-02 03:00:00+00'"));
    }

    [Fact]
    public async Task A_write_without_the_token_or_by_a_viewer_writes_nothing()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, TimeProvider.System);
        using var owner = await admin.SignedInAsync(Ct);

        using (var forged = await owner.PostAsync("/api/admin/lobby/banners", Picture(BannerPictures.Png(516, 846), "image/png"), Ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forged.StatusCode);
        }

        await db.ScalarAsync<long>("INSERT INTO backoffice.role (name, description, is_superadmin) VALUES ('viewer', 'Reads', false) RETURNING id");
        using var viewer = await admin.SignedInAsync(Ct, "labviewer", "viewer");
        using (var request = new HttpRequestMessage(HttpMethod.Post, "/api/admin/lobby/support") { Content = JsonContent.Create(new { chatUrl = "https://a.vn" }) })
        {
            request.Headers.Add("X-CSRF-Token", admin.Csrf);
            using var denied = await viewer.SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }

        // A viewer reads the page.
        using (var page = await viewer.GetAsync("/api/admin/lobby/banners", Ct))
        {
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        }

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lobby_banner"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lobby_support WHERE chat_url IS NULL"));
    }

    private static async Task<long> UploadAsync(HttpClient client, AdminOverDatabase admin, string path, byte[] picture, string mediaType)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = Picture(picture, mediaType) };
        request.Headers.Add("X-CSRF-Token", admin.Csrf);
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return body.RootElement.GetProperty("id").GetInt64();
    }

    private static async Task<string> RefusedAsync(HttpClient client, AdminOverDatabase admin, string path, byte[] picture, string mediaType)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = Picture(picture, mediaType) };
        request.Headers.Add("X-CSRF-Token", admin.Csrf);
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return await ErrorOf(response);
    }

    private static async Task<string> ErrorOf(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return body.RootElement.GetProperty("error").GetString()!;
    }

    private static ByteArrayContent Picture(byte[] picture, string mediaType)
    {
        var content = new ByteArrayContent(picture);
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        return content;
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, AdminOverDatabase admin, string path, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-Token", admin.Csrf);
        return await client.SendAsync(request, Ct);
    }
}
