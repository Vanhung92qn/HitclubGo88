using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Games.NumberGame;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Platform.Infrastructure.Games.NumberGame;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.NumberGame;

namespace Platform.Admin.Tests;

/// <summary>
/// The admin's levers on Number Game 609 through the REAL endpoints the panel uses — its chỉnh cầu
/// (<c>/api/admin/games/609/numbergame-*</c>, V902) and the shell's auto-lose (<c>/api/admin/games/609/auto-lose</c>,
/// game.result_control) — with the version's real store closing the windows: through the endpoints, never a row written into the
/// database.
/// </summary>
public sealed class NumberGameLeverEndpointTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000;

    /// <summary>A whole number of K, as the client bets.</summary>
    private const long Ten = 10_000;

    private static readonly NumberGameBet Over = new(NumberGameBetKind.Over, 0);

    /// <summary>Turbo's three balls: 40 is Tài (38..75 of 75), so the first window pays Tài 1.91.</summary>
    private static readonly int[] Laid = [40, 60, 10];

    /// <summary>No draw lays one ball twice.</summary>
    private static readonly int[] Twice = [40, 40];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_set_through_the_page_waits_for_the_table_and_its_ball_reaches_the_board_at_the_close()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);
        var world = await NumberGameWorld.CreateAsync(db, Ct, NumberGameWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var state = await world.OpenAsync(lease, NumberGameWorld.Turbo, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(state.Round.Id, player, Over, Ten, Ct);

        // Refused before anything is written: another game's id, no CSRF token, a seventh table, a ball off the board, the same ball twice.
        using (var elsewhere = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/415/numbergame-result", new { table = 1, balls = Laid }))
        {
            Assert.Equal(HttpStatusCode.NotFound, elsewhere.StatusCode);
        }

        using (var forged = await SendAsync(client, csrf: null, HttpMethod.Post, "/api/admin/games/609/numbergame-result", new { table = 1, balls = Laid }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forged.StatusCode);
        }

        using (var seventh = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/609/numbergame-result", new { table = 7, balls = Laid }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, seventh.StatusCode);
        }

        // 40 is off a Mini table's 35-ball board, and no draw lays one ball twice.
        using (var offBoard = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/609/numbergame-result", new { table = 5, balls = Laid }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, offBoard.StatusCode);
        }

        using (var twice = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/609/numbergame-result", new { table = 1, balls = Twice }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, twice.StatusCode);
        }

        using (var set = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/609/numbergame-result", new { table = 1, balls = Laid, note = "thử" }))
        {
            Assert.Equal(HttpStatusCode.OK, set.StatusCode);
            var result = JsonNode.Parse(await set.Content.ReadAsStringAsync(Ct))!["result"]!;
            Assert.Equal(Laid, result["balls"]!.AsArray().Select(ball => (int)ball!));
            Assert.Equal("admin:labadmin", (string)result["createdBy"]!);
            Assert.Equal("thử", (string?)result["note"]);
        }

        // The page's board: the set waits, no window has a ball yet, and the money is the one real bet.
        var open = await GetAsync(client, "/api/admin/games/609/numbergame-table?table=1");
        Assert.Equal(75, (int)open["board"]!);
        Assert.All(open["round"]!["segments"]!.AsArray(), segment => Assert.Null(segment!["ball"]));
        Assert.Equal(Laid, open["pending"]!["balls"]!.AsArray().Select(ball => (int)ball!));
        var gate = Assert.Single(open["gates"]!.AsArray())!;
        Assert.Equal(((short)NumberGameBetKind.Over, 0, Ten, 1L), ((short)gate["kind"]!, (int)gate["index"]!, (long)gate["stake"]!, (long)gate["players"]!));
        Assert.Equal("over", (string)gate["wire"]!);
        Assert.Equal(player.Id, (long)Assert.Single(open["bettors"]!.AsArray())!["id"]!);
        // A table of its own: table 2 has neither the round nor the set.
        var elsewhereTable = await GetAsync(client, "/api/admin/games/609/numbergame-table?table=2");
        Assert.Null(elsewhereTable["round"]);
        Assert.Null(elsewhereTable["pending"]);

        // What those balls would do, by the rules: Tài 10 000 × 1.91 back on the first window, nothing on the other two.
        var preview = await GetAsync(client, "/api/admin/games/609/numbergame-preview?table=1&balls=40,60,10");
        Assert.Equal((Ten, 19_100L, Ten - 19_100L), ((long)preview["staked"]!, (long)preview["returned"]!, (long)preview["houseNet"]!));
        Assert.Equal([1, 2, 3], preview["segments"]!.AsArray().Select(segment => (int)segment!["segment"]!));
        Assert.Equal(Laid, preview["segments"]!.AsArray().Select(segment => (int)segment!["ball"]!));
        Assert.Equal(19_100L, (long)preview["segments"]![0]!["returned"]!);
        using (var bad = await client.GetAsync(new Uri("/api/admin/games/609/numbergame-preview?table=1&balls=40,40,10", UriKind.Relative), Ct))
        {
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        }

        // The house's own pick weighs every ball of the drum: three of them, and never one Tài wins on.
        var best = await GetAsync(client, "/api/admin/games/609/numbergame-best?table=1");
        var bestBalls = best["balls"]!.AsArray().Select(ball => (int)ball!).ToArray();
        Assert.Equal(3, bestBalls.Length);
        Assert.True(bestBalls[0] <= 37, $"The house keeps Tài's stake only under the line; the first ball was {bestBalls[0]}.");
        Assert.Equal(Ten, (long)best["houseNet"]!);

        var close = await world.CloseAsync(lease, state.Round.Id, Ct);
        Assert.Equal(NumberGameLever.SetResult, close.Lever);
        Assert.Equal((short)40, close.Ball);
        var closed = await GetAsync(client, "/api/admin/games/609/numbergame-table?table=1");
        Assert.Equal(40, (int)closed["round"]!["segments"]![0]!["ball"]!);
        Assert.True((bool)closed["round"]!["segments"]![0]!["steered"]!);
        Assert.Equal(Ten - 19_100L, (long)closed["round"]!["houseNet"]!);
        // Bound to the round at its first close: the table has nothing waiting any more.
        Assert.Null(closed["pending"]);

        await world.SettleAsync(lease, state.Round.Id, Ct);
        Assert.Equal(Funds - Ten + 19_100, await world.BalanceAsync(player.Main, Ct));

        // The windows after it take the balls that follow, from the round's own bound set.
        await world.CloseAsync(lease, state.Round.Id, Ct);
        var second = await world.ReadAsync(state.Round.Id, Ct);
        Assert.Equal((short)60, second.At(2).Ball);

        using var clear = await SendAsync(client, admin.Csrf, HttpMethod.Delete, "/api/admin/games/609/numbergame-result?table=1", body: null);
        Assert.False((bool)JsonNode.Parse(await clear.Content.ReadAsStringAsync(Ct))!["cleared"]!);
    }

    [Fact]
    public async Task Auto_lose_set_through_the_page_makes_the_close_lay_a_ball_the_real_players_lose_on()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);
        var world = await NumberGameWorld.CreateAsync(db, Ct, NumberGameWorld.SignUpClosed);

        using (var set = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/609/auto-lose", new { percent = 100 }))
        {
            Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        }

        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var state = await world.OpenAsync(lease, NumberGameWorld.Turbo, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(state.Round.Id, player, Over, Ten, Ct);

        // The dial strikes every window with money on it: of the balls left, one the house keeps the most on — here any Xỉu ball.
        var close = await world.CloseAsync(lease, state.Round.Id, Ct);
        Assert.Equal(NumberGameLever.AutoLose, close.Lever);
        Assert.True(close.Ball <= 37, $"Tài had to lose; the ball was {close.Ball}.");
        var board = await GetAsync(client, "/api/admin/games/609/numbergame-table?table=1");
        Assert.True((bool)board["round"]!["segments"]![0]!["steered"]!);
        Assert.Equal(Ten, (long)board["round"]!["houseNet"]!);

        await world.SettleAsync(lease, state.Round.Id, Ct);
        Assert.Equal(Funds - Ten, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task While_public_sign_up_is_open_the_page_sets_nothing()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(
            db,
            new FakeTimeProvider(DateTimeOffset.UtcNow),
            new Dictionary<string, string?> { [Portal.ConfigurationKey] = "hitclub", ["Identity:RegistrationOpen"] = "true" },
            services: services => services.AddSingleton<IPortalStampReader>(new Stamp("hitclub")));
        using var client = await admin.SignedInAsync(Ct);

        using var refused = await SendAsync(client, admin.Csrf, HttpMethod.Post, "/api/admin/games/609/numbergame-result", new { table = 1, balls = Laid });

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("disabled", (string?)JsonNode.Parse(await refused.Content.ReadAsStringAsync(Ct))!["error"]);
        var board = await GetAsync(client, "/api/admin/games/609/numbergame-table?table=1");
        Assert.Null(board["pending"]);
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
