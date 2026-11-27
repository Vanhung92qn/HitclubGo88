using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// The admin's giftcode page over HTTP through the real admin host and database (docs/THIET-KE-GIFTCODE.md §8): a superadmin with the CSRF
/// token makes a campaign (the click sent again makes nothing more), reads it, its codes and its CSV, pauses it, revokes a code; a write
/// without the token is refused before anything is written; a refusal is named.
/// </summary>
public sealed class GiftcodeEndpointTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_campaign_is_made_read_paused_and_its_code_revoked_over_http()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, TimeProvider.System);
        using var client = await admin.SignedInAsync(Ct);
        var request = Guid.NewGuid();
        var body = Campaign(request, kind: 2, codes: new { code = (string?)null, count = 3, randomLength = 8, prefix = "VIP", uses = 1, players = (string[]?)null });

        using var made = await PostAsync(client, admin, "/api/admin/giftcodes", body);
        Assert.Equal(HttpStatusCode.OK, made.StatusCode);
        using var madeJson = JsonDocument.Parse(await made.Content.ReadAsStringAsync(Ct));
        var id = madeJson.RootElement.GetProperty("campaignId").GetInt64();
        Assert.Equal(3, madeJson.RootElement.GetProperty("codes").GetInt32());

        using var again = await PostAsync(client, admin, "/api/admin/giftcodes", body);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT count(*) FROM game.giftcode_code"));

        using var list = JsonDocument.Parse(await client.GetStringAsync("/api/admin/giftcodes", Ct));
        Assert.Equal("Lô VIP", list.RootElement[0].GetProperty("name").GetString());
        Assert.DoesNotContain("secret", list.RootElement.GetRawText(), StringComparison.OrdinalIgnoreCase);

        var csv = await client.GetStringAsync($"/api/admin/giftcodes/{id}/codes.csv", Ct);
        var rows = csv.TrimEnd('\n').Split('\n');
        Assert.Equal("code,username,most_uses,used,revoked,taken_by,taken_at", rows[0]);
        Assert.Equal(4, rows.Length);
        Assert.All(rows[1..], row => Assert.Matches("^VIP[23456789ABCDEFGHJKLMNPQRSTUVWXYZ]{8},,1,0,,,$", row));

        using var paused = await PostAsync(client, admin, $"/api/admin/giftcodes/{id}/status", new { status = 2 });
        Assert.Equal(HttpStatusCode.OK, paused.StatusCode);
        using var codes = JsonDocument.Parse(await client.GetStringAsync($"/api/admin/giftcodes/{id}/codes", Ct));
        var codeId = codes.RootElement[0].GetProperty("id").GetInt64();
        using var revoked = await PostAsync(client, admin, $"/api/admin/giftcode-codes/{codeId}/revoke", new { });
        Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);

        using var one = JsonDocument.Parse(await client.GetStringAsync($"/api/admin/giftcodes/{id}", Ct));
        Assert.Equal("2 1", $"{one.RootElement.GetProperty("status").GetInt32()} {one.RootElement.GetProperty("revoked").GetInt32()}");
        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action LIKE 'giftcode.%'"));
    }

    [Fact]
    public async Task A_write_without_the_csrf_token_writes_nothing_and_a_refusal_is_named()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, TimeProvider.System);
        using var client = await admin.SignedInAsync(Ct);
        var body = Campaign(Guid.NewGuid(), kind: 1, codes: new { code = "TET2027", count = 1, randomLength = 10, prefix = (string?)null, uses = 100, players = (string[]?)null });

        using var forged = await client.PostAsJsonAsync("/api/admin/giftcodes", body, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, forged.StatusCode);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.giftcode_campaign"));

        using var made = await PostAsync(client, admin, "/api/admin/giftcodes", body);
        Assert.Equal(HttpStatusCode.OK, made.StatusCode);
        using var taken = await PostAsync(client, admin, "/api/admin/giftcodes",
            Campaign(Guid.NewGuid(), kind: 1, codes: new { code = "tet-2027", count = 1, randomLength = 10, prefix = (string?)null, uses = 100, players = (string[]?)null }));
        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        Assert.Equal("""{"error":"code_taken","reason":"TET2027"}""", await taken.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>
    /// The codes, their CSV and the uses (which name their codes) are a superadmin's to read: a code not used up is coins to whoever types
    /// it (reviews 1 and 2). Another admin reads the campaigns, not one code (mutation: drop the gate on any of the three, and it turns red).
    /// </summary>
    [Fact]
    public async Task Only_a_superadmin_reads_the_codes()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, TimeProvider.System);
        using var owner = await admin.SignedInAsync(Ct);
        var body = Campaign(Guid.NewGuid(), kind: 1, codes: new { code = "TET2027", count = 1, randomLength = 10, prefix = (string?)null, uses = 100, players = (string[]?)null });
        using var made = await PostAsync(owner, admin, "/api/admin/giftcodes", body);
        using var madeJson = JsonDocument.Parse(await made.Content.ReadAsStringAsync(Ct));
        var id = madeJson.RootElement.GetProperty("campaignId").GetInt64();
        await db.ScalarAsync<long>("INSERT INTO backoffice.role (name, description, is_superadmin) VALUES ('viewer', 'Reads', false) RETURNING id");

        using var viewer = await admin.SignedInAsync(Ct, "labviewer", "viewer");

        foreach (var path in new[] { $"/api/admin/giftcodes/{id}/codes", $"/api/admin/giftcodes/{id}/codes.csv", $"/api/admin/giftcodes/{id}/uses" })
        {
            using var refused = await viewer.GetAsync(path, Ct);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.DoesNotContain("TET2027", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        using var campaigns = await viewer.GetAsync("/api/admin/giftcodes", Ct);
        Assert.Equal(HttpStatusCode.OK, campaigns.StatusCode);
        using var codes = await owner.GetAsync($"/api/admin/giftcodes/{id}/codes", Ct);
        Assert.Contains("TET2027", await codes.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    private static object Campaign(Guid request, short kind, object codes)
    {
        var now = DateTimeOffset.UtcNow;
        return new
        {
            requestId = request, name = kind == 2 ? "Lô VIP" : "Lì xì Tết", note = (string?)null, kind, amountLeast = 10_000, amountMost = 10_000,
            startsAt = now.AddHours(-1), endsAt = now.AddDays(1), dailyFrom = (short?)null, dailyTo = (short?)null, mostUses = (int?)null,
            budget = (long?)null, perPlayer = 1, dailyMost = (int?)null, newWithinDays = (short?)null, needsPhone = false, leastDeposit = (long?)null,
            labels = (short[]?)null, mail = true, codes,
        };
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, AdminOverDatabase admin, string path, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-Token", admin.Csrf);
        return await client.SendAsync(request, Ct);
    }
}
