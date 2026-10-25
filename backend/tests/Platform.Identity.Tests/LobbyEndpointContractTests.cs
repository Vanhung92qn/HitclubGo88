using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Core.Identity;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The REST calls of a logged-in lobby, through the real API: the exact empty answers the client reads as valid, and the
/// refresh cycle — an unknown or expired access token gets status 500, the client refreshes through /id and resends.
/// </summary>
public sealed class LobbyEndpointContractTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_lobby_call_answers_its_exact_empty_form()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "lobby0001");

        Assert.Equal("""{"status":0,"data":{"items":[]}}""", await GetAsync(client, "/gw/sa/?command=fetchBanner", access));
        Assert.Equal("""{"status":0,"data":{"items":[]}}""", await GetAsync(client, "/gw/sa/?command=getTopNews&type=2", access));
        Assert.Equal("""{"status":0,"data":{"items":[],"unread":0}}""", await GetAsync(client, "/gw/sa/?command=fetchInbox", access));
        Assert.Equal("""{"status":0,"data":{"timeCountDown":15}}""", await GetAsync(client, "/api100/gameapi/public/history/config", access));
        Assert.StartsWith("""{"status":1,""", await GetAsync(client, "/gw/sa/?command=readMessage&id=1", access), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_token_gets_status_500_and_the_refreshed_token_then_gets_the_answer()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        using var registered = await PostAsync(client, new { command = "register", username = "lobby0002", password = "secret123", displayName = "lobbyshow2" });
        var data = registered.RootElement.GetProperty("data");
        var refresh = data.GetProperty("refreshToken").GetString()!;

        var withoutToken = await GetAsync(client, "/gw/sa/?command=fetchBanner", null);
        var withGarbage = await GetAsync(client, "/gw/sa/?command=fetchBanner", "at_" + new string('A', 43));
        using var refreshed = JsonDocument.Parse(await GetAsync(client, $"/id?command=refreshToken&refreshToken={refresh}", null));
        var retried = await GetAsync(client, "/gw/sa/?command=fetchBanner", refreshed.RootElement.GetProperty("data").GetProperty("accessToken").GetString());

        Assert.StartsWith("""{"status":500,""", withoutToken, StringComparison.Ordinal);
        Assert.StartsWith("""{"status":500,""", withGarbage, StringComparison.Ordinal);
        Assert.Equal("""{"status":0,"data":{"items":[]}}""", retried);
    }

    /// <summary>
    /// fetch-mini-game-ranking (docs/THIET-KE-P5.md §4.11): the shape TaiXiuBetRankView.ts:36-52 reads — data.topAssets[0]
    /// .topUsers[] of {displayName, total} — from the real store when no round was played, and from a ranking with players;
    /// another minigame has none yet.
    /// </summary>
    [Fact]
    public async Task The_tai_xiu_ranking_answers_the_shape_the_client_reads_and_another_minigame_an_empty_one()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "rank00001");
        const string Empty = """{"status":0,"data":{"topAssets":[{"topUsers":[]}]}}""";

        Assert.Equal(Empty, await GetAsync(client, TaiXiuRankingPath, access));
        Assert.Equal(Empty, await GetAsync(client, "/gw/sa/?command=fetch-mini-game-ranking&gameName=X%C3%B3c%20%C4%90%C4%A9a", access));

        await using var ranked = api.WithWebHostBuilder(web => web.ConfigureServices(services =>
            services.AddSingleton<ITaiXiuRanking>(new FixedRanking([new PlayerNet(1, "winner01", 2_940), new PlayerNet(2, "winner02", 980)]))));
        Assert.Equal(
            """{"status":0,"data":{"topAssets":[{"topUsers":[{"displayName":"winner01","total":2940},{"displayName":"winner02","total":980}]}]}}""",
            await GetAsync(ranked.CreateClient(), TaiXiuRankingPath, access));
    }

    /// <summary>A ranking that cannot be read: HTTP 503, on which the client takes its overlay down and shows its connection error.</summary>
    [Fact]
    public async Task A_ranking_that_cannot_be_read_is_answered_with_HTTP_503_so_the_client_says_so()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var access = await SignUpAsync(api.CreateClient(), "rank00002");
        await using var failing = api.WithWebHostBuilder(web => web.ConfigureServices(services =>
            services.AddSingleton<ITaiXiuRanking>(new FixedRanking(null))));

        using var request = new HttpRequestMessage(HttpMethod.Get, TaiXiuRankingPath);
        request.Headers.TryAddWithoutValidation("Authorization", access);
        using var response = await failing.CreateClient().SendAsync(request, Ct);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));

        Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(1, body.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(IdentityMessages.Busy, body.RootElement.GetProperty("data").GetProperty("message").GetString());
    }

    /// <summary>
    /// The token itself cannot be checked: the pool gives no connection within its wait (three seconds in production
    /// since D3-1; one here, on a pool of one connection that the test holds). That is an answer that could not be read,
    /// like any other: HTTP 503 with the envelope, on every lobby route — the client takes its overlay down and says
    /// "Có lỗi xảy ra khi kết nối". It was a BARE HTTP 500: the check of the token sat outside the try that answers 503
    /// (review P5.6 round 4, D4-7). And never status 500 in the body: that tells the client to refresh a token that
    /// may be perfectly good. With the connection back, the same token is answered.
    /// </summary>
    [Theory]
    [InlineData("/gw/sa/?command=fetchBanner", """{"status":0,"data":{"items":[]}}""")]
    [InlineData("/api100/gameapi/public/history/config", """{"status":0,"data":{"timeCountDown":15}}""")]
    public async Task A_token_that_cannot_be_checked_is_answered_with_HTTP_503_and_the_envelope_not_a_bare_500(string path, string answered)
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var access = await SignUpAsync(api.CreateClient(), "lobby0003");
        var starved = new NpgsqlConnectionStringBuilder(api.Db.AppConnectionString) { MaxPoolSize = 1, Timeout = 1 }.ConnectionString;
        await using var busy = api.WithWebHostBuilder(web => web.UseSetting("ConnectionStrings:Platform", starved));
        var client = busy.CreateClient();
        var held = await busy.Services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync(Ct);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.TryAddWithoutValidation("Authorization", access);
            using var response = await client.SendAsync(request, Ct);
            var text = await response.Content.ReadAsStringAsync(Ct);

            Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, response.StatusCode);
            using var body = JsonDocument.Parse(text);
            Assert.Equal(1, body.RootElement.GetProperty("status").GetInt32());
            Assert.Equal(IdentityMessages.Busy, body.RootElement.GetProperty("data").GetProperty("message").GetString());
        }
        finally
        {
            await held.DisposeAsync();
        }

        Assert.Equal(answered, await GetAsync(client, path, access));
    }

    /// <summary>What the client asks for Tài Xỉu (TaiXiuBetRankView.ts:39).</summary>
    private const string TaiXiuRankingPath = "/gw/sa/?command=fetch-mini-game-ranking&gameName=T%C3%A0i%20X%E1%BB%89u";

    private static async Task<string> SignUpAsync(HttpClient client, string username)
    {
        using var reply = await PostAsync(client, new { command = "register", username, password = "secret123", displayName = username + "x" });
        return reply.RootElement.GetProperty("data").GetProperty("accessToken").GetString()!;
    }

    private static async Task<JsonDocument> PostAsync(HttpClient client, object body)
    {
        using var response = await client.PostAsJsonAsync("/id", body, Ct);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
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
        // HTTP 200 whatever the outcome: on any other code the client shows a generic error instead of refreshing.
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(Ct);
    }

    /// <summary>
    /// A ranking of fixed players, who won in the day's one settled round — or, without any, one whose read fails as a
    /// database out of reach does.
    /// </summary>
    private sealed class FixedRanking(IReadOnlyList<PlayerNet>? winners) : ITaiXiuRanking
    {
        public Task<RankingDelta> ReadNetWinningsAsync(
            DateTimeOffset settledFrom, DateTimeOffset settledUntil, long afterSid, int maxRounds, CancellationToken cancellationToken) =>
            winners is null
                ? throw new TimeoutException("The database did not answer.")
                : Task.FromResult(afterSid == 0 ? new RankingDelta(winners, 1, 1) : new RankingDelta([], afterSid, 0));
    }
}
