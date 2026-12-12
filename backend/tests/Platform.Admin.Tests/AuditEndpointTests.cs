using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// The page "Nhật ký kiểm toán" (B8, docs/THIET-KE-VONG-DOI-DU-LIEU.md §21) through the real admin host and database, signed in with a real
/// TOTP code: a superadmin reads the acts — the sign-in itself among them, by the session's admin —, filtered; any other admin is refused;
/// a filter the page cannot read is refused by its name, never dropped.
/// </summary>
public sealed class AuditEndpointTests(PostgresFixture fixture)
{
    private const string Page = "/api/admin/audit";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_superadmin_reads_the_acts_filtered_and_every_filter_it_cannot_read_is_refused_by_its_name()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, new FakeTimeProvider(DateTimeOffset.UtcNow));
        using var client = await admin.SignedInAsync(Ct);
        await db.ScalarAsync<long>(
            "INSERT INTO audit.event (action, target, detail) VALUES ('login.failure', 'username:ghost', '{\"reason\": \"unknown_user\"}') RETURNING id");

        long adminId;
        using (var all = await ReadAsync(client, ""))
        {
            var root = all.RootElement;
            var rows = root.GetProperty("rows").EnumerateArray().ToArray();
            // The admin's creation and its sign-in, then the failed login under a name no admin has: newest first.
            Assert.Equal(3, rows.Length);
            Assert.Equal(("login.failure", JsonValueKind.Null), (rows[0].GetProperty("action").GetString(), rows[0].GetProperty("actor").ValueKind));
            Assert.Equal(("login.success", "labadmin"), (rows[1].GetProperty("action").GetString(), rows[1].GetProperty("actor").GetString()));
            Assert.Equal(("admin_user.create", "admin_user:labadmin"), (rows[2].GetProperty("action").GetString(), rows[2].GetProperty("target").GetString()));
            Assert.Equal("unknown_user", rows[0].GetProperty("detail").GetProperty("reason").GetString());
            adminId = rows[1].GetProperty("actorId").GetInt64();
            Assert.Equal((3, JsonValueKind.Null), (root.GetProperty("matched").GetInt32(), root.GetProperty("next").ValueKind));
            var facets = root.GetProperty("facets");
            Assert.Equal((1, 3), (facets.GetProperty("noActor").GetInt32(), facets.GetProperty("total").GetInt32()));
            Assert.Equal(["labadmin"], facets.GetProperty("admins").EnumerateArray().Select(a => a.GetProperty("username").GetString()));
            Assert.Equal(["admin_user", "username"], facets.GetProperty("targetKinds").EnumerateArray().Select(k => k.GetProperty("name").GetString()));
        }

        Assert.Equal(["login.success", "admin_user.create"], await ActionsAsync(client, $"?actor={adminId}"));
        Assert.Equal(["login.failure"], await ActionsAsync(client, "?actor=none"));
        Assert.Equal(["login.failure", "login.success"], await ActionsAsync(client, "?action=login."));
        Assert.Equal(["login.failure"], await ActionsAsync(client, "?target=username:ghost"));
        Assert.Equal(["login.failure"], await ActionsAsync(client, "?kind=username&limit=1"));
        Assert.Empty(await ActionsAsync(client, "?target=username:gho"));
        Assert.Empty(await ActionsAsync(client, "?from=2000-01-01&to=2000-01-02"));
        Assert.Equal(["login.failure", "login.success", "admin_user.create"], await ActionsAsync(client, "?action=&target=&from="));

        using (var first = await ReadAsync(client, "?limit=1"))
        {
            var next = first.RootElement.GetProperty("next").GetInt64();
            using var second = await ReadAsync(client, $"?limit=1&before={next}");
            Assert.Equal("login.success", second.RootElement.GetProperty("rows")[0].GetProperty("action").GetString());
            Assert.Equal(JsonValueKind.Null, second.RootElement.GetProperty("facets").ValueKind);
        }

        (string Query, string Error)[] refusals =
        [
            ("?actor=abc", "bad_actor"),
            ("?actor=0", "bad_actor"),
            ("?action=Login.success", "bad_action"),
            ("?action=login%27--", "bad_action"),
            ($"?target={new string('x', 201)}", "bad_target"),
            ("?kind=a%20b", "bad_kind"),
            ("?from=2026-12-12&to=2026-12-11", "bad_range"),
            ("?from=12/11/2026", "bad_range"),
            ("?before=0", "bad_page"),
            ("?before=x", "bad_page"),
            ("?limit=0", "bad_page"),
            ("?limit=201", "bad_page"),
            ("?actor=1&actor=2", "bad_request"),
        ];
        foreach (var (query, error) in refusals)
        {
            Assert.Equal((HttpStatusCode.BadRequest, error), await RefusedAsync(client, query));
        }

        // Another admin: not this page. Nobody signed in: not at all.
        await db.ScalarAsync<long>("INSERT INTO backoffice.role (name, description, is_superadmin) VALUES ('viewer', 'Reads', false) RETURNING id");
        using (var viewer = await admin.SignedInAsync(Ct, "labviewer", "viewer"))
        {
            Assert.Equal((HttpStatusCode.Forbidden, "forbidden"), await RefusedAsync(viewer, ""));
        }

        using var stranger = admin.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        using var anonymous = await stranger.GetAsync(Page, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    private static async Task<JsonDocument> ReadAsync(HttpClient client, string query)
    {
        using var response = await client.GetAsync(Page + query, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>The status and the error a refusal answers with; a page served instead is no error at all (null).</summary>
    private static async Task<(HttpStatusCode Status, string? Error)> RefusedAsync(HttpClient client, string query)
    {
        using var response = await client.GetAsync(Page + query, Ct);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return (response.StatusCode, body.RootElement.TryGetProperty("error", out var error) ? error.GetString() : null);
    }

    private static async Task<string?[]> ActionsAsync(HttpClient client, string query)
    {
        using var page = await ReadAsync(client, query);
        return page.RootElement.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("action").GetString()).ToArray();
    }
}
