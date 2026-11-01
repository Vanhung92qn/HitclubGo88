using System.Net.Http.Json;
using System.Text.Json;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// Trên Dưới's two popups and its icon through the real API (docs/HOP-DONG-TREN-DUOI.md §8, §9): every name as the client reads
/// it (TrenDuoiBetHistoryView.ts:93-101, TrenDuoiBetRankView.ts:82-89), a player's history its own, the newest card first.
/// </summary>
public sealed class TrenDuoiEndpointContractTests(PostgresFixture fixture)
{
    private const string JackpotsPath = "/api100/gameapi/public/jackpot/all";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(string Access, long PlayerId)> SignUpAsync(HttpClient client, string username)
    {
        using var response = await client.PostAsJsonAsync("/id", new { command = "register", username, password = "secret123", displayName = username + "x" }, Ct);
        using var reply = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return (reply.RootElement.GetProperty("data").GetProperty("accessToken").GetString()!, 0);
    }

    private static async Task<string> GetAsync(HttpClient client, string path, string? accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (accessToken is not null)
        {
            // Raw, no "Bearer": GameHTTPNetwork.ts:145.
            request.Headers.TryAddWithoutValidation("Authorization", accessToken);
        }

        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(Ct);
    }

    /// <summary>An ended session, as its moves write it: the first card, a guess up to a ten, stopped at 2,350.</summary>
    private static async Task SessionAsync(TestDatabase db, long id, string username, short status, long credit, long? jackpot = null)
    {
        await using var command = db.Admin.CreateCommand(
            $"""
            WITH me AS (SELECT p.id AS player_id FROM identity.player AS p WHERE p.username = '{username}'),
                 s AS (
                    INSERT INTO game.trenduoi_session (id, game_id, player_id, login_id, stake, status, step, credit, current_card, next_card, auto_dir, aces, jackpot_won,
                                                        watch_token, deadline_at, business_day, ended_at)
                    SELECT {id}, 206, me.player_id, 1, 1000, {status}, 1, {credit}, 36, 40, 1, 0, {(jackpot is { } j ? j : "NULL")},
                           gen_random_uuid(), now(), '2026-11-01', now()
                      FROM me
                    RETURNING id)
            INSERT INTO game.trenduoi_step (session_id, step, direction, drawn_card, card, credit_before, credit_after, at)
            SELECT s.id, v.step, v.direction, v.card, v.card, v.before, v.after, '2026-11-01T01:00:00Z'::timestamptz + v.step * interval '1 second'
              FROM s, (VALUES (0, 0::smallint, 32::smallint, 1000::bigint, 1000::bigint), (1, 1::smallint, 36::smallint, 1000::bigint, {credit}::bigint)) AS v(step, direction, card, before, after)
            """);
        Assert.Equal(2, await command.ExecuteNonQueryAsync(Ct));
    }

    [Fact]
    public async Task The_history_is_the_players_own_a_line_a_card_every_name_as_the_client_reads_it()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var (access, _) = await SignUpAsync(client, "updown01");
        await SignUpAsync(client, "updown02");
        await SessionAsync(api.Db, 7, "updown01", status: 2, credit: 2_350);
        await SessionAsync(api.Db, 8, "updown02", status: 2, credit: 9_000);

        var reply = await GetAsync(client, "/gw/sa/?command=fetchUpdownBettingHistory&limit=6&skip=0", access);

        using var page = JsonDocument.Parse(reply);
        var data = page.RootElement.GetProperty("data");
        Assert.Equal(0, page.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(2, data.GetProperty("count").GetInt64());
        var items = data.GetProperty("items");
        Assert.Equal(2, items.GetArrayLength());
        var newest = items[0];
        Assert.Equal(7, newest.GetProperty("sessionId").GetInt64());
        Assert.Equal(1_000, newest.GetProperty("betting").GetInt64());
        Assert.Equal(2_350, newest.GetProperty("credit").GetInt64());
        Assert.Equal(36, newest.GetProperty("itemId").GetInt32());
        Assert.Equal(1, newest.GetProperty("predictId").GetInt32());
        Assert.Equal(2, newest.GetProperty("turn").GetInt32());
        Assert.Equal(DateTimeOffset.Parse("2026-11-01T01:00:01Z", System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds(), newest.GetProperty("createdTime").GetInt64());
        Assert.Equal(0, items[1].GetProperty("predictId").GetInt32());
        Assert.Equal(1, items[1].GetProperty("turn").GetInt32());

        // A page past the end: the count stays, no items.
        Assert.Equal("""{"status":0,"data":{"count":2,"items":[]}}""", await GetAsync(client, "/gw/sa/?command=fetchUpdownBettingHistory&limit=6&skip=6", access));
    }

    [Fact]
    public async Task The_ranking_shows_sessions_that_came_out_ahead_the_most_first()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var (access, _) = await SignUpAsync(client, "updown03");
        await SessionAsync(api.Db, 11, "updown03", status: 2, credit: 2_350);
        await SessionAsync(api.Db, 12, "updown03", status: 2, credit: 900); // Stopped under its stake: on no ranking.
        await SessionAsync(api.Db, 13, "updown03", status: 3, credit: 0); // Lost: on no ranking.
        await SessionAsync(api.Db, 14, "updown03", status: 3, credit: 0, jackpot: 50_000); // Lost after a jackpot: what it won.

        var reply = await GetAsync(client, "/gw/sa/?command=fetchSpinBoard&limit=6&skip=0", access);

        using var page = JsonDocument.Parse(reply);
        var data = page.RootElement.GetProperty("data");
        Assert.Equal(2, data.GetProperty("count").GetInt64());
        var top = data.GetProperty("items")[0];
        Assert.Equal(50_000, top.GetProperty("credit").GetInt64());
        Assert.Equal("Nổ hũ", top.GetProperty("description").GetString());
        Assert.Equal(1_000, top.GetProperty("betting").GetInt64());
        Assert.Equal("updown03x", top.GetProperty("displayName").GetString());
        Assert.True(top.GetProperty("createdTime").GetInt64() > 0);
        Assert.Equal("Thắng lớn", data.GetProperty("items")[1].GetProperty("description").GetString());
    }

    [Fact]
    public async Task The_lobbys_icon_has_three_jackpots_of_the_game_only_once_it_is_open()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        Assert.Equal("""{"code":0,"data":{"jackpots":[]}}""", await GetAsync(client, JackpotsPath, null));

        await using (var open = api.Db.Admin.CreateCommand("UPDATE game.game_switch SET open = true WHERE game_id = 206"))
        {
            await open.ExecuteNonQueryAsync(Ct);
        }

        Assert.Equal(
            """{"code":0,"data":{"jackpots":[{"gameId":206,"gameName":"206","betting":1000,"balance":20000},{"gameId":206,"gameName":"206","betting":10000,"balance":200000},{"gameId":206,"gameName":"206","betting":100000,"balance":2000000}]}}""",
            await GetAsync(client, JackpotsPath, null));
    }
}
