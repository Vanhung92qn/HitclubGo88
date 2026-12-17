using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Platform.Core.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// The player detail page's reads over HTTP through the real admin host and database (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §2): a session
/// reads them, none reads nothing; a player who is not is a 404; the number, the email and the address in full for a superadmin, masked
/// or dropped for another admin; the giftcodes a superadmin's alone (the owner, 2026-11-27, Q9).
/// </summary>
public sealed class PlayerDetailEndpointTests(PostgresFixture fixture)
{
    private const long Player = 7_400_001;
    private const string Number = "84912345678";
    private const string Email = "nguyenvana@gmail.com";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_superadmin_reads_a_player_in_full_another_admin_masked_and_no_session_nothing()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, TimeProvider.System);
        await OwnerAsync(db, $"""
            INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path, created_ip)
            VALUES ({Player}, 1, 'detail01', 'detailname1', repeat('h', 20), 'detabcde', text2ltree('{Player}'), '203.0.113.7');
            INSERT INTO identity.phone_link (player_id, kind, phone, telegram_user_id, telegram_chat_id, linked_at)
            VALUES ({Player}, 1, '{Number}', 5550001, 5550001, now());
            INSERT INTO identity.player_email (player_id, email, set_at) VALUES ({Player}, '{Email}', now());
            """);

        using var owner = await admin.SignedInAsync(Ct);
        using (var full = await ReadAsync(owner, $"/api/admin/players/{Player}/detail", HttpStatusCode.OK))
        {
            var profile = full.RootElement.GetProperty("profile");
            Assert.True(full.RootElement.GetProperty("full").GetBoolean());
            Assert.Equal(("detail01", "0912345678", Email, "203.0.113.7"), (
                profile.GetProperty("username").GetString(), profile.GetProperty("phone").GetProperty("phone").GetString(),
                profile.GetProperty("email").GetProperty("email").GetString(), profile.GetProperty("createdIp").GetString()));
        }

        (await ReadAsync(owner, $"/api/admin/players/{Player}/giftcodes", HttpStatusCode.OK)).Dispose();
        (await ReadAsync(owner, $"/api/admin/players/{Player + 1}/detail", HttpStatusCode.NotFound)).Dispose();

        await db.ScalarAsync<long>("INSERT INTO backoffice.role (name, description, is_superadmin) VALUES ('viewer', 'Reads', false) RETURNING id");
        using var viewer = await admin.SignedInAsync(Ct, "labviewer", "viewer");
        using (var masked = await ReadAsync(viewer, $"/api/admin/players/{Player}/detail", HttpStatusCode.OK))
        {
            var profile = masked.RootElement.GetProperty("profile");
            Assert.False(masked.RootElement.GetProperty("full").GetBoolean());
            Assert.Equal((PhoneNumbers.Masked(Number), EmailAddresses.Masked(Email), JsonValueKind.Null), (
                profile.GetProperty("phone").GetProperty("phone").GetString(), profile.GetProperty("email").GetProperty("email").GetString(),
                profile.GetProperty("createdIp").ValueKind));
        }

        (await ReadAsync(viewer, $"/api/admin/players/{Player}/giftcodes", HttpStatusCode.Forbidden)).Dispose();
        foreach (var page in new[] { "statement", "logins", "mail", "audit" })
        {
            (await ReadAsync(viewer, $"/api/admin/players/{Player}/{page}", HttpStatusCode.OK)).Dispose();
        }

        using var anonymous = admin.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        foreach (var page in new[] { "detail", "statement", "logins", "mail", "giftcodes", "audit" })
        {
            (await ReadAsync(anonymous, $"/api/admin/players/{Player}/{page}", HttpStatusCode.Unauthorized)).Dispose();
        }
    }

    /// <summary>
    /// Part B1's writes over HTTP (§3): a superadmin with its CSRF token locks and the account is locked; the token missing, another admin,
    /// or no session writes nothing; a closing is refused until the username is typed; a new password comes back once, never cached.
    /// </summary>
    [Fact]
    public async Task Only_a_superadmin_with_its_token_writes_an_account_and_a_closing_needs_the_username()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, TimeProvider.System);
        await OwnerAsync(db, $"""
            INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
            VALUES ({Player}, 1, 'detail01', 'detailname1', repeat('h', 20), 'detabcde', text2ltree('{Player}'));
            """);
        var lockPath = $"/api/admin/players/{Player}/lock";

        using var owner = await admin.SignedInAsync(Ct);
        using (var noToken = await owner.PostAsJsonAsync(lockPath, new { reason = "Kiểm tra", until = (DateTimeOffset?)null }, Ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, noToken.StatusCode);
        }

        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT status::bigint FROM identity.player WHERE id = {Player}"));
        using (var locked = await PostAsync(owner, admin, lockPath, new { reason = "Kiểm tra", until = DateTimeOffset.UtcNow.AddDays(1) }))
        {
            Assert.Equal(HttpStatusCode.OK, locked.StatusCode);
        }

        Assert.Equal(2L, await db.ScalarAsync<long>($"SELECT status::bigint FROM identity.player WHERE id = {Player}"));
        using (var password = await PostAsync(owner, admin, $"/api/admin/players/{Player}/password", new { reason = "Người chơi quên mật khẩu" }))
        {
            Assert.Equal(HttpStatusCode.OK, password.StatusCode);
            Assert.Contains("no-store", password.Headers.CacheControl?.ToString() ?? string.Empty, StringComparison.Ordinal);
            using var answer = JsonDocument.Parse(await password.Content.ReadAsStringAsync(Ct));
            Assert.Equal(12, answer.RootElement.GetProperty("password").GetString()!.Length);
        }

        using (var unconfirmed = await PostAsync(owner, admin, $"/api/admin/players/{Player}/close", new { reason = "Đóng", confirm = "detail0" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, unconfirmed.StatusCode);
            Assert.Contains("bad_confirm", await unconfirmed.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        await db.ScalarAsync<long>("INSERT INTO backoffice.role (name, description, is_superadmin) VALUES ('viewer', 'Reads', false) RETURNING id");
        using var viewer = await admin.SignedInAsync(Ct, "labviewer", "viewer");
        using (var refused = await PostAsync(viewer, admin, $"/api/admin/players/{Player}/unlock", new { reason = "Mở" }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        using var anonymous = admin.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        using (var nobody = await anonymous.PostAsJsonAsync($"/api/admin/players/{Player}/logout", new { reason = "x" }, Ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, nobody.StatusCode);
        }

        Assert.Equal(2L, await db.ScalarAsync<long>($"SELECT status::bigint FROM identity.player WHERE id = {Player}"));
    }

    private static readonly short[] BauCuaFourReels = [2012];
    private static readonly short[] BauCuaFamily = [2012, 3012, 323];

    /// <summary>Part B2: a ban of games and its lift — a superadmin with its token, the games named, the outcome read back.</summary>
    [Fact]
    public async Task Only_a_superadmin_with_its_token_bans_games_and_lifts_them()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, TimeProvider.System);
        await OwnerAsync(db, $"""
            INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
            VALUES ({Player}, 1, 'detail01', 'detailname1', repeat('h', 20), 'detabcde', text2ltree('{Player}'));
            """);
        var bans = $"/api/admin/players/{Player}/game-bans";

        using var owner = await admin.SignedInAsync(Ct);
        using (var noToken = await owner.PostAsJsonAsync(bans, new { games = BauCuaFourReels, reason = "Kiểm tra" }, Ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, noToken.StatusCode);
        }

        using (var none = await PostAsync(owner, admin, bans, new { games = Array.Empty<short>(), reason = "Kiểm tra" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
            Assert.Contains("bad_games", await none.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        using (var banned = await PostAsync(owner, admin, bans, new { games = BauCuaFamily, reason = "Kiểm tra", until = DateTimeOffset.UtcNow.AddDays(1) }))
        {
            Assert.Equal(HttpStatusCode.OK, banned.StatusCode);
            using var answer = JsonDocument.Parse(await banned.Content.ReadAsStringAsync(Ct));
            Assert.Equal(3, answer.RootElement.GetProperty("games").GetInt32());
        }

        Assert.Equal(3L, await db.ScalarAsync<long>($"SELECT count(*) FROM identity.player_restriction WHERE player_id = {Player} AND what = 2 AND lifted_at IS NULL"));
        using (var lifted = await PostAsync(owner, admin, $"{bans}/lift", new { games = BauCuaFamily, reason = "Gỡ" }))
        {
            Assert.Equal(HttpStatusCode.OK, lifted.StatusCode);
        }

        using (var again = await PostAsync(owner, admin, $"{bans}/lift", new { games = BauCuaFourReels, reason = "Gỡ" }))
        {
            Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
            Assert.Contains("not_banned", await again.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        // A viewer: refused (its own sign-in, its own token — the owner's posts are all above).
        await db.ScalarAsync<long>("INSERT INTO backoffice.role (name, description, is_superadmin) VALUES ('viewer', 'Reads', false) RETURNING id");
        using var viewer = await admin.SignedInAsync(Ct, "labviewer", "viewer");
        using (var refused = await PostAsync(viewer, admin, bans, new { games = BauCuaFourReels, reason = "Gỡ" }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }
    }

    private static readonly short[] XocDiaFamily = [2009, 321, 2306];

    /// <summary>Part B3: a chat ban — everywhere, then a family — and its lifts; a superadmin with its token, the outcome read back.</summary>
    [Fact]
    public async Task Only_a_superadmin_with_its_token_closes_a_players_chat_and_opens_it()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, TimeProvider.System);
        await OwnerAsync(db, $"""
            INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
            VALUES ({Player}, 1, 'detail01', 'detailname1', repeat('h', 20), 'detabcde', text2ltree('{Player}'));
            """);
        var bans = $"/api/admin/players/{Player}/chat-bans";

        using var owner = await admin.SignedInAsync(Ct);
        using (var noToken = await owner.PostAsJsonAsync(bans, new { everywhere = true, reason = "Kiểm tra" }, Ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, noToken.StatusCode);
        }

        using (var both = await PostAsync(owner, admin, bans, new { everywhere = true, games = XocDiaFamily, reason = "Kiểm tra" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, both.StatusCode);
            Assert.Contains("bad_games", await both.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        using (var everywhere = await PostAsync(owner, admin, bans, new { everywhere = true, reason = "Kiểm tra", until = DateTimeOffset.UtcNow.AddDays(1) }))
        {
            Assert.Equal(HttpStatusCode.OK, everywhere.StatusCode);
        }

        using (var family = await PostAsync(owner, admin, bans, new { everywhere = false, games = XocDiaFamily, reason = "Kiểm tra" }))
        {
            Assert.Equal(HttpStatusCode.OK, family.StatusCode);
            using var answer = JsonDocument.Parse(await family.Content.ReadAsStringAsync(Ct));
            Assert.Equal(3, answer.RootElement.GetProperty("games").GetInt32());
        }

        Assert.Equal(4L, await db.ScalarAsync<long>($"SELECT count(*) FROM identity.player_restriction WHERE player_id = {Player} AND what = 3 AND lifted_at IS NULL"));
        using (var lifted = await PostAsync(owner, admin, $"{bans}/lift", new { everywhere = true, games = XocDiaFamily, reason = "Gỡ" }))
        {
            Assert.Equal(HttpStatusCode.OK, lifted.StatusCode);
        }

        using (var again = await PostAsync(owner, admin, $"{bans}/lift", new { everywhere = true, reason = "Gỡ" }))
        {
            Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
            Assert.Contains("not_banned", await again.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        // A viewer: refused.
        await db.ScalarAsync<long>("INSERT INTO backoffice.role (name, description, is_superadmin) VALUES ('viewer', 'Reads', false) RETURNING id");
        using var viewer = await admin.SignedInAsync(Ct, "labviewer", "viewer");
        using (var refused = await PostAsync(viewer, admin, bans, new { everywhere = true, reason = "Gỡ" }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, AdminOverDatabase admin, string path, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-Token", admin.Csrf);
        return await client.SendAsync(request, Ct);
    }

    private static async Task<JsonDocument> ReadAsync(HttpClient client, string path, HttpStatusCode expected)
    {
        using var response = await client.GetAsync(path, Ct);
        Assert.True(expected == response.StatusCode, $"{path}: {response.StatusCode}, not {expected}");
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
    }

    private static async Task OwnerAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
