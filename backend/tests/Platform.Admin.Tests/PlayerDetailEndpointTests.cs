using System.Net;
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
