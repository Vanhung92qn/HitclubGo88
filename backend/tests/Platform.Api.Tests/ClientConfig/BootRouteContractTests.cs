using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Platform.Api.Tests.ClientConfig;

/// <summary>
/// The properties of the boot replies that the client depends on, stated as rules rather than as text, so a golden
/// that is "updated" together with a broken value still goes red. Client citations: BootWireModels.cs.
/// </summary>
public sealed class BootRouteContractTests
{
    private static readonly string[] PublicRoutes =
        [BootRouteGoldenTests.RegdisUrl, BootRouteGoldenTests.GetBidUrl, BootRouteGoldenTests.JackpotsUrl];

    /// <summary>BEConfigLoaderView.ts:359-360 dereferences livestreamConfigs with no null check.</summary>
    [Fact]
    public async Task Get_bid_always_carries_livestream_configs_as_an_object()
    {
        using var config = await GetBidConfigAsync();

        Assert.True(config.RootElement.TryGetProperty("livestreamConfigs", out var livestream), "livestreamConfigs is missing");
        Assert.Equal(JsonValueKind.Object, livestream.ValueKind);
    }

    /// <summary>
    /// LoginPopup.ts:421,458-471: every one of these goes through new URL() and gets "?token=" appended at login;
    /// GameConfigManager.ts:50,52,68,78,80 default them to "" and 54,56 to a *.invalid URL — so they must come from
    /// get-bid, absolute, wss, no query.
    /// </summary>
    [Fact]
    public async Task Every_websocket_url_the_login_turns_into_a_url_is_absolute_wss_on_the_origin_without_query()
    {
        using var config = await GetBidConfigAsync();
        var root = config.RootElement;
        string[][] paths =
        [
            ["cardGameLobby", "jsonWebsocketEndpoint"],
            ["cardGameLobby", "binaryWebsocketEndpoint"],
            ["miniGameServer", "websocketEndpoint"],
            ["miniGameServer", "binaryWebsocketEndpoint"],
            ["cardGameServer2", "websocketEndpoint"],
            ["shakedisk_ws_url"],
            ["dragon_ball_ws_url"],
            ["ws_sport_domain"],
            ["livestreamConfigs", "tx88_livestream_ws_url"],
            // LoginPopup.ts:464-465: the live pages' sockets get their token as the others do (docs/THIET-KE-LIVE.md §6.1).
            ["livestreamConfigs", "tx_livestream_ws_url"],
            ["livestreamConfigs", "xd_livestream_ws_url"],
        ];

        foreach (var path in paths)
        {
            var value = path.Aggregate(root, (element, key) => element.GetProperty(key)).GetString();
            var where = string.Join('.', path);

            Assert.True(Uri.TryCreate(value, UriKind.Absolute, out var uri), $"{where} = '{value}' is not absolute");
            Assert.Equal("wss", uri.Scheme);
            Assert.Equal("lab.example", uri.Authority);
            Assert.StartsWith("/ws/", uri.AbsolutePath, StringComparison.Ordinal);
            Assert.True(uri.Query.Length == 0 && uri.Fragment.Length == 0, $"{where} = '{value}' carries a query or fragment");
        }
    }

    /// <summary>BEConfigLoaderView.ts:394-401: service bases are absolute https URLs on our origin.</summary>
    [Fact]
    public async Task Every_service_base_is_an_absolute_https_url_on_the_origin()
    {
        using var config = await GetBidConfigAsync();
        var services = config.RootElement.GetProperty("services");

        string[] expected = ["id", "sa", "paygate", "mission", "ca"];
        Assert.Equal(expected, services.EnumerateObject().Select(p => p.Name));
        foreach (var service in services.EnumerateObject())
        {
            Assert.StartsWith(ApiHost.Origin + "/", service.Value.GetString(), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// BEConfigLoaderView.ts:406-410 (docs/HOP-DONG-LO-DE.md §1.2): the 302 client appends "user" and "live-schedule" to its
    /// base with no "/" (lode CallApi.ts:28, 229), so its base ends with one; the 303 client starts every path with "/"
    /// (LDSTCallApi.ts:26-193), so its base has none; the live socket is wss. All on our origin.
    /// </summary>
    [Fact]
    public async Task The_lo_de_bases_end_as_each_client_joins_its_paths()
    {
        using var config = await GetBidConfigAsync();
        var lode = config.RootElement.GetProperty("lodeConfigs");

        Assert.Equal(["lodeEndpoint", "lodesieutocEndpoint", "lodeWsEndpoint"], lode.EnumerateObject().Select(p => p.Name));
        var classic = lode.GetProperty("lodeEndpoint").GetString()!;
        var quick = lode.GetProperty("lodesieutocEndpoint").GetString()!;
        Assert.StartsWith(ApiHost.Origin + "/", classic, StringComparison.Ordinal);
        Assert.EndsWith("/", classic, StringComparison.Ordinal);
        Assert.StartsWith(ApiHost.Origin + "/", quick, StringComparison.Ordinal);
        Assert.False(quick.EndsWith('/'), $"lodesieutocEndpoint = '{quick}' ends with '/': every path the client appends starts with one");
        Assert.True(Uri.TryCreate(lode.GetProperty("lodeWsEndpoint").GetString(), UriKind.Absolute, out var live));
        Assert.Equal("wss", live.Scheme);
        Assert.Equal("lab.example", live.Authority);
    }

    /// <summary>
    /// BEConfigLoaderView.ts:376-377 turns an ABSENT isShowEventPopup into true; :372-375 the two livestream popups.
    /// </summary>
    [Fact]
    public async Task Boot_popups_are_switched_off_explicitly()
    {
        using var config = await GetBidConfigAsync();
        var root = config.RootElement;

        Assert.Equal(JsonValueKind.False, root.GetProperty("isShowEventPopup").ValueKind);
        Assert.Equal(JsonValueKind.False, root.GetProperty("livestreamConfigs").GetProperty("enable_popup_phissing").ValueKind);
        Assert.Equal(JsonValueKind.False, root.GetProperty("livestreamConfigs").GetProperty("enable_popup_idol").ValueKind);
    }

    /// <summary>BEConfigLoaderView.ts:336-339,351 (servers.push), :322-326 (arrays by default in GameConfigManager.ts:90-92).</summary>
    [Fact]
    public async Task List_fields_are_arrays()
    {
        using var config = await GetBidConfigAsync();

        foreach (var key in new[] { "servers", "hotlines", "phishing_domain" })
        {
            Assert.Equal(JsonValueKind.Array, config.RootElement.GetProperty(key).ValueKind);
        }
    }

    /// <summary>BEConfigLoaderView.ts:290-295: distId and applicationId are pasted unencoded into the get-bid URL.</summary>
    [Fact]
    public async Task Regdis_ids_are_plain_alphanumerics()
    {
        using var reply = JsonDocument.Parse(await GetAsync(BootRouteGoldenTests.RegdisUrl, HttpStatusCode.OK));
        var data = reply.RootElement.GetProperty("data");

        foreach (var key in new[] { "distId", "applicationId" })
        {
            var value = data.GetProperty(key).GetString();
            Assert.False(string.IsNullOrEmpty(value), $"{key} is empty");
            Assert.True(value.All(char.IsAsciiLetterOrDigit), $"{key} = '{value}' is not plain [A-Za-z0-9]");
        }
    }

    /// <summary>BEConfigLoaderView.ts:464-467,486: envelope key "code" (not "status"), jackpots iterated as an array.</summary>
    [Fact]
    public async Task Jackpot_list_uses_the_code_envelope_and_an_array()
    {
        using var reply = JsonDocument.Parse(await GetAsync(BootRouteGoldenTests.JackpotsUrl, HttpStatusCode.OK));
        var root = reply.RootElement;

        Assert.Equal(0, root.GetProperty("code").GetInt32());
        Assert.False(root.TryGetProperty("status", out _), "the jackpot envelope must not use 'status'");
        Assert.Equal(JsonValueKind.Array, root.GetProperty("data").GetProperty("jackpots").ValueKind);
    }

    /// <summary>
    /// GameHTTPNetwork.ts:145 sends an EMPTY Authorization header before login; a call that sets none may carry the
    /// lab gate's Basic credentials from the browser cache. None of these may change the anonymous answer.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("an-opaque-access-token")]
    [InlineData("Basic bGFiOnNlY3JldA==")]
    [InlineData("Bearer not-a-jwt")]
    public async Task Public_routes_answer_the_same_whatever_the_authorization_header(string? authorization)
    {
        foreach (var url in PublicRoutes)
        {
            var anonymous = await GetAsync(url, HttpStatusCode.OK);
            var withHeader = await GetAsync(url, HttpStatusCode.OK, authorization);

            Assert.Equal(anonymous, withHeader);
        }
    }

    /// <summary>A body status of 500 starts a refresh-token loop, 503 a maintenance popup (GameHTTPNetwork.ts:116-124).</summary>
    [Theory]
    [InlineData("/gw/distributor")]
    [InlineData("/gw/distributor?command=get-bid")]
    [InlineData("/gw/distributor?command=REGDIS")]
    [InlineData("/gw/distributor?command=regdis&command=regdis")]
    [InlineData("/gw/acs")]
    [InlineData("/gw/acs?command=regdis")]
    [InlineData("/gw/acs?command=Get-Bid")]
    public async Task Unknown_or_missing_commands_get_400_and_never_a_500_or_503_body(string url)
    {
        using var reply = JsonDocument.Parse(await GetAsync(url, HttpStatusCode.BadRequest));

        var status = reply.RootElement.GetProperty("status").GetInt32();
        Assert.NotEqual(500, status);
        Assert.NotEqual(503, status);
    }

    [Theory]
    [InlineData(BootRouteGoldenTests.RegdisUrl)]
    [InlineData(BootRouteGoldenTests.GetBidUrl)]
    [InlineData(BootRouteGoldenTests.JackpotsUrl)]
    [InlineData("/gw/acs?command=unknown")]
    public async Task Replies_are_json_and_never_stored(string url)
    {
        await using var factory = ApiHost.Create();
        using var client = factory.CreateClient();
        using var response = await client.GetAsync(new Uri(url, UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType?.CharSet);
    }

    private static async Task<JsonDocument> GetBidConfigAsync()
    {
        using var reply = JsonDocument.Parse(await GetAsync(BootRouteGoldenTests.GetBidUrl, HttpStatusCode.OK));
        Assert.Equal(0, reply.RootElement.GetProperty("status").GetInt32());
        return JsonDocument.Parse(reply.RootElement.GetProperty("data").GetProperty("config").GetRawText());
    }

    private static async Task<string> GetAsync(string url, HttpStatusCode expected, string? authorization = null)
    {
        await using var factory = ApiHost.Create();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(url, UriKind.Relative));
        if (authorization is not null)
        {
            // Without validation: an empty value is what the browser sends before login.
            Assert.True(request.Headers.TryAddWithoutValidation(nameof(HttpRequestHeaders.Authorization), authorization));
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(expected, response.StatusCode);
        return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    }
}
