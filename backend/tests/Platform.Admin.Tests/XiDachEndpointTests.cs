using System.Net;
using System.Net.Http.Json;
using Games.XiDach;
using Microsoft.Extensions.Time.Testing;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// The Xì Dách page's calls (AdminXiDachEndpoints) through the real admin host: each answers for the gid of a version of
/// <see cref="XiDachVariants.All"/> — Xì Hoàng Gia's 422, AutoDrawTo21's 2422 — and is 404 for any other id, writing nothing (steps X1d
/// and X2 of docs/cong/THIET-KE-XI-DACH-DOI-B.md); a version's page never sets or cancels another version's table. What a set result
/// does is proved by XiDachResultAdminTests, the board by XiDachAdminBoardTests.
/// </summary>
public sealed class XiDachEndpointTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_call_answers_for_a_version_of_xi_dach_and_is_404_for_any_other_id_writing_nothing()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(
            db, new FakeTimeProvider(DateTimeOffset.UtcNow), new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" });
        using var client = await admin.SignedInAsync(Ct);
        var table = await db.ScalarAsync<long>("SELECT id FROM game.xidach_table WHERE game_id = 422 AND kind = 1 ORDER BY id LIMIT 1");
        var table2422 = await db.ScalarAsync<long>("SELECT id FROM game.xidach_table WHERE game_id = 2422 AND kind = 1 ORDER BY id LIMIT 1");

        // 423 and 0: no game of the family; 7994 and 3966: the clients' gids, never a canonical id.
        foreach (var id in new[] { 423, 0, 7994, 3966 })
        {
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(client, HttpMethod.Get, $"/api/admin/games/{id}/xidach-table", admin.Csrf));
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(client, HttpMethod.Get, $"/api/admin/games/{id}/xidach-day", admin.Csrf));
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(client, HttpMethod.Get, $"/api/admin/games/{id}/xidach-round/1", admin.Csrf));
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(client, HttpMethod.Post, $"/api/admin/games/{id}/xidach-result", admin.Csrf, Target(table)));
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(client, HttpMethod.Delete, $"/api/admin/games/{id}/xidach-result?table={table}", admin.Csrf));
        }

        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.xidach_result_override"));
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action LIKE 'xidach.%'"));

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, HttpMethod.Get, "/api/admin/games/422/xidach-table", admin.Csrf));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, HttpMethod.Get, "/api/admin/games/422/xidach-day", admin.Csrf));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, HttpMethod.Post, "/api/admin/games/422/xidach-result", admin.Csrf, Target(table)));
        Assert.Equal(1, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_result_override WHERE table_id = {table} AND status = 1 AND kind = 4"));

        // 2422's page answers for 2422's tables: it sets one, and neither sets nor cancels 422's.
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, HttpMethod.Get, "/api/admin/games/2422/xidach-table", admin.Csrf));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, HttpMethod.Get, "/api/admin/games/2422/xidach-day", admin.Csrf));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, HttpMethod.Post, "/api/admin/games/2422/xidach-result", admin.Csrf, Target(table2422)));
        Assert.Equal(1, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_result_override WHERE table_id = {table2422} AND status = 1 AND kind = 4"));
        Assert.NotEqual(HttpStatusCode.OK, await StatusAsync(client, HttpMethod.Post, "/api/admin/games/2422/xidach-result", admin.Csrf, Target(table)));
        await StatusAsync(client, HttpMethod.Delete, $"/api/admin/games/2422/xidach-result?table={table}", admin.Csrf);
        Assert.Equal(1, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_result_override WHERE table_id = {table} AND status = 1"));

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, HttpMethod.Delete, $"/api/admin/games/422/xidach-result?table={table}", admin.Csrf));
        Assert.Equal(1, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_result_override WHERE table_id = {table} AND status = 3"));
        Assert.Equal(1, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_result_override WHERE table_id = {table2422} AND status = 1"));
        Assert.Equal(
            ["xidach.result.clear game:422", "xidach.result.set game:422", "xidach.result.set game:2422", "xidach.result.set.refused game:2422"],
            await db.ScalarAsync<string[]>("SELECT array_agg(action || ' ' || target ORDER BY action, target DESC) FROM audit.event WHERE action LIKE 'xidach.%'"));
    }

    // A Xì Dách (kind 4), no pair: a target the rules take.
    private static object Target(long table) => new { tableId = table, kind = 4, points = (int?)null, pair = false, note = (string?)null };

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, HttpMethod method, string path, string? csrf, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (csrf is not null)
        {
            request.Headers.Add("X-CSRF-Token", csrf);
        }

        using var response = await client.SendAsync(request, Ct);
        return response.StatusCode;
    }
}
