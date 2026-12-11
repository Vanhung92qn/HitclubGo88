using System.Net;
using System.Text;
using System.Text.Json;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// The admin host's two per-address flood brakes, through the real host: the panel's reads (/me and every data endpoint) and the login are
/// counted apart. One limit of 60 a minute shared by both was spent by a panel switching between two money pages some ten times; every read
/// was then refused, /me too — so F5 showed the login form to a live session — and the login itself was refused as "too many attempts"
/// (owner's report, 2026-12-11). Each test has a host of its own, so its windows start with its first request.
/// </summary>
public sealed class AdminRateLimitTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_busy_panel_keeps_reading_past_what_the_login_may_spend()
    {
        await using var admin = new AdminOverDatabase(await fixture.CreateDatabaseAsync(), TimeProvider.System);
        using var client = await admin.SignedInAsync(Ct);

        // Well past the old shared 60 and the login's own 20: a panel polling from a few tabs, every answer the session's.
        var reads = Math.Max(100, AdminAuthEndpoints.SignInsPerMinute * 5);
        for (var i = 0; i < reads; i++)
        {
            using var me = await client.GetAsync(AdminAuthEndpoints.MePath, Ct);
            Assert.True(me.StatusCode == HttpStatusCode.OK, $"read {i + 1} of {reads}: {(int)me.StatusCode}");
        }
    }

    [Fact]
    public async Task The_login_has_a_tight_limit_of_its_own_and_spending_it_leaves_the_reads_alone()
    {
        await using var admin = new AdminOverDatabase(await fixture.CreateDatabaseAsync(), TimeProvider.System);
        using var client = admin.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

        // Not JSON: refused by the endpoint as a bad request, after the brake has counted it — no password hashed for the test.
        for (var i = 0; i < AdminAuthEndpoints.SignInsPerMinute; i++)
        {
            using var attempt = await PostNotJsonAsync(client);
            Assert.True(attempt.StatusCode == HttpStatusCode.BadRequest, $"attempt {i + 1}: {(int)attempt.StatusCode}");
        }

        using (var over = await PostNotJsonAsync(client))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, over.StatusCode);
            Assert.Equal("throttled", await ErrorOfAsync(over));
        }

        using var me = await client.GetAsync(AdminAuthEndpoints.MePath, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task The_reads_still_have_a_flood_brake_and_spending_it_leaves_the_login_alone()
    {
        await using var admin = new AdminOverDatabase(await fixture.CreateDatabaseAsync(), TimeProvider.System);
        using var stranger = admin.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

        // No session cookie: /me answers 401 without a query, so the whole budget is spent in a second or two.
        for (var i = 0; i < AdminAuthEndpoints.RequestsPerMinute; i++)
        {
            using var me = await stranger.GetAsync(AdminAuthEndpoints.MePath, Ct);
            Assert.True(me.StatusCode == HttpStatusCode.Unauthorized, $"read {i + 1}: {(int)me.StatusCode}");
        }

        using (var over = await stranger.GetAsync(AdminAuthEndpoints.MePath, Ct))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, over.StatusCode);
            Assert.Equal("throttled", await ErrorOfAsync(over));
        }

        // Same address, the reads' window spent: the owner can still sign in (SignedInAsync asserts the login's 200).
        using var owner = await admin.SignedInAsync(Ct);
    }

    private static async Task<HttpResponseMessage> PostNotJsonAsync(HttpClient client)
    {
        using var body = new StringContent("not json", Encoding.UTF8, "text/plain");
        return await client.PostAsync(AdminAuthEndpoints.LoginPath, body, Ct);
    }

    private static async Task<string?> ErrorOfAsync(HttpResponseMessage answer)
    {
        using var json = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(Ct));
        return json.RootElement.GetProperty("error").GetString();
    }
}
