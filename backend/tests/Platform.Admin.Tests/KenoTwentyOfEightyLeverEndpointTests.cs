using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Games.Keno.TwentyOfEighty;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Platform.Infrastructure.Games.Keno.TwentyOfEighty;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Keno.TwentyOfEighty;

namespace Platform.Admin.Tests;

/// <summary>
/// The admin's levers on Keno 2415 through the REAL endpoints the panel uses — its chỉnh cầu (<c>/api/admin/games/2415/keno80-*</c>, V691) and the
/// shell's auto-lose (<c>/api/admin/games/2415/auto-lose</c>, game.result_control) — and the version's real store closing the round: through the
/// endpoints, never a row written into the database.
/// </summary>
public sealed class KenoTwentyOfEightyLeverEndpointTests(PostgresFixture fixture)
{
    /// <summary>The top twenty balls, sent falling: total 1,410 — Tài.</summary>
    private static readonly int[] Top = [.. Enumerable.Range(61, 20).Reverse()];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_set_through_the_page_is_laid_by_the_next_close_and_its_balls_reach_the_board_only_then()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct, KenoTwentyOfEightyWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.TakeAsync(round.Id, player, TwentyOfEightyBetType.Big, 3_000, Ct);

        // Refused before anything is written: another game's id, no CSRF token, nineteen balls.
        using (var elsewhere = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/415/keno80-result", new { balls = Top }))
        {
            Assert.Equal(HttpStatusCode.NotFound, elsewhere.StatusCode);
        }

        using (var forged = await SendAsync(client, csrf: null, HttpMethod.Post, "/api/admin/games/2415/keno80-result", new { balls = Top }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forged.StatusCode);
        }

        using (var short19 = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/2415/keno80-result", new { balls = Top[..19] }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, short19.StatusCode);
        }

        using (var set = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/2415/keno80-result", new { balls = Top, note = "thử" }))
        {
            Assert.Equal(HttpStatusCode.OK, set.StatusCode);
            var result = JsonNode.Parse(await set.Content.ReadAsStringAsync(Ct))!["result"]!;
            Assert.Equal(Top.Order(), result["balls"]!.AsArray().Select(ball => (int)ball!));
            Assert.Equal("admin:labadmin", (string)result["createdBy"]!);
        }

        var open = await GetAsync(client, "/api/admin/games/2415/keno80-table");
        Assert.Null(open["round"]!["balls"]);
        Assert.Equal(Top.Order(), open["pending"]!["balls"]!.AsArray().Select(ball => (int)ball!));
        var preview = await GetAsync(client, $"/api/admin/games/2415/keno80-preview?balls={string.Join(',', Enumerable.Range(1, 20))}");
        Assert.Equal((210, 3_000L, 0L, 3_000L), ((int)preview["total"]!, (long)preview["staked"]!, (long)preview["returned"]!, (long)preview["houseNet"]!));
        using (var bad = await client.GetAsync(new Uri("/api/admin/games/2415/keno80-preview?balls=1,2,3", UriKind.Relative), Ct))
        {
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        }

        var close = await world.CloseAsync(lease, round.Id, Ct);
        Assert.Equal(KenoTwentyOfEightyLever.SetResult, close.Lever);
        Assert.Equal(Top.Order(), close.Balls!.Order.Order());
        var closed = await GetAsync(client, "/api/admin/games/2415/keno80-table");
        Assert.Equal(close.Balls.Order, closed["round"]!["balls"]!.AsArray().Select(ball => (int)ball!));
        // Tài 3,000 × 1.92 back.
        Assert.Equal(3_000L - 5_760L, (long)closed["round"]!["houseNet"]!);
        Assert.Null(closed["pending"]);

        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(100_000L - 3_000L + 5_760L, await world.BalanceAsync(player.Main, Ct));
        using var clear = await SendAsync(client, admin.Csrf, HttpMethod.Delete, "/api/admin/games/2415/keno80-result", body: null);
        Assert.False((bool)JsonNode.Parse(await clear.Content.ReadAsStringAsync(Ct))!["cleared"]!);
    }

    [Fact]
    public async Task Auto_lose_set_through_the_page_makes_the_close_lay_a_draw_the_real_players_lose_on()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct, KenoTwentyOfEightyWorld.SignUpClosed);

        using (var set = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/2415/auto-lose", new { percent = 100 }))
        {
            Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        }

        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.TakeAsync(round.Id, player, TwentyOfEightyBetType.Big, 10_000, Ct);

        // Of the 2,000 fair draws the lever weighs, the first that makes Tài lose keeps the whole stake: every Xỉu draw does.
        var close = await world.CloseAsync(lease, round.Id, Ct);
        Assert.Equal(KenoTwentyOfEightyLever.AutoLose, close.Lever);
        Assert.False(TwentyOfEightyOutcome.Of(close.Balls!).Wins(TwentyOfEightyBetType.Big));
        var board = await GetAsync(client, "/api/admin/games/2415/keno80-table");
        Assert.True((bool)board["round"]!["steered"]!);
        Assert.Equal(10_000L, (long)board["round"]!["houseNet"]!);

        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(90_000L, await world.BalanceAsync(player.Main, Ct));
    }

    /// <summary>The admin host of a Hitclub portal over <paramref name="db"/>, sign-up closed (the levers' lab gate).</summary>
    private static AdminOverDatabase Hitclub(TestDatabase db) => new(
        db,
        new FakeTimeProvider(DateTimeOffset.UtcNow),
        new Dictionary<string, string?> { [Portal.ConfigurationKey] = "hitclub", ["Identity:RegistrationOpen"] = "false" },
        services: services => services.AddSingleton<IPortalStampReader>(new Stamp("hitclub")));

    private static async Task<JsonNode> GetAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string? csrf, HttpMethod method, string path, object? body)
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

        return await client.SendAsync(request, Ct);
    }

    /// <summary>The database stamped as the portal's, as its migrator stamps it (PortalGuard reads it before the host starts).</summary>
    private sealed class Stamp(string portal) : IPortalStampReader
    {
        public Task<string?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(portal);
    }
}
