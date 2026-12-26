using System.Net;
using System.Text.Json.Nodes;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// Tài Xỉu 100's page over HTTP (V970): the board, the day and a round behind a session, and for that game alone. What they say of a round:
/// TaiXiuJackpotTests.The_admins_board_day_and_round_tell_the_real_money_from_the_crowds_and_what_the_house_keeps.
/// </summary>
public sealed class TaiXiuBoardEndpointTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_board_the_day_and_a_round_answer_a_session_alone_and_for_that_game_alone()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, TimeProvider.System);
        using var client = await admin.SignedInAsync(Ct);

        var board = JsonNode.Parse(await client.GetStringAsync("/api/admin/games/100/taixiu-board", Ct))!.AsObject();
        foreach (var part in new[] { "now", "round", "live", "last", "bettors", "history", "pending", "jackpot" })
        {
            Assert.True(board.ContainsKey(part), part);
        }

        var day = JsonNode.Parse(await client.GetStringAsync("/api/admin/games/100/taixiu-day", Ct))!;
        Assert.Equal((0, 0), ((int)day["day"]!["rounds"]!, day["rounds"]!.AsArray().Count));

        foreach (var path in new[] { "100/taixiu-round/1", "101/taixiu-board", "101/taixiu-day", "101/taixiu-round/1", "65636/taixiu-board" })
        {
            using var answer = await client.GetAsync($"/api/admin/games/{path}", Ct);
            Assert.True(answer.StatusCode == HttpStatusCode.NotFound, $"{path}: {(int)answer.StatusCode}");
        }

        using var stranger = admin.CreateClient();
        foreach (var path in new[] { "taixiu-board", "taixiu-day", "taixiu-round/1" })
        {
            using var answer = await stranger.GetAsync($"/api/admin/games/100/{path}", Ct);
            Assert.True(answer.StatusCode == HttpStatusCode.Unauthorized, $"{path}: {(int)answer.StatusCode}");
        }
    }
}
