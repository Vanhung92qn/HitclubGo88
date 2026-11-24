using System.Net;

namespace Platform.Api.Tests.ClientConfig;

/// <summary>
/// Golden contracts of the three calls the client makes before login: the reply body must equal the golden text
/// EXACTLY (key names to the character, key order, no whitespace). A casing change ("livestreamConfigs" →
/// "LivestreamConfigs") is a silent failure in the client, so it must be a red test here.
/// The goldens are written one key per line for review; <see cref="Compact"/> only removes the line breaks and the
/// indentation added for that (no golden value contains a space).
/// </summary>
public sealed class BootRouteGoldenTests
{
    // Field-by-field client citations: backend/src/Platform.Api/ClientConfig/BootWireModels.cs.
    private const string RegdisGolden = """
        {"status":0,"data":{
          "distId":"default",
          "applicationId":"web"}}
        """;

    private const string GetBidGolden = """
        {"status":0,"data":{"config":{
          "gameRulesUrl":"https://lab.example/rules/",
          "liveChatUrl":"",
          "vipLiveChatUrl":"",
          "fanpage":"",
          "topSport":"",
          "sport_domain":"https://lab.example/gw/live/sport/",
          "landing_page_url":"",
          "phishing_domain":[],
          "hotlines":[],
          "cardGameLobby":{
            "jsonWebsocketEndpoint":"wss://lab.example/ws/cardgame-json",
            "binaryWebsocketEndpoint":"wss://lab.example/ws/cardgame"},
          "servers":[],
          "miniGameServer":{
            "websocketEndpoint":"wss://lab.example/ws/minigame-json",
            "binaryWebsocketEndpoint":"wss://lab.example/ws/minigame"},
          "cardGameServer2":{"id":1012,"websocketEndpoint":"wss://lab.example/ws/bc"},
          "shakedisk_ws_url":"wss://lab.example/ws/dual",
          "livestreamConfigs":{
            "enable_popup_phissing":false,
            "enable_popup_idol":false,
            "tx88_livestream_ws_url":"wss://lab.example/ws/tx88-live",
            "tx_livestream_ws_url":"wss://lab.example/ws/tx-live",
            "xd_livestream_ws_url":"wss://lab.example/ws/xd-live"},
          "isShowEventPopup":false,
          "services":{
            "id":"https://lab.example/id",
            "sa":"https://lab.example/gw/sa/",
            "paygate":"https://lab.example/gw/paygate/",
            "mission":"https://lab.example/gw/mission",
            "ca":"https://lab.example/gw/ca/"},
          "use2FA":false,
          "lodeConfigs":{
            "lodeEndpoint":"https://lab.example/lode/",
            "lodesieutocEndpoint":"https://lab.example/lodesieutoc",
            "lodeWsEndpoint":"wss://lab.example/lode/live"},
          "dragon_ball_ws_url":"wss://lab.example/ws/dual",
          "ws_sport_domain":"wss://lab.example/ws/sport",
          "c5_config":{
            "c5_baucualive_ws_url":"wss://lab.example/ws/c5-live",
            "c5_chat_ws_url":"wss://lab.example/ws/c5-chat",
            "c5_stream_token_api_url":"https://lab.example/gw/live/c5/stream-token"},
          "ncc_games":{},
          "sportConfigs":{},
          "telegramBot":""}}}
        """;

    private const string JackpotsGolden = """
        {"code":0,"data":{
          "jackpots":[]}}
        """;

    private const string UnknownCommandGolden = """
        {"status":400,
          "message":"unknown command"}
        """;

    // The exact query strings the client builds (GameConfigManager.ts:244-252, BEConfigLoaderView.ts:281-295).
    public const string RegdisUrl = "/gw/distributor?command=regdis&bundle=com.gamebai.sunclub&appName=sunprod";
    public const string GetBidUrl = "/gw/acs?command=get-bid&distId=default&versionId=20&platformId=4&appId=web";
    public const string JackpotsUrl = "/api100/gameapi/public/jackpot/all";

    [Fact]
    public async Task Regdis_reply_is_exactly_the_golden_text()
    {
        Assert.Equal(Compact(RegdisGolden), await GetBodyAsync(RegdisUrl, HttpStatusCode.OK));
    }

    [Fact]
    public async Task Get_bid_reply_is_exactly_the_golden_text()
    {
        Assert.Equal(Compact(GetBidGolden), await GetBodyAsync(GetBidUrl, HttpStatusCode.OK));
    }

    [Fact]
    public async Task Jackpot_list_reply_is_exactly_the_golden_text()
    {
        Assert.Equal(Compact(JackpotsGolden), await GetBodyAsync(JackpotsUrl, HttpStatusCode.OK));
    }

    [Fact]
    public async Task Unknown_command_reply_is_exactly_the_golden_text()
    {
        Assert.Equal(
            Compact(UnknownCommandGolden),
            await GetBodyAsync("/gw/acs?command=no-such-command", HttpStatusCode.BadRequest));
    }

    /// <summary>The golden helper must not hide differences: it only joins lines, it never rewrites a value.</summary>
    [Fact]
    public void Compact_only_removes_line_breaks_and_indentation()
    {
        Assert.Equal("""{"a":1,"b":"x y"}""", Compact("""
            {"a":1,
              "b":"x y"}
            """));
    }

    internal static string Compact(string golden) =>
        string.Concat(golden.Split('\n').Select(line => line.Trim()));

    private static async Task<string> GetBodyAsync(string url, HttpStatusCode expected)
    {
        await using var factory = ApiHost.Create();
        using var client = factory.CreateClient();
        using var response = await client.GetAsync(new Uri(url, UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(expected, response.StatusCode);
        return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    }
}
