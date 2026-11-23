using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Platform.Api.Live;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Shell;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The C5 live pages' REST through the real API (docs/THIET-KE-LIVE.md §6.2, C3b step 2), every name as the three families read it:
/// get-token gives a ticket of the caller's own login, the balance is the caller's main account, an ended session is status 500 (the
/// page refreshes its token and asks again), a bundle's CONFIG comes through atob whole; the ranking is the game host's, not the Api's.
/// </summary>
public sealed class LiveEndpointContractTests(PostgresFixture fixture)
{
    private const string Grant = "10000000";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Get_token_gives_a_ticket_of_the_callers_login_on_both_spellings_and_an_ended_session_is_status_500()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        // Another player first, signed in twice (the sign-in replaces the sign-up's login): the caller's login and player ids differ,
        // so a ticket issued under the one id taken for the other stands for someone else — and the check below sees it.
        await SignUpAsync(client, "livec5b");
        using var signedIn = await client.PostAsJsonAsync("/id", new { command = "login", username = "livec5b", password = "secret123" }, Ct);
        Assert.Equal(HttpStatusCode.OK, signedIn.StatusCode);

        var (access, refresh) = await SignUpAsync(client, "livec5a");
        var tickets = new LiveAgentTickets(api.Db.App, TimeProvider.System);

        // SPORT_DOMAIN_URL + "?command=get-token": the URL with its slash (as C5Urls.SportDomain gives it) and without.
        var issued = new List<string>();
        foreach (var path in new[] { "/gw/live/sport/?command=get-token", "/gw/live/sport?command=get-token" })
        {
            var (code, body) = await GetAsync(client, path, access);
            Assert.Equal(HttpStatusCode.OK, code);
            using var reply = JsonDocument.Parse(body);
            Assert.Equal(0, reply.RootElement.GetProperty("status").GetInt32());
            var ticket = reply.RootElement.GetProperty("data").GetProperty("token").GetString()!;
            Assert.Equal(43, ticket.Length);
            // The ticket stands for the caller — not for the other player signed up beside it.
            var session = await tickets.ResolveAsync(ticket, Ct);
            Assert.Equal("livec5a", session!.Username);
            Assert.NotEqual(session.PlayerId, session.LoginId);
            issued.Add(ticket);
        }

        Assert.NotEqual(issued[0], issued[1]);
        // Another command of the same URL: nothing is issued.
        Assert.Equal(1, await StatusOfAsync(client, "/gw/live/sport/?command=get-agent", access));
        Assert.Equal(2, await api.Db.ScalarAsync<long>("SELECT count(*) FROM game.live_agent_ticket"));
        // No token, or one that is none: status 500, the page's cue to refresh its access token — still HTTP 200.
        Assert.Equal(500, await StatusOfAsync(client, "/gw/live/sport/?command=get-token", null));
        Assert.Equal(500, await StatusOfAsync(client, "/gw/live/sport/?command=get-token", "not-a-token"));

        // Signed out: the access token reads as an ended session, and the tickets of that login stand for nobody.
        using (var logout = new HttpRequestMessage(HttpMethod.Post, "/id") { Content = JsonContent.Create(new { command = "logout", refreshToken = refresh }) })
        {
            logout.Headers.TryAddWithoutValidation("Authorization", access);
            using var signedOut = await client.SendAsync(logout, Ct);
            Assert.Equal(HttpStatusCode.OK, signedOut.StatusCode);
        }

        Assert.Equal(500, await StatusOfAsync(client, "/gw/live/sport/?command=get-token", access));
        Assert.Null(await tickets.ResolveAsync(issued[0], Ct));
        Assert.Null(await tickets.ResolveAsync(issued[1], Ct));
        Assert.Equal(2, await api.Db.ScalarAsync<long>("SELECT count(*) FROM game.live_agent_ticket"));
    }

    [Fact]
    public async Task Refresh_money_is_the_callers_main_balance_and_an_ended_session_is_status_500()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var (access, _) = await SignUpAsync(client, "livec5c");
        var (other, _) = await SignUpAsync(client, "livec5d");
        // The other player's main account moved — a deposit into the safe, through the ledger — the caller's not: each answer is the
        // caller's own.
        Assert.Equal(0, await StatusOfAsync(client, "/gw/paygate/?command=cattienvaoket&money=1000000", other));

        var (code, body) = await GetAsync(client, "/api100/gameapi/public/user/refresh-money", access);

        Assert.Equal(HttpStatusCode.OK, code);
        Assert.Equal($$$"""{"status":0,"data":{"balance":{{{Grant}}}}}""", body);
        Assert.Equal(
            await api.Db.ScalarAsync<long>("SELECT a.balance FROM ledger.account AS a JOIN identity.player AS p ON p.id = a.owner_id WHERE a.kind = 1 AND p.username = 'livec5c'"),
            long.Parse(Grant, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("""{"status":0,"data":{"balance":9000000}}""", (await GetAsync(client, "/api100/gameapi/public/user/refresh-money", other)).Body);
        Assert.Equal(500, await StatusOfAsync(client, "/api100/gameapi/public/user/refresh-money", null));
    }

    /// <summary>The win ranking is the game host's (C5Ranking, live-core-7): Caddy routes its path there, and the Api does not answer it.</summary>
    [Fact]
    public async Task The_ranking_is_not_the_apis()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);

        var (code, _) = await GetAsync(api.CreateClient(), "/api100/gameapi/public/ranking?gameId=320", null);

        Assert.Equal(HttpStatusCode.NotFound, code);
    }

    /// <summary>
    /// A bundle's CONFIG as a page reads it: atob, every byte one character, then JSON.parse (C5SBL_BaseHttpNetwork.ts:36) — a value
    /// in Vietnamese comes through whole, the core's URLs are on the host's origin; a bundle no lane gave answers 404 with nothing.
    /// </summary>
    [Fact]
    public async Task A_bundles_config_comes_through_atob_whole_and_a_bundle_nobody_gave_is_404_with_nothing()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.WithWebHostBuilder(web => web.ConfigureTestServices(services => services.AddSingleton<IC5BundleCatalog>(new OneBundle()))).CreateClient();

        var (code, body) = await GetAsync(client, "/gw/live/c5/config/c5-test-livestream?t=1731400000000", null);

        Assert.Equal(HttpStatusCode.OK, code);
        var bytes = Convert.FromBase64String(body);
        Assert.All(bytes, b => Assert.True(b < 0x80, "every byte of the CONFIG is ASCII"));
        // What atob gives: a character per byte.
        using var config = JsonDocument.Parse(Encoding.Latin1.GetString(bytes));
        var keys = config.RootElement;
        Assert.Equal("wss://lab.example/ws/c5-live", keys.GetProperty("c5_test_ws_url").GetString());
        Assert.Equal("wss://lab.example/ws/c5-chat", keys.GetProperty("c5_test_chat_ws_url").GetString());
        Assert.Equal("https://lab.example/", keys.GetProperty("api_domain").GetString());
        Assert.Equal("https://lab.example/gw/live/sport/", keys.GetProperty("sport_domain").GetString());
        Assert.Equal("https://lab.example/gw/live/c5/stream-token", keys.GetProperty("c5_test_stream_token_api_url").GetString());
        Assert.Equal("Xóc Đĩa trực tiếp", keys.GetProperty("table_name").GetString());

        var (missing, nothing) = await GetAsync(client, "/gw/live/c5/config/c5-sicbo-livestream?t=1", null);
        Assert.Equal((HttpStatusCode.NotFound, ""), (missing, nothing));
        // Names are exact, as on Linux: another spelling is another bundle.
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(client, "/gw/live/c5/config/C5-Test-Livestream", null)).Code);
    }

    [Fact]
    public void The_core_urls_are_on_the_origin_and_a_config_that_atob_would_garble_stops_the_host()
    {
        var urls = LiveEndpoints.UrlsOn(Platform.Infrastructure.Hosting.PublicOrigin.Parse("https://lab.example"));

        Assert.Equal(
            new C5Urls(
                "https://lab.example/", "https://lab.example/gw/live/sport/", "https://lab.example/api100/gameapi/public/user/refresh-money",
                "https://lab.example/api100/gameapi/public/ranking?gameId=", "wss://lab.example/ws/c5-live", "wss://lab.example/ws/c5-chat",
                "https://lab.example/gw/live/c5/stream-token"),
            urls);
        // Two bundles of one name: the host does not start.
        Assert.Throws<ArgumentException>(() => LiveEndpoints.ConfigsOf(new Twice(), urls));
    }

    private static async Task<(string Access, string Refresh)> SignUpAsync(HttpClient client, string username)
    {
        using var response = await client.PostAsJsonAsync("/id", new { command = "register", username, password = "secret123", displayName = username + "x" }, Ct);
        using var reply = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var data = reply.RootElement.GetProperty("data");
        return (data.GetProperty("accessToken").GetString()!, data.GetProperty("refreshToken").GetString()!);
    }

    private static async Task<(HttpStatusCode Code, string Body)> GetAsync(HttpClient client, string path, string? accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (accessToken is not null)
        {
            // Raw, no "Bearer": C5BCLHttpNetworkHandler.ts:75, C5SBL_BaseHttpNetwork.ts:77.
            request.Headers.TryAddWithoutValidation("Authorization", accessToken);
        }

        using var response = await client.SendAsync(request, Ct);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    private static async Task<int> StatusOfAsync(HttpClient client, string path, string? accessToken)
    {
        var (code, body) = await GetAsync(client, path, accessToken);
        Assert.Equal(HttpStatusCode.OK, code);
        using var reply = JsonDocument.Parse(body);
        return reply.RootElement.GetProperty("status").GetInt32();
    }

    private sealed class OneBundle : IC5BundleCatalog
    {
        public IReadOnlyCollection<C5BundleConfig> All { get; } =
        [
            new("c5-test-livestream", urls => new JsonObject
            {
                ["c5_test_ws_url"] = urls.GameSocket,
                ["c5_test_chat_ws_url"] = urls.ChatSocket,
                ["api_domain"] = urls.ApiDomain,
                ["sport_domain"] = urls.SportDomain,
                ["c5_test_stream_token_api_url"] = urls.StreamToken,
                ["table_name"] = "Xóc Đĩa trực tiếp",
            }),
        ];
    }

    private sealed class Twice : IC5BundleCatalog
    {
        public IReadOnlyCollection<C5BundleConfig> All { get; } =
        [
            new("c5-test-livestream", _ => new JsonObject()),
            new("c5-test-livestream", _ => new JsonObject()),
        ];
    }
}
