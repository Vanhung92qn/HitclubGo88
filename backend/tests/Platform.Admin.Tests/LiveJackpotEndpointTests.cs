using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// The pages "Hũ Tài Xỉu Live" (2305) and "Hũ Xóc Đĩa Live" (2306) through the REAL endpoints they use: the board
/// (<c>/api/admin/games/{id}/live-jackpot-table</c>, V811) of these two games alone, to a session alone; and the shell's jackpot pop, on each
/// game's own gates and on none beside them, seen standing on the board.
/// </summary>
public sealed class LiveJackpotEndpointTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_board_of_the_two_live_games_shows_the_ask_the_shell_took_on_a_gate_of_the_game()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);
        foreach (var game in new[] { 2305, 2306 })
        {
            await OpenRoundAsync(db, game);
        }

        // Refused before the ask: a gate the game does not have, a room.
        foreach (var (game, body) in new (int, object)[]
                 {
                     (2305, new { gate = 0 }), (2305, new { gate = 3 }), (2305, new { gate = 1, room = 0 }), (2306, new { gate = 0 }), (2306, new { gate = 8 }),
                 })
        {
            using var refused = await PopAsync(client, admin.Csrf, game, body);
            Assert.Equal((game, HttpStatusCode.BadRequest), (game, refused.StatusCode));
        }

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));
        foreach (var (game, gate, contribution) in new[] { (2305, 2, 100), (2306, 7, 50) })
        {
            foreach (var answer in new[] { ("asked", null, 7L), ("not_asked", "standing", 7L) })
            {
                using var asked = await PopAsync(client, admin.Csrf, game, new { gate });
                Assert.Equal(HttpStatusCode.OK, asked.StatusCode);
                var said = JsonNode.Parse(await asked.Content.ReadAsStringAsync(Ct))!;
                Assert.Equal(answer, ((string)said["status"]!, (string?)said["reason"], (long)said["gn"]!));
            }

            var board = await GetAsync(client, game);
            Assert.Equal((7L, 1), ((long)board["round"]!["gn"]!, (int)board["round"]!["status"]!));
            Assert.Equal((50_000_000L, contribution), ((long)board["jackpot"]!["amount"]!, (int)board["jackpot"]!["contributionBps"]!));
            var ask = Assert.Single(board["jackpot"]!["asks"]!.AsArray())!;
            Assert.Equal((gate, 1, "admin:labadmin"), ((int)ask["gate"]!, (int)ask["status"]!, (string)ask["askedBy"]!));
        }
    }

    [Fact]
    public async Task The_board_is_of_these_two_games_and_for_a_session_alone()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = Hitclub(db);
        using var client = await admin.SignedInAsync(Ct);
        foreach (var game in new[] { 601, 2415, 321 })
        {
            using var elsewhere = await client.GetAsync(Board(game), Ct);
            Assert.Equal(HttpStatusCode.NotFound, elsewhere.StatusCode);
        }

        using var stranger = admin.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using var refused = await stranger.GetAsync(Board(2305), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }

    /// <summary>The admin host of a Hitclub portal over <paramref name="db"/>, sign-up closed (the levers' lab gate), the two jackpots on.</summary>
    private static AdminOverDatabase Hitclub(TestDatabase db) => new(
        db,
        new FakeTimeProvider(DateTimeOffset.UtcNow),
        new Dictionary<string, string?>
        {
            [Portal.ConfigurationKey] = "hitclub",
            ["Identity:RegistrationOpen"] = "false",
            ["Jackpot:Games:2305:Enabled"] = "true",
            ["Jackpot:Games:2306:Enabled"] = "true",
        },
        services: services => services.AddSingleton<IPortalStampReader>(new Stamp("hitclub")));

    private static Uri Board(int game) => new($"/api/admin/games/{game}/live-jackpot-table", UriKind.Relative);

    private static async Task<JsonNode> GetAsync(HttpClient client, int game)
    {
        using var response = await client.GetAsync(Board(game), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
    }

    private static async Task<HttpResponseMessage> PopAsync(HttpClient client, string? csrf, int game, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/admin/games/{game}/jackpot-pop") { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-Token", csrf);
        return await client.SendAsync(request, Ct);
    }

    /// <summary>The Dealer's round 7 and ours on it, taking bets for another 20 s, as the owner.</summary>
    private static async Task OpenRoundAsync(TestDatabase db, int game)
    {
        await using var insert = db.Admin.CreateCommand(
            $"""
            WITH dealer AS (
                INSERT INTO game.live_round (game_id, session_id, phase, bet_open_at, bet_close_at, time_bet)
                VALUES ({game}, 7, 1, now() - interval '2 seconds', now() + interval '25 seconds', 27))
            INSERT INTO game.live_bet_round (game_id, session_id, opens_at, closes_at, dealer_closes_at)
            VALUES ({game}, 7, now() - interval '2 seconds', now() + interval '20 seconds', now() + interval '25 seconds')
            """);
        Assert.Equal(1, await insert.ExecuteNonQueryAsync(Ct));
    }

    /// <summary>The database stamped as the portal's, as its migrator stamps it (PortalGuard reads it before the host starts).</summary>
    private sealed class Stamp(string portal) : IPortalStampReader
    {
        public Task<string?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(portal);
    }
}
