using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Platform.Api.Dialects.SimmsJson;
using Platform.Core.Identity;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Lobby;

namespace Platform.Api.Tests.Dialects;

/// <summary>
/// The generation-B REST as a host serves it, without a database (step 2.1; docs/cong/go88/HOP-DONG-DANG-NHAP.md §1.5, §2.7): the profile
/// against the temporary one the portal's door served, key by key; the routes of a generation-B API, exactly; none of them on Sunwin's;
/// and what a failure the server cannot answer looks like. The flows themselves run on PostgreSQL (Platform.Identity.Tests' GenBRestTests).
/// </summary>
public sealed class GenerationBRestTests
{
    /// <summary>
    /// The door's temporary profile, verbatim from deploy/portal/Caddyfile at commit c168b0b9 (its <c>respond &lt;&lt;JSON</c> block), with
    /// <c>{$PLATFORM_SITE_HOST}</c> standing for the portal's host. Kept here: step 2.1's door no longer serves it.
    /// </summary>
    private const string TemporaryProfile = """
        {
         "user": {
          "login_url": "https://{$PLATFORM_SITE_HOST}/api/user/login",
          "verify_token_url": "https://{$PLATFORM_SITE_HOST}/api/user/verify",
          "logout_url": "https://{$PLATFORM_SITE_HOST}/api/user/logout",
          "auth_url": "https://{$PLATFORM_SITE_HOST}/api/user/auth"
         },
         "server_vg": {
          "card_game": {"uri": "wss://{$PLATFORM_SITE_HOST}/ws/card", "isSubProtocol": false, "isNeedVerifyTokenFirst": false, "isSkipVerifyWhenLogin": false},
          "mini_game": {"uri": "wss://{$PLATFORM_SITE_HOST}/ws/mini", "isSubProtocol": false}
         },
         "pay": {"urls": {"postSafeLoad": "https://{$PLATFORM_SITE_HOST}/api/pay/safe-load"}},
         "isEnableRecaptcha": 0,
         "popupFAQRemoteConfig": {},
         "profileSource": "portal-door-temporary"
        }
        """;

    /// <summary>
    /// The generation-B client's routes (method and path): step 2.1's — profile, captcha, login, sign-up, session check, logout, safe — and
    /// Pha 3's bet history (C7a), jackpot history and ranking (C7b), Tài Xỉu's ranking (C7c); the FAQ's images (TX MD5 M6) and the lobby's
    /// banners and remote tile icon (the real-like lobby); the C5 tables' video page and the two Live tables' TV; the profile popup's update-info and the security tab's authenticator (chat 03 of
    /// the fourth round); the phone popup's two commands (package 3b); and the bet history's own window, read and written at one URL
    /// (ticket 06 item 5).
    /// </summary>
    private static readonly string[] GenerationBRoutes =
    [
        "GET /8go88", "GET /8go88demo", "GET /ahit", "GET /ahitdemo",
        "POST /api/user/auth", "POST /api/user/login", "POST /api/user/register", "GET /api/user/verify", "POST /api/user/logout",
        "POST /api/user/update-info",
        "GET /api/user/totp", "POST /api/user/totp/register", "POST /api/user/totp/unbind", "POST /api/user/otp/setting",
        "POST /api/pay/safe-load", "POST /api/pay/safe-transfer", "POST /api/pay/verify-device-withdraw",
        "POST /api/pay/phone/send-otp", "POST /api/pay/phone/verify-otp",
        "GET /api/history/bets", "GET /api/history/settings", "POST /api/history/settings",
        "GET /api/history/jackpots", "POST /api/history/top",
        "GET /api/history/ranking/top/{gid}/{period}/win", "GET /api/history/ranking/top-jp/{gid}/{period}", "GET /faq/{name}",
        "GET /banner/{name}", "GET /live/c5/{name}", "GET /live/tv/{name}",
        "POST /api/inbox/user", "POST /api/inbox/system", "POST /api/inbox/read", "POST /api/inbox/delete", "POST /api/inbox/count",
        "POST /api/quest/list", "POST /api/quest/count", "POST /api/quest/reward", "GET /loyalty/ext/v1/profile",
        "GET /api/live-casino/list",
    ];

    /// <summary>An ampersand as System.Text.Json writes it by default: escaped, six characters.</summary>
    private const string EscapedAmpersand = @"\u0026";

    /// <summary>
    /// What every wire has: health, and the C5 tables' video ticket (LiveEndpoints.StreamTokenPath), which each wire's video page asks. The
    /// live relay's source door is the Sunwin repository's: this line only receives.
    /// </summary>
    private static readonly string[] EveryWireRoutes = ["* /health/live", "* /health/ready", "GET /health/version", "POST /gw/live/c5/stream-token"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, string> PortalsAndProfiles => new()
    {
        { "hitclub", "/ahit" }, { "hitclub", "/ahitdemo" }, { "hitclub", "/8go88" }, { "hitclub", "/8go88demo" },
        { "go88", "/8go88" }, { "go88", "/8go88demo" }, { "go88", "/ahit" }, { "go88", "/ahitdemo" },
    };

    /// <summary>
    /// The line under the number box says which way a code comes right now (V824): the players' Telegram bot when it is open here, and the
    /// sandbox's inbox when it is not. Both profiles are built the way the host's own cache builds them (SimmsJsonProfiles).
    /// </summary>
    [Fact]
    public void The_activation_popups_own_line_says_which_way_a_code_comes()
    {
        var origin = PublicOrigin.Parse(ApiHost.Origin);
        foreach (var path in SimmsJsonProfile.Paths)
        {
            string Line(bool byBot) => (string)JsonNode.Parse(
                SimmsJsonProfile.Build(origin, path, LobbyLook.Default, [], [], [], phoneByBot: byBot))!
                ["activePhoneNumberData"]!["textKichHoatPopup"]!;

            Assert.Equal("Mã xác thực sẽ gửi vào Hộp thư của bạn", Line(false));
            Assert.Equal("Mã xác thực sẽ gửi qua bot Telegram", Line(true));
        }
    }

    [Theory]
    [MemberData(nameof(PortalsAndProfiles))]
    public async Task The_profile_differs_from_the_doors_temporary_one_in_exactly_twenty_five_keys(string portal, string path)
    {
        await using var api = ApiHost.Create(portal: portal);
        using var client = api.CreateClient();

        using var response = await client.GetAsync(new Uri($"{path}?key=1765600000000", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType?.ToString());
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        var bytes = await response.Content.ReadAsByteArrayAsync(Ct);
        Assert.False(bytes is [0xEF, 0xBB, 0xBF, ..], "The profile starts with a BOM.");
        var served = Leaves(JsonNode.Parse(bytes)!);
        var temporary = Leaves(JsonNode.Parse(TemporaryProfile.Replace("{$PLATFORM_SITE_HOST}", "lab.example", StringComparison.Ordinal))!);

        // c5Config, the eight C5 tables, is the twelfth (the C5 tables' C7a): its entries are their own test's
        // (The_profile_gives_the_eight_c5_bundles_every_field_their_config_reads_on_the_portals_origin), here only its eight tables.
        Assert.Equal(8, served.Keys.Where(key => key.StartsWith("c5Config.", StringComparison.Ordinal)).Select(key => key.Split('.')[1]).Distinct().Count());
        // configLobby, absent from the door's, is each client's lobby since the C5 tables' C7b — the real site's since the real-like lobby: its
        // tiles, order and jackpot table are their own test's (GenerationBLobbyTests), here only that the configName chose it, never the
        // portal — each its 76 real tiles and 6 tables added (none left out since patch X1; Hitclub's 4 before its release of package X drew
        // the default tile). bannerInfo likewise
        // (GenerationBBannerTests): here only its four banners.
        var lobby = JsonNode.Parse(bytes)!["configLobby"]!.AsObject();
        var go88 = path.StartsWith("/8go88", StringComparison.Ordinal);
        Assert.Equal(
            go88 ? ["configJackpotsNode", "lobbyInfo", "sortLobby"] : ["configJackpotsNode", "lobbyInfo", "mucCuocJackpots", "sortLobby"],
            lobby.Select(field => field.Key));
        Assert.Equal(76 + 6, lobby["lobbyInfo"]!.AsArray().Count);
        Assert.Equal(4, JsonNode.Parse(bytes)!["bannerInfo"]!["configBanner"]!.AsArray().Count);
        // jackpotConfig is the clients' own table of the tiles' jackpot labels (T588/JackpotConfigManager.ts:6-163: 35 games, 29 labels), Bát
        // Môn's, Hắc Hồng's, Tam Hoa's, Cò Quay Nga's, Thỏ Ngố's and Sư Tử Hộ Vệ's: whole, since the client lays each of its two objects over
        // its default (:171-175); its sorts are left to the client. Tam Hoa's 89 is not in the clients' gameIdMapping, the three others'
        // are. Thỏ Ngố's tile, and Sư Tử Hộ Vệ's, have a label from here alone: the clients' 29 name SOCCER_BEAST (9710) but no key for
        // either of them, so without these entries their tiles would show their default.
        var labels = JsonNode.Parse(bytes)!["jackpotConfig"]!.AsObject();
        Assert.Equal(["gameIdMapping", "jackpots"], labels.Select(field => field.Key));
        Assert.Equal(35 + 2, labels["gameIdMapping"]!.AsObject().Count);
        Assert.Equal(29 + 6, labels["jackpots"]!.AsObject().Count);
        Assert.Equal(99, (int)labels["gameIdMapping"]!["vgmn_99"]!);
        Assert.Equal("""{"jackpotKeys":[],"indexKey":"0"}""", labels["jackpots"]!["vgmn_99"]!.ToJsonString());
        Assert.Equal(88, (int)labels["gameIdMapping"]!["vgmn_88"]!);
        Assert.Equal("""{"jackpotKeys":[],"indexKey":"0"}""", labels["jackpots"]!["vgmn_88"]!.ToJsonString());
        Assert.Equal(89, (int)labels["gameIdMapping"]!["vgmn_89"]!);
        Assert.Equal("""{"jackpotKeys":[],"indexKey":"0"}""", labels["jackpots"]!["vgmn_89"]!.ToJsonString());
        Assert.Equal(98, (int)labels["gameIdMapping"]!["vgmn_98"]!);
        Assert.Equal("""{"jackpotKeys":[],"indexKey":"0"}""", labels["jackpots"]!["vgmn_98"]!.ToJsonString());
        Assert.Equal((100, "2"), ((int)labels["gameIdMapping"]!["vgmn_100"]!, (string)labels["jackpots"]!["vgmn_100"]!["indexKey"]!));
        Assert.Contains("kts_9998", labels["jackpots"]!.AsObject().Select(entry => entry.Key));
        var differences = served.Keys.Union(temporary.Keys)
            .Where(key => !key.StartsWith("c5Config.", StringComparison.Ordinal) && !key.StartsWith("configLobby.", StringComparison.Ordinal))
            .Where(key => !key.StartsWith("bannerInfo.", StringComparison.Ordinal) && !key.StartsWith("jackpotConfig.", StringComparison.Ordinal))
            .Where(key => key != "popupFAQRemoteConfig" && !key.StartsWith("popupFAQRemoteConfig.", StringComparison.Ordinal))
            .Where(key => !served.TryGetValue(key, out var now) || !temporary.TryGetValue(key, out var then) || now != then)
            .Select(key => $"{key}: {temporary.GetValueOrDefault(key, "(absent)")} -> {served.GetValueOrDefault(key, "(absent)")}")
            .Order(StringComparer.Ordinal);

        // The twenty others: cfWeb's four switches are one of them. bet_history_url since Pha 3 (C7a); jackpot_history_url and dua_top_tx since C7b;
        // rankingConfig, its urlRanking alone, since C7c; configLivestream's four, the Live socket, since Live L4a; voltaConfig's two, Volta's
        // live link and match socket, since Volta V6 (each URL the page writes from them: DeployConsistencyTests); lodeConfig's three, the
        // REST roots of Lô Đề 302 and of Siêu Tốc MD5 and its socket (its token written after it), and listCSKHLoDe, the operator's name in
        // both their chats, since those lanes (their routes: DeployConsistencyTests); urlKeno
        // and kenoSocket, Keno 2415's REST root and socket, since its K5. themeConfig, gameremove and gameStatusConfig's four lists, as the
        // real sites send them, since the real-like lobby (SimmsJsonProfile says what the client does with each); and comingsoon, "logdevice"
        // alone, the client's own switch that keeps its device log from GETting "?fg=…" on the portal's origin (SimmsJsonProfile, both clients).
        // popupFAQRemoteConfig is SimmsJsonFaq's, below: the door sent an empty object (C7b); since the clients with FAQ-1 it points the
        // help buttons at the FAQ's images. What it sends: GenerationBFaqTests.
        // warningPhishing.active false since the owner hid the phishing warning (17/12): no popup at the lobby's start, no button.
        // inbox's five calls since ticket C (C1): each on the portal's origin, served by SimmsJsonRest.Inbox (GenBInboxTests). quest's three
        // and popupEventConfig's lsEvents since C3a: no quest and no event here (no database), served by SimmsJsonRest.Quest (GenBQuestTests);
        // with the admin's news in it, and images_url, the folder its pictures are loaded from, since ticket 01 item 5 (V834) —
        // GenerationBBannerTests.
        // app_info's brandCode, one of the clients' G0 group, since the owner's Bát Môn popups (26/12): without it each threw.
        // broadCastConfig since the lobby's ticker (ticket 01): the announcements bar's lines at page load, none here (no database), and
        // isSequence false with none — what it sends with lines: GenerationBLobbyTests.
        // numbergame's two, Number Game 609's REST root and socket, since its lane (ticket 21; docs/cong/go88/HOP-DONG-NUMBER-GAME.md).
        // activePhoneNumberData and pay.urls' two postSendOtp / postVerifyOtp since package 3b: the phone popup's settings and its two
        // commands (SimmsJsonRest.Phone.cs) — the popup opens on the "type a number" tab, and textKichHoatPopup says which way a code
        // comes: here the inbox, because this host has no bot (package 4; the line with one: the fact below).
        // deleteLSCConfig.url since ticket 06 item 5: the one URL the client asks its own bet history's window at (its ten windows and their
        // words stay the client's own), served by SimmsJsonRest.HistorySetting (GenBBetHistoryTests.Window).
        // nativeMapping, empty, since the owner's console line of 27/12: without it each client writes an error at its login screen.
        // listMaintenance since 28/12: the tiles with no game of ours behind them (GenerationBLobbyTests holds it to the tabs).
        Assert.Equal(
            [
                "activePhoneNumberData.isActiveSms: (absent) -> false",
                "activePhoneNumberData.isActiveWithOTP: (absent) -> true",
                "activePhoneNumberData.needShowPopupActiveWithSwitchboard: (absent) -> false",
                "activePhoneNumberData.textKichHoat: (absent) -> \"K\\u00EDch ho\\u1EA1t S\\u0110T\"",
                "activePhoneNumberData.textKichHoatPopup: (absent) -> "
                    + "\"M\\u00E3 x\\u00E1c th\\u1EF1c s\\u1EBD g\\u1EEDi v\\u00E0o H\\u1ED9p th\\u01B0 c\\u1EE7a b\\u1EA1n\"",
                "app_info.brandCode: (absent) -> \"bc114102\"",
                "bet_history_url: (absent) -> \"https://lab.example/api/history/bets\"",
                "broadCastConfig.config.isSequence: (absent) -> false",
                "broadCastConfig.listBroadCast: (absent) -> []",
                "cfWeb.isEnabled: (absent) -> false",
                "cfWeb.isEnabledForLogin: (absent) -> false",
                "cfWeb.isEnabledForRegister: (absent) -> false",
                "cfWeb.isEnabledForVerifyToken: (absent) -> false",
                "comingsoon: (absent) -> \"logdevice\"",
                "configLivestream.isSubProtocol: (absent) -> true",
                "configLivestream.livestreamGames.vgmn_109.siteKey: (absent) -> \"\"",
                "configLivestream.livestreamGames.vgmn_109.urlApiAuthLive: (absent) -> \"\"",
                "configLivestream.livestreamGames.vgmn_109.urlHtml: (absent) -> \"/live/tv/tv.html?game=2306\"",
                "configLivestream.livestreamGames.vgmn_110.siteKey: (absent) -> \"\"",
                "configLivestream.livestreamGames.vgmn_110.urlApiAuthLive: (absent) -> \"\"",
                "configLivestream.livestreamGames.vgmn_110.urlHtml: (absent) -> \"/live/tv/tv.html?game=2305\"",
                "configLivestream.urlCustomLiveGames: (absent) -> []",
                "configLivestream.urlSocketLiveGames: (absent) -> \"wss://lab.example/ws/live\"",
                "configLivestream.zoneNameLiveGames: (absent) -> \"MiniGame2\"",
                "deleteLSCConfig.url: (absent) -> \"https://lab.example/api/history/settings\"",
                "dua_top_tx: (absent) -> \"https://lab.example/api/history/top\"",
                "eAuthenticator.androidURL: (absent) -> \"https://play.google.com/store/apps/details?id=com.google.android.apps.authenticator2\"",
                "eAuthenticator.info: (absent) -> \"https://lab.example/api/user/totp\"",
                "eAuthenticator.iosURL: (absent) -> \"https://apps.apple.com/app/google-authenticator/id388497605\"",
                "eAuthenticator.register: (absent) -> \"https://lab.example/api/user/totp/register\"",
                "eAuthenticator.unbind: (absent) -> \"https://lab.example/api/user/totp/unbind\"",
                "eAuthenticator.webURL: (absent) -> \"https://support.google.com/accounts/answer/1066447\"",
                "gameStatusConfig.lsBaoTri: (absent) -> {}",
                "gameStatusConfig.lsCommingSoon.vgmn_890: (absent) -> 1",
                "gameStatusConfig.lsHot: (absent) -> {}",
                "gameStatusConfig.lsNew: (absent) -> {}",
                "gameremove: (absent) -> \"kts_9982,kts_9996,kts_9967,vgmn_113,vgmn_112,vgmn_111,vgmn_888,vgmn_889,lcvv_10011_evo,lcvv_10011_vivo,gps_football\"",
                "images_url: (absent) -> \"https://lab.example/banner/\"",
                "inbox.count: (absent) -> \"https://lab.example/api/inbox/count\"",
                "inbox.delete: (absent) -> \"https://lab.example/api/inbox/delete\"",
                "inbox.list: (absent) -> \"https://lab.example/api/inbox/user\"",
                "inbox.read: (absent) -> \"https://lab.example/api/inbox/read\"",
                "inbox.system: (absent) -> \"https://lab.example/api/inbox/system\"",
                "jackpot_history_url: (absent) -> \"https://lab.example/api/history/jackpots\"",
                "kenoSocket: (absent) -> \"wss://lab.example/ws/keno\"",
                "listCSKHLoDe: (absent) -> \"CSKH\"",
                "listMaintenance: (absent) -> \"sb_cockfight,sbt_1004,sbt_1000,bop_1,gp-slot-aztec\"",
                "lodeConfig.urlLode: (absent) -> \"https://lab.example/lode\"",
                "lodeConfig.urlLodeSTMd5: (absent) -> \"https://lab.example/lodestmd5\"",
                "lodeConfig.urlSocketLodeSTMd5: (absent) -> \"wss://lab.example/ws/lodestmd5?token=\"",
                "nativeMapping: (absent) -> {}",
                "numbergame.api: (absent) -> \"https://lab.example/numbergame/\"",
                "numbergame.socket: (absent) -> \"wss://lab.example/ws/numbergame\"",
                "otp.register: (absent) -> \"https://lab.example/api/user/totp/register\"",
                "otp.setting: (absent) -> \"https://lab.example/api/user/otp/setting\"",
                "otp.unbind: (absent) -> \"https://lab.example/api/user/totp/unbind\"",
                "pay.urls.postSafeTransfer: (absent) -> \"https://lab.example/api/pay/safe-transfer\"",
                "pay.urls.postSendOtp: (absent) -> \"https://lab.example/api/pay/phone/send-otp\"",
                "pay.urls.postVerifyDeviceWithdraw: (absent) -> \"https://lab.example/api/pay/verify-device-withdraw\"",
                "pay.urls.postVerifyOtp: (absent) -> \"https://lab.example/api/pay/phone/verify-otp\"",
                "popupEventConfig.lsEvents: (absent) -> []",
                "profileSource: \"portal-door-temporary\" -> (absent)",
                "quest.count: (absent) -> \"https://lab.example/api/quest/count\"",
                "quest.list: (absent) -> \"https://lab.example/api/quest/list\"",
                "quest.reward: (absent) -> \"https://lab.example/api/quest/reward\"",
                "rankingConfig.urlRanking: (absent) -> \"https://lab.example/api/history/ranking/\"",
                "server_vg.card_game.isSubProtocol: false -> true",
                "server_vg.live_casino.list: (absent) -> \"https://lab.example/api/live-casino/list\"",
                "server_vg.mini_game.isSubProtocol: false -> true",
                "themeConfig.themeType: (absent) -> 3",
                "urlKeno: (absent) -> \"https://lab.example/keno/\"",
                "user.auth_changepw_url2: (absent) -> \"https://lab.example/api/user/auth\"",
                "user.register_url: (absent) -> \"https://lab.example/api/user/register\"",
                "user.update_info_url: (absent) -> \"https://lab.example/api/user/update-info\"",
                "voltaConfig.urlGetLivestream: (absent) -> \"/streaming/get-live-link/@event-id?brand=@brand-id\"",
                "voltaConfig.urlWebSocket: (absent) -> \"?clientId=@client-id" + EscapedAmpersand + "token=@token-id\"",
                "warningPhishing.active: (absent) -> false",
            ],
            differences);
        // voltaConfig byte for byte, its two keys spelled as the page reads them (RMCVoltaConfig.ts:10, :16), its ampersand escaped (any JSON
        // reader takes it back).
        Assert.Contains(
            "\"voltaConfig\":{\"urlGetLivestream\":\"/streaming/get-live-link/@event-id?brand=@brand-id\",\"urlWebSocket\":\"?clientId=@client-id"
                + EscapedAmpersand + "token=@token-id\"}",
            Encoding.UTF8.GetString(bytes),
            StringComparison.Ordinal);
        // Byte for byte, as the client reads them (JSON only: the profile is REST). cfWeb whole — the client takes the object as it
        // comes, a switch left out undefined (Hitclub GCM:815, Go88 GCM:803), its own defaults a sign-up that throws (PopupDangKy.ts:221)
        // —; configLobby an object, never null (JackpotsNode.ts:40-41 reads it unchecked), above.
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Contains(
            "\"cfWeb\":{\"isEnabled\":false,\"isEnabledForRegister\":false,\"isEnabledForLogin\":false,\"isEnabledForVerifyToken\":false}",
            text,
            StringComparison.Ordinal);
        // Every help button reads popupFAQRemoteConfig[...]: an object, even empty. No public lobby (the owner, 13/12).
        Assert.Equal(
            SimmsJsonFaq.ProfileEntry(PublicOrigin.Parse(ApiHost.Origin)).ToJsonString(),
            JsonNode.Parse(bytes)!["popupFAQRemoteConfig"]!.ToJsonString());
        Assert.DoesNotContain(served.Keys, key => key.StartsWith("activePublicLobby", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("hitclub")]
    [InlineData("go88")]
    public async Task A_generation_b_api_serves_exactly_its_clients_routes_and_what_every_wire_has(string portal)
    {
        await using var api = ApiHost.Create(portal: portal);
        using var client = api.CreateClient();
        using var started = await client.GetAsync(new Uri("/health/live", UriKind.Relative), Ct);

        Assert.Equal(GenerationBRoutes.Concat(EveryWireRoutes).Order(StringComparer.Ordinal), RoutesOf(api));
    }

    [Fact]
    public async Task The_original_portal_serves_none_of_the_generation_b_routes()
    {
        await using var api = ApiHost.Create();
        using var client = api.CreateClient();

        foreach (var route in GenerationBRoutes)
        {
            var (method, path) = (route.Split(' ')[0], route.Split(' ')[1]);
            using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative));
            using var response = await client.SendAsync(request, Ct);
            Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{route}: {response.StatusCode}");
        }

        Assert.DoesNotContain(RoutesOf(api), route => GenerationBRoutes.Contains(route));
    }

    /// <summary>
    /// A session check the server could not answer is an HTTP 503: the card socket's handler signs the player out on any body without
    /// data, but leaves an HTTP error alone (WSCardGameHandle.onVerifyTokenError). Any other call answers "busy" with HTTP 200, no data.
    /// </summary>
    [Fact]
    public async Task A_failure_the_server_cannot_answer_is_a_503_for_the_session_check_and_a_busy_toast_elsewhere()
    {
        await using var api = ApiHost.Create(portal: "hitclub").WithWebHostBuilder(web => web.ConfigureServices(services =>
        {
            services.AddSingleton(DispatchProxy.Create<IIdentityService, FailingProxy>());
            services.AddSingleton<ICaptchaStore>(new AcceptingCaptchas());
        }));
        using var client = api.CreateClient();

        using var verify = await client.GetAsync(new Uri("/api/user/verify?token=rt_x", UriKind.Relative), Ct);
        using var login = await client.PostAsync(
            new Uri("/api/user/login", UriKind.Relative),
            new StringContent("""{"username":"anyone01","password":"secret123","token":"cp_x","captcha":"abcd"}""", Encoding.UTF8, "application/json"),
            Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, verify.StatusCode);
        AssertBusy(await verify.Content.ReadAsStringAsync(Ct));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        AssertBusy(await login.Content.ReadAsStringAsync(Ct));
    }

    private static void AssertBusy(string body)
    {
        using var reply = JsonDocument.Parse(body);
        Assert.Equal(["code", "message", "status"], reply.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal("FAIL", reply.RootElement.GetProperty("status").GetString());
        Assert.Equal(1, reply.RootElement.GetProperty("code").GetInt32());
        Assert.Equal(IdentityMessages.Busy, reply.RootElement.GetProperty("message").GetString());
    }

    /// <summary>"METHOD /path" of every route the host maps; "*" for a route of any method.</summary>
    private static List<string> RoutesOf(WebApplicationFactory<Program> api) =>
        api.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["*"])
                .Select(method => $"{method} {endpoint.RoutePattern.RawText}"))
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>Every leaf of the tree by its dotted path, as JSON text; an empty object or array is a leaf.</summary>
    private static Dictionary<string, string> Leaves(JsonNode root)
    {
        var leaves = new Dictionary<string, string>(StringComparer.Ordinal);
        Walk(root, "");
        return leaves;

        void Walk(JsonNode? node, string path)
        {
            switch (node)
            {
                case JsonObject obj when obj.Count > 0:
                    foreach (var (key, child) in obj)
                    {
                        Walk(child, path.Length == 0 ? key : $"{path}.{key}");
                    }

                    break;
                case JsonArray array when array.Count > 0:
                    for (var i = 0; i < array.Count; i++)
                    {
                        Walk(array[i], $"{path}[{i}]");
                    }

                    break;
                default:
                    leaves[path] = node?.ToJsonString() ?? "null";
                    break;
            }
        }
    }

    /// <summary>An identity service whose every call fails, as one would on a database that does not answer.</summary>
    public class FailingProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            throw new InvalidOperationException("The database does not answer (test).");
    }

    /// <summary>Takes any captcha: here only to reach the sign-in that fails.</summary>
    private sealed class AcceptingCaptchas : ICaptchaStore
    {
        public Task<IssuedCaptcha> IssueAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> ConsumeAsync(string? token, string? typed, CancellationToken cancellationToken) => Task.FromResult(true);
    }
}
