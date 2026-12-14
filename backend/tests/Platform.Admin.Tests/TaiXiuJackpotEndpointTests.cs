using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// Tài Xỉu's jackpot on the admin's page (docs/THIET-KE-HU.md §13.8; Pha 3 step 4b, C4a), over HTTP through the real admin host and
/// database, a round taking bets: off — Sunwin's compose, and the portals' until the owner turns it on — the board says so and the pop
/// answers 409 "disabled", audited, asking nothing; on, the pop takes a side (1 Tài, 2 Xỉu) and no room, refuses anything else with 400,
/// and is asked once; the board then shows it with the pool.
/// </summary>
public sealed class TaiXiuJackpotEndpointTests(PostgresFixture fixture)
{
    private const string Pop = "/api/admin/games/100/jackpot-pop";
    private const string Table = "/api/admin/games/100/table";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Off_the_board_says_so_and_the_pop_answers_409_audited_asking_nothing()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, TimeProvider.System, Settings("false"));
        using var client = await admin.SignedInAsync(Ct);
        await OpenRoundAsync(db);

        var board = JsonNode.Parse(await client.GetStringAsync(Table, Ct))!;
        Assert.False((bool)board["jackpot"]!["on"]!);

        using var answer = await PostAsync(client, admin.Csrf, new { gate = 1 });
        Assert.Equal(HttpStatusCode.Conflict, answer.StatusCode);
        Assert.Equal("disabled", (string?)JsonNode.Parse(await answer.Content.ReadAsStringAsync(Ct))!["error"]);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'jackpot.pop.refused' AND target = 'game:100' AND detail->>'reason' = 'jackpot_off'"));
    }

    [Fact]
    public async Task On_the_pop_takes_a_side_and_no_room_refuses_anything_else_and_shows_on_the_board()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, TimeProvider.System, Settings("true"));
        using var client = await admin.SignedInAsync(Ct);
        var round = await OpenRoundAsync(db);

        foreach (var wrong in new object[] { new { gate = 0 }, new { gate = 3 }, new { gate = 1, room = 0 }, new { room = 1 } })
        {
            using var refused = await PostAsync(client, admin.Csrf, wrong);
            Assert.True(refused.StatusCode == HttpStatusCode.BadRequest, $"{System.Text.Json.JsonSerializer.Serialize(wrong)} answered {(int)refused.StatusCode}");
        }

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));

        using var asked = await PostAsync(client, admin.Csrf, new { gate = 2, note = "thử" });
        Assert.Equal(HttpStatusCode.OK, asked.StatusCode);
        var body = JsonNode.Parse(await asked.Content.ReadAsStringAsync(Ct))!;
        Assert.Equal(("asked", 7L), ((string?)body["status"], (long)body["gn"]!));
        Assert.Equal($"{round}:2:1", await db.ScalarAsync<string>("SELECT round_id || ':' || gate || ':' || status FROM game.jackpot_pop WHERE game_id = 100"));

        var board = JsonNode.Parse(await client.GetStringAsync(Table, Ct))!["jackpot"]!;
        Assert.True((bool)board["on"]!);
        Assert.Equal(await db.ScalarAsync<long>("SELECT amount FROM game.jackpot_pool WHERE game_id = 100"), (long)board["amount"]!);
        var ask = Assert.Single(board["asks"]!.AsArray())!;
        Assert.Equal((2, 1, "thử"), ((int)ask["gate"]!, (int)ask["status"]!, (string?)ask["note"]));
    }

    // The lab's sign-up closed, and Tài Xỉu's jackpot switch as given.
    private static Dictionary<string, string?> Settings(string enabled) =>
        new() { ["Identity:RegistrationOpen"] = "false", ["Jackpot:Games:100:Enabled"] = enabled };

    // A round of 100 taking bets for twenty more seconds, session 7, as the OWNER: what the ask reads.
    private static async Task<long> OpenRoundAsync(TestDatabase db)
    {
        await using var insert = db.Admin.CreateCommand(
            """
            INSERT INTO game.round (game_id, sid, bet_ms, pay_ms, rake_bp, min_stake, opens_at, closes_at)
            VALUES (100, 7, 22000, 15000, 200, 1000, now() - interval '2 seconds', now() + interval '20 seconds')
            RETURNING id
            """);
        return (long)(await insert.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string? csrf, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Pop) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-Token", csrf);
        return await client.SendAsync(request, Ct);
    }
}
