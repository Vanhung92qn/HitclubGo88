using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.Infrastructure.Games.Live.C5;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Live.Shell;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Lobby;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The patched generation-B client's profile (docs/cong/go88/HOP-DONG-DANG-NHAP.md §1.5): what <c>loadServerConfig</c> reads first, at
/// <c>location.origin + "/" + configName</c>. Every URL is on the portal's own origin (<c>Platform:PublicOrigin</c>), the same for
/// every generation-B portal: the client reads the paths it was given, so no portal is named here.
/// <para>
/// Against the temporary profile the portal's door served before this (deploy/portal/Caddyfile at c168b0b9), exactly six keys differ —
/// both sockets' <c>isSubProtocol</c> is true (without it the web build opens its sockets without <c>["jwt", token2]</c>, and the host
/// refuses a socket with no handle), <c>user.register_url</c> is given (sign-up runs; production keeps it closed), <c>cfWeb</c> is sent
/// with every switch off and <c>configLobby</c> as an empty object (each below says what the client does without it), and the door's
/// marker <c>profileSource</c> is gone. Since Pha 3 (C7a) one more: <c>bet_history_url</c>, the mini games' history; and (C7b) two:
/// <c>jackpot_history_url</c> and <c>dua_top_tx</c>, their jackpot history and ranking; and (C7c) <c>rankingConfig</c>, Tài Xỉu's ranking;
/// and (Live L4a) <c>configLivestream</c>, the Live socket; and (the C5 tables' C7a) <c>c5Config</c>, their eight bundles' entries; and (the C5
/// tables' C7b) <c>configLobby</c> is no longer empty at the clients' configNames: each client's own lobby with the tables' tiles; and (Volta
/// V6) <c>voltaConfig</c>, two of Volta's URLs; and (Lô Đề MD5) <c>lodeConfig</c>, Siêu Tốc MD5's two; and (Keno 2415) <c>urlKeno</c> and <c>kenoSocket</c>;
/// and (Number Game 609) <c>numbergame</c>, its two;
/// and (the real-like lobby, docs/cong/THIET-KE-SANH-DOI-B.md) <c>configLobby</c> is the real site's lobby, with <c>themeConfig</c>,
/// <c>gameremove</c>, <c>gameStatusConfig</c> (its lists alone) and <c>bannerInfo</c> as the real sites send them; and <c>comingsoon</c>,
/// <c>"logdevice"</c> alone, which turns the client's device log off (below); and <c>warningPhishing</c>, active false (the owner, 17/12); and
/// (ticket C, C1) <c>inbox</c>, the inbox's five calls; and (C3a) <c>quest</c>, the quests' three calls, and <c>popupEventConfig</c>, no
/// event; and (26/12) <c>app_info</c>, its <c>brandCode</c> alone, and <c>jackpotConfig</c>, the lobby's jackpot labels; and (27/12) the
/// season of <c>themeConfig</c> is the admin's, and so are four links, each sent while it is set (V830: <c>live_chat_url</c>,
/// <c>hotlines</c>, <c>support_telegram_url</c>, <c>facebook_url</c>); and (ticket 06 item 5) <c>deleteLSCConfig</c>, the one URL the
/// client asks its own bet history's window at; and (28/12) <c>listMaintenance</c>, the tiles with no game of ours behind them. Not sent:
/// <c>activePublicLobbyWeb</c> (the owner, 13/12: no public lobby, as the real Hitclub), the lobby REST keys nothing serves yet
/// (<c>jackpot_url</c>, <c>top_user_url</c>, <c>gameStatusConfig.urlAPIMaintenance</c>), the real sites' other <c>comingsoon</c> entries
/// (features beyond the lobby: VIP, payment, devices) and every third party's (§1.5's table; <c>favoriteGameConfig</c>,
/// <c>logDeviceURL</c>).
/// </para>
/// </summary>
internal static class SimmsJsonProfile
{
    /// <summary>The client's <c>configName</c>s (Go88's and Hitclub's) and their <c>demo</c> overlays, on every generation-B portal alike.</summary>
    public static readonly IReadOnlyList<string> Paths = ["/8go88", "/8go88demo", "/ahit", "/ahitdemo"];

    /// <summary>
    /// How long the announcements bar keeps one ticker line before the next, in seconds: twice the client's own default of five
    /// (T602/BroadCast.ts timeChange :19), because the admin's line runs to a hundred characters and the bar scrolls it.
    /// </summary>
    private const int TickerSeconds = 10;

    /// <summary>
    /// The profile's JSON at <paramref name="configPath"/>, UTF-8 without a BOM, for the lobby's look, banners and ticker lines the admin
    /// set: built for each of <see cref="Paths"/>, and again when any changes (<see cref="SimmsJsonProfiles"/>).
    /// </summary>
    /// <param name="phoneByBot">
    /// Whether a phone code comes through the players' Telegram bot right now (V824): only the line inside the activation popup differs,
    /// and the popup asks the server which way is open at the moment the player presses the button anyway.
    /// </param>
    public static byte[] Build(
        PublicOrigin origin,
        string configPath,
        LobbyLook look,
        IReadOnlyList<ShownBanner> banners,
        IReadOnlyList<ShownEvent> events,
        IReadOnlyList<string> ticker,
        bool phoneByBot)
    {
        ArgumentNullException.ThrowIfNull(origin);
        ArgumentNullException.ThrowIfNull(configPath);
        ArgumentNullException.ThrowIfNull(look);
        ArgumentNullException.ThrowIfNull(banners);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(ticker);
        var profile = new JsonObject
        {
            ["user"] = new JsonObject
            {
                ["login_url"] = origin.Https(SimmsJsonRest.LoginPath),
                ["verify_token_url"] = origin.Https(SimmsJsonRest.VerifyPath),
                ["logout_url"] = origin.Https(SimmsJsonRest.LogoutPath),
                ["auth_url"] = origin.Https(SimmsJsonRest.AuthPath),
                ["register_url"] = origin.Https(SimmsJsonRest.RegisterPath),
                // The profile popup's one command: the avatar picker, the change of password, the rename and the number all post here
                // ([H] T606/GameConfigManager.ts:775-779 points four of its own names at it).
                ["update_info_url"] = origin.Https(SimmsJsonRest.UpdateInfoPath),
                // The captcha of the change-password popup (PCP:115): the login captcha itself — one kind of image serves all three.
                ["auth_changepw_url2"] = origin.Https(SimmsJsonRest.AuthPath),
            },
            ["server_vg"] = new JsonObject
            {
                ["card_game"] = new JsonObject
                {
                    ["uri"] = origin.Wss("/ws/card"),
                    ["isSubProtocol"] = true,
                    ["isNeedVerifyTokenFirst"] = false,
                    ["isSkipVerifyWhenLogin"] = false,
                },
                ["mini_game"] = new JsonObject
                {
                    ["uri"] = origin.Wss("/ws/mini"),
                    ["isSubProtocol"] = true,
                },
                // The rooms of the lobby's "Livestream" tile (lcvv_10011; SimmsJsonRest.LiveCasino.cs). The client keeps null without the
                // object (GCM:863-864 in Go88, :878-879 in Hitclub) and the scene reads .list off it unchecked (T585/LiveStreamRoom.ts:95),
                // its loading overlay up already: the tile hung there for good. "launch" is not sent: only a room of another studio asks it
                // (T585/RoomItem.ts:215), and none of ours is one.
                ["live_casino"] = new JsonObject { ["list"] = origin.Https(SimmsJsonRest.LiveCasinoListPath) },
            },
            ["pay"] = new JsonObject
            {
                ["urls"] = new JsonObject
                {
                    ["postSafeLoad"] = origin.Https(SimmsJsonRest.SafeLoadPath),
                    // The safe's two moves and the check the withdrawal makes first ([H] T609/PopUpKetSat.ts; GCM:894-897).
                    ["postSafeTransfer"] = origin.Https(SimmsJsonRest.SafeTransferPath),
                    ["postVerifyDeviceWithdraw"] = origin.Https(SimmsJsonRest.VerifyDeviceWithdrawPath),
                    // The phone popup's two commands (package 3b; SimmsJsonRest.Phone.cs). Without them both URLs stay "" and the
                    // popup posts to the page itself ([H] T637/PaymentDefine.ts:165, :168 default every URL to the empty string).
                    ["postSendOtp"] = origin.Https(SimmsJsonRest.PhoneSendOtpPath),
                    ["postVerifyOtp"] = origin.Https(SimmsJsonRest.PhoneVerifyOtpPath),
                },
            },
            // The phone popup's own settings ([H] T606/GameConfigManager.ts:973-974 takes this object WHOLE over the client's
            // built-in default, so every key the popup reads unguarded belongs here).
            //   * needShowPopupActiveWithSwitchboard false opens it on tab 1, where a player types a number and gets a code
            //     ([H] T613/PopupActivePhone.ts:111-129); the client's own default is the switchboard tab, which asks the player to
            //     text a short number — nothing serves that here, and this sandbox sends no SMS at all.
            //   * textKichHoat is the line beside the account popup's button (T627/PopupUserInfo.ts:147-149, read without a guard:
            //     leaving it out writes the word "undefined" on the screen); textKichHoatPopup is the line under the number box in the
            //     popup itself (T613/PopupActivePhone.ts:136-142), and it says which way a code comes while the page is open.
            //   * No reward: activating a number pays nothing here, so phone1/phone2/reward1/reward2 and the SMS switches are left out
            //     (every one of them is read guarded, :70-88).
            ["activePhoneNumberData"] = new JsonObject
            {
                ["needShowPopupActiveWithSwitchboard"] = false,
                ["isActiveWithOTP"] = true,
                ["isActiveSms"] = false,
                ["textKichHoat"] = "Kích hoạt SĐT",
                ["textKichHoatPopup"] = phoneByBot
                    ? PhoneActivationMessages.PopupHintByBot
                    : PhoneActivationMessages.PopupHintByInbox,
            },
            // The security tab's authenticator (package 1b; SimmsJsonRest.Totp.cs). The client takes the whole object ([H] T606/
            // GameConfigManager.ts:764, [G] :772) and calls info/register/unbind by name; the three URLs are the buttons that send a
            // player to the app itself.
            ["eAuthenticator"] = new JsonObject
            {
                ["info"] = origin.Https(SimmsJsonRest.TotpQrPath),
                ["register"] = origin.Https(SimmsJsonRest.TotpRegisterPath),
                ["unbind"] = origin.Https(SimmsJsonRest.TotpUnbindPath),
                ["androidURL"] = SimmsJsonRest.AuthenticatorAndroidUrl,
                ["iosURL"] = SimmsJsonRest.AuthenticatorIosUrl,
                ["webURL"] = SimmsJsonRest.AuthenticatorWebUrl,
            },
            // The tab's three radio buttons and two switches. "get-otp" is left out on purpose (the client asks for it with
            // hasOwnProperty: it is the Telegram and SMS code this server does not send), and so is "info" — requestGetOTPInfo has no
            // caller in either client, and the switches travel with the login and the session check.
            ["otp"] = new JsonObject
            {
                ["register"] = origin.Https(SimmsJsonRest.TotpRegisterPath),
                ["unbind"] = origin.Https(SimmsJsonRest.TotpUnbindPath),
                ["setting"] = origin.Https(SimmsJsonRest.OtpSettingPath),
            },
            ["isEnableRecaptcha"] = 0,
            // The mini games' history button (Pha 3, C7a): SlotLSCView reads it as getSlotsTransactionURL (GCM:754) and appends
            // "/?from=…&size=…&game_id=vgmn_N".
            ["bet_history_url"] = origin.Https(SimmsJsonRest.BetHistoryPath),
            // "Tự xoá lịch sử cược" (ticket 06 item 5): the one URL of the button and of the settings popup's two dropdowns
            // (SimmsJsonRest.HistorySetting.cs). The client merges this object over its own defaults (T607/RMCDeleteLSCConfig.ts:11-13), which
            // hold the ten windows and their words but no URL at all: without this key both calls go to "undefined" — the GET fails, so the
            // popup shows the first window, and the button's label hides itself (T628/AutoDeleteHistory.ts:44-62). Only the URL is sent: the
            // windows, their words, the games whose popup hides the button and the first window of a new install are the client's own.
            ["deleteLSCConfig"] = new JsonObject { ["url"] = origin.Https(SimmsJsonRest.HistorySettingPath) },
            // Their jackpot history and ranking (Pha 3, C7b): SlotLSHView appends "?game_id=N&offset=…&limit=…" (GCM:754 jackpot_history_url),
            // PopupXepHangGame "?type=turnover&from=0&size=20&gid=vgmn_N" (GCM:754 dua_top_tx, duatopTxURL).
            ["jackpot_history_url"] = origin.Https(SimmsJsonRest.JackpotHistoryPath),
            ["dua_top_tx"] = origin.Https(SimmsJsonRest.TopPath),
            // The inbox (ticket C, C1; SimmsJsonRest.Inbox.cs): the client takes each key it finds as one call's URL (Go88 GCM:918, Hitclub
            // GCM:932) and POSTs to it as it is. Without them each URL stays "", the page's own: the bell never counts, the mail never lists.
            ["inbox"] = new JsonObject
            {
                ["list"] = origin.Https(SimmsJsonRest.InboxUserPath),
                ["system"] = origin.Https(SimmsJsonRest.InboxSystemPath),
                ["read"] = origin.Https(SimmsJsonRest.InboxReadPath),
                ["delete"] = origin.Https(SimmsJsonRest.InboxDeletePath),
                ["count"] = origin.Https(SimmsJsonRest.InboxCountPath),
            },
            // The quests (ticket C, C3a; SimmsJsonRest.Quest.cs), read as the inbox is (the same GCM lines). Without them the "Nhiệm vụ"
            // popup POSTs to the page itself and closes on "Không thể kết nối đến máy chủ !" (T586/EventController.ts:182-186).
            ["quest"] = new JsonObject
            {
                ["list"] = origin.Https(SimmsJsonRest.QuestListPath),
                ["reward"] = origin.Https(SimmsJsonRest.QuestRewardPath),
                ["count"] = origin.Https(SimmsJsonRest.QuestCountPath),
            },
            // The same popup's "Sự kiện" tab, the admin's news (V834, below): getEventPopupConfig copies this key into a new object
            // (T607/RMCPopupEventConfig.ts:14-16) and TabEventController.initData reads its lsEvents.length unguarded
            // (T587/TabEventController.ts:42-52), so without the key the tab throws. An empty list shows the tab's "no event" node.
            ["popupEventConfig"] = new JsonObject { ["lsEvents"] = EventsOf(events) },
            // Where the tab loads an event's picture from: getImageURLConfig() + the event's url, loaded whole
            // (T587/ItemEventMainContentController.ts:20-24). Without the key the client would ask for "null<name>" and paint
            // "Chi tiết sẽ được cập nhật sớm." The banners' own folder: the pictures are rows of the one table (V834).
            ["images_url"] = origin.Https(SimmsJsonRest.BannerPath),
            // Tài Xỉu's ranking (Pha 3, C7c): PopupXepHangGame appends "top/vgmn_100/daily|weekly/win" or "top-jp/vgmn_100/daily|weekly"
            // to urlRanking (GCM:1283-1284). Only urlRanking: the popup opens on the client's own tabs (Tổng thắng, the week; PXH:111-125).
            ["rankingConfig"] = new JsonObject { ["urlRanking"] = origin.Https(SimmsJsonRest.RankingRoot) },
            // The brand code, and nothing else of app_info: getBrandCodeConfig reads getConfig("app_info").brandCode unguarded
            // (T607/RMCAppInfoConfig.ts:2-7, both clients), so without the key every popup placed by getPopupPositionCenter or setPopupPosition
            // throws "Cannot read properties of null (reading 'brandCode')" (T024/GameUtils.ts Hitclub :928-945, Go88 :990-1007) — Bát Môn's
            // eight (T058/EightGateController.ts:978…1183, ItemBetHistory8Gate.ts:157). bc114102 is one of the clients' G0 group, the Vietnamese
            // brands (T117/GbBrandChecker.ts:2, :20, the same file in both): popups centred, chips from 1K. The code also goes up as cmd 20's
            // bid (WSCardGameHandle.ts:267-269), which the host does not read.
            ["app_info"] = new JsonObject { ["brandCode"] = BrandCode },
            // An object, always: without it every help button throws on its first line (CommonPrefabsManager.showPopupHelpImage and
            // showPopupFAQRemote read popupFAQRemoteConfig[...] off a null). It points at our own images only
            // (SimmsJsonFaq). The client's built-in rules images are not served (lead, 14/12): the portrait FAQ popup shows
            // a 1195 px image in a 614 px view that scrolls only up and down (PopupFAQ/PopupFAQRemote_portrait.prefab, sizeMode RAW);
            // HOP-DONG-MINI-SLOT.md §7.4.
            ["popupFAQRemoteConfig"] = SimmsJsonFaq.ProfileEntry(origin),
            // Every switch off, all four named: the client takes the object whole (Hitclub GCM:815, Go88 GCM:803), so a switch left
            // out is undefined. Not sent, its own defaults (Hitclub GCM:151-156, Go88 GCM:170-175) have isEnabled and
            // isEnabledForRegister on, and a sign-up calls getSignedInUser (PopupDangKy.ts:221), which no build of ours defines:
            // a ReferenceError, the sign-up never sent. PopupDangNhap.ts:474 reads isEnabledForLogin the same way. GCM =
            // T606/GameConfigManager.ts of the patched sources the releases are built from (Hitclub a4589828e, Go88 41bdc9a8); the
            // client turns isEnabled off itself only on localhost and 127.0.0.1, and only when cfWeb is sent (the same line).
            ["cfWeb"] = new JsonObject
            {
                ["isEnabled"] = false,
                ["isEnabledForRegister"] = false,
                ["isEnabledForLogin"] = false,
                ["isEnabledForVerifyToken"] = false,
            },
            // The client's own switch for its device log, the old operator's (the real sites send a logDeviceURL, a service of theirs;
            // HOP-DONG-DANG-NHAP.md, "logDeviceURL"). Without the key logDeviceURL stays "" (Go88 GCM:57, Hitclub GCM:112), and two of
            // the four calls still GET "" + "?fg=<fingerprint>", the page's own origin, which answers index.html: Go88's after every
            // USER_INFO (T592/LoadingScene.ts:642-644, null and undefined checked, not ""), its JSON.parse throwing; Hitclub's after a
            // login in the login popup (T606/GamePlayManager.ts:881-884, called at T619/PopupDangNhap.ts:678; no check of the URL). The
            // other two check "" first (Go88 T606/GamePlayManager.ts:988, Hitclub T592/LoadingScene.ts:648). All four are skipped when
            // the list holds "logdevice", the client splitting this key at its commas (Go88 GCM:897-902, Hitclub GCM:913-918). The list
            // is read for tiles, jackpot lines and banners by their ids too (LobbyViewController.ts Go88 :399, Hitclub :428;
            // JackpotContent.ts:23; BannerController.ts:139): none is named so. The releases' sources: Go88 6c6370ff7, Hitclub 7c84fc633.
            ["comingsoon"] = LogDeviceOff,
            // The names the native app gives its bridge functions (NativeInterop.getFunctionName), of which a web page has none: an empty
            // object, because without the key the login screen writes "SKIPPED Trying to set empty mapping" to the console as an error
            // (LoadingScene.ts Hitclub :823, Go88 :799; T024/GameUtils.ts Hitclub :71, Go88 :133). A name the object does not hold is used
            // as it is, which is what the client does without the key too.
            ["nativeMapping"] = new JsonObject(),
            // The phishing warning, off: the owner (17/12) hides it until it is made. Both clients merge this over their own defaults
            // (WarningPhishingConfigManager.ts, Hitclub T631 :16 and :28, Go88 T630 the same lines; active true) and open the popup on
            // every lobby start only while active (PopupWarningPhishing.ts:111, both clients; called from T589/LobbyPopupHandler.ts:20-42).
            // The lobby's "CẢNH BÁO" button goes with it: DeActiveInNative shows its node only while active (T078/DeActiveInNative.ts:9).
            ["warningPhishing"] = new JsonObject { ["active"] = false },
            // An object, never null: the client keeps null without one (Hitclub GCM:366 and :1272-1273, Go88 GCM:357 and :1251-1252),
            // and the lobby's jackpot node reads configLobby.configJackpotsNode off it unchecked (JackpotsNode.ts:40-41). Its lobbyInfo and
            // sortLobby, when sent, replace the lobby's JSON packed in the build (LobbyViewController.ts:379-381 in Hitclub, :328-330 in
            // Go88): at the client's configName the real site's lobby, our art and C5 tables in it (SimmsJsonLobby), empty anywhere else.
            ["configLobby"] = SimmsJsonLobby.ConfigLobbyOf(configPath),
            // The jackpot labels of the lobby's tiles: the clients' own table with Bát Môn's in it (SimmsJsonLobby.JackpotConfig).
            ["jackpotConfig"] = SimmsJsonLobby.JackpotConfig(),
            // The lobby's season (docs/cong/THIET-KE-SANH-DOI-B.md §1), the admin's (V830): the client merges it over its own DEFAULT
            // (RMCThemeConfig.ts:13-19) and dresses the lobby, the header and its music for it (LobbyViewController.ts initTheme,
            // HeaderUi.ts, MusicPlayer.ts:175-195; each season's music is packed in both releases, but Euro's).
            ["themeConfig"] = new JsonObject { ["themeType"] = look.Season },
            // The real sites' list, verbatim: the tiles they hide from every tab (LobbyViewController.ts initTabConfigs, Hitclub :596-603),
            // the jackpot table's lines (JackpotContent.ts:23) and banners (BannerController.ts:136-140) of those games. Their house Live
            // tables (vgmn_111…, vgmn_888, vgmn_889) are among them: the front of allGame is then the real one.
            ["gameremove"] = RemovedGames,
            // The tiles with no game of ours behind them, under maintenance: a press then says "Game đang bảo trì" (the client's own
            // textMaintenance) and opens nothing (checkLaunchGuards, T589/LobbyGameLaunchHandler.ts:120-123, both clients). Without it each
            // went looking for the old operator: a loading screen that never ends, an error, or a new tab with the login token in its address.
            ["listMaintenance"] = TilesUnderMaintenance,
            // Idol Live (vgmn_890) "coming soon", as both real sites send it: the lobby then hides its button (LobbyViewController.ts
            // Hitclub :298-299, Go88 :282-283; getStatusForId, Hitclub GCM:673-679). The other three lists empty, as the sites'. No
            // urlAPIMaintenance: the client then asks no maintenance list (Hitclub GCM:484, Go88 :489).
            ["gameStatusConfig"] = new JsonObject
            {
                ["lsHot"] = new JsonObject(),
                ["lsNew"] = new JsonObject(),
                ["lsCommingSoon"] = new JsonObject { ["vgmn_890"] = 1 },
                ["lsBaoTri"] = new JsonObject(),
            },
            // The Live socket (Live L4a, docs/cong/go88/HOP-DONG-LIVE.md §1.1): the client merges this object over its own defaults
            // (LivestreamConfigManager.ts:30-39, its defaults :3-13 without a URL or a zone) and opens Tài Xỉu Live's and Xóc Đĩa Live's
            // socket at urlSocketLiveGames, zone zoneNameLiveGames, unless an entry of urlCustomLiveGames names the game
            // (WSLiveGamesHandle.ts:80-92). Every key named: isSubProtocol true, as both other sockets' (the host refuses a socket with no
            // handle); urlCustomLiveGames empty, so both games share the one socket. The zone is LiveGenerationBWire.Zone of
            // Platform.Protocol, which this project does not reference: DeployConsistencyTests holds the two the same.
            // livestreamGames: each table's TV, a page of ours (SimmsJsonLiveTv); a gid with no entry has none (the clients' patch L1).
            ["configLivestream"] = new JsonObject
            {
                ["urlSocketLiveGames"] = origin.Wss("/ws/live"),
                ["zoneNameLiveGames"] = "MiniGame2",
                ["isSubProtocol"] = true,
                ["urlCustomLiveGames"] = new JsonArray(),
                ["livestreamGames"] = SimmsJsonLiveTv.Games(),
            },
            // The eight C5 tables (C7a; docs/cong/THIET-KE-C5-DOI-B.md §2.10): the client installs this object in place of its own fallback,
            // never merged with it (GCM:1302-1307 in Go88, :1322-1327 in Hitclub; C5GameAdapter.tableSet), so every table is named.
            ["c5Config"] = C5Config(origin),
            // Volta, 313 (V6; docs/cong/THIET-KE-VOLTA-DOI-B.md §7 V6): the page merges this over its own URL defaults (T607/RMCVoltaConfig.ts:3-21,
            // both clients) and writes each after a domain of the game host's /volta/setting (T768/VoConfigManager.ts:106-120), which names
            // https://<host>/volta and wss://<host>/ws/volta. Two defaults miss the game host's routes: the live link's starts with /volta again
            // (/volta/volta/streaming/…) and the socket's adds /ws (/ws/volta/ws?…). Only those two are sent; the others are the paths the game
            // host maps under /volta. DeployConsistencyTests writes every URL the page asks as it does and finds each route.
            ["voltaConfig"] = new JsonObject
            {
                ["urlGetLivestream"] = "/streaming/get-live-link/@event-id?brand=@brand-id",
                ["urlWebSocket"] = "?clientId=@client-id&token=@token-id",
            },
            // Lô Đề 302 and Lô Đề Siêu Tốc MD5 2303 (docs/cong/go88/HOP-DONG-LO-DE.md §2.1): the client copies each key of it it finds
            // (GCM:1233-1234) — each REST root with no "/" at its end (LRH:38-52, SRH:33-44 put one before every path), and Siêu Tốc's
            // socket, after which it writes the login's token (WSM:105-107). These three alone; the keys the contract's §2.1 leaves out
            // (urlLodeST, broadCastLode*, listCuocLode*Disable, lodeMsgBetErrorConvert) are not sent: the server sends the final words of a
            // refusal. The game host's paths (LoDeClassicRest.Prefix, LoDeMd5Rest.Prefix, SocketPath), which this project does not
            // reference: DeployConsistencyTests holds them the same, and the door's @genbLoDe and @genbLoDeMd5 routing them.
            ["lodeConfig"] = new JsonObject
            {
                ["urlLode"] = origin.Https(LoDeRestRoot),
                ["urlLodeSTMd5"] = origin.Https(LoDeMd5RestRoot),
                ["urlSocketLodeSTMd5"] = origin.Wss(LoDeMd5SocketPath) + "?token=",
            },
            // Whose chat lines both Lô Đề pages paint red (GCM:973-978 splits it on commas; CLC:163, 170): this portal's own operator
            // account, in place of the old provider's default list (§2.1). A top-level key, not one of lodeConfig's.
            ["listCSKHLoDe"] = SupportName,
            // Keno 2415 (docs/cong/go88/HOP-DONG-KENO.md §2.1): the game host's REST root, with the "/" the client joins its paths after (none
            // before them: KC:229-241), and its socket — ALWAYS sent: without it Hitclub's client opens its default, the old provider's socket
            // (Hitclub GCM:221), and Go88's an empty URL (GCM:240). Neither the seasons' greetings (broadCastKeno*: the client's own three) nor
            // server_vg.keno (the PlayWeb button's page) is sent. DeployConsistencyTests holds both to the game host's routes.
            ["urlKeno"] = origin.Https(KenoRest),
            ["kenoSocket"] = origin.Wss(KenoSocket),
            // Number Game 609 (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §2.1): one object, both keys ALWAYS sent — the client joins its path
            // names straight after api, with no "/" before them (NGC:298-302), and opens socket with no token in the URL (NGC:299, 504).
            // Both clients default these to "" (Go88 GCM:241-242, Hitclub GCM:226-227) and `new WebSocket("")` throws, so neither may be
            // left out. NOT sent: broadCastNumbergame (one line in it hangs the tab, defect N3) and server_vg.number_game.url (the PlayWeb
            // button puts the login's token in a URL, defect N2). DeployConsistencyTests holds both to the game host's routes.
            ["numbergame"] = new JsonObject
            {
                ["api"] = origin.Https(NumberGameRest),
                ["socket"] = origin.Wss(NumberGameSocket),
            },
        };
        // The lobby's banners (docs/cong/THIET-KE-SANH-DOI-B.md §3): the admin's (V530, V831), or while none is on the real sites', each
        // image served by this api. At a configName no client of ours asks, none: the client then shows none (its packed banner has no action).
        if (SimmsJsonLobby.ClientOf(configPath) is { } client)
        {
            profile["bannerInfo"] = SimmsJsonBanner.InfoOf(client, banners);
        }

        // The lobby's ticker lines at page load, the admin's (V483, game.lobby_notify_line, with the maintenance windows to come): the
        // announcements bar reads them once, as the page loads (T602/BroadCast.ts onLoad :44-55, the node HeaderUi holds as nodeBroadCast),
        // and cycles them from then on. A line a sitting player must see at once is pushed instead (cmd 10, SimmsJsonSocketDialect), which
        // the OTHER bar draws (BroadCastBigWin.registryBroadCast :29-32) — so a change reaches a page already open without waiting for this
        // one. isSequence is true only while there is a line: with none the client would read listBroadCast[0].time at the first pushed
        // message and fall over (setString :103-111); with none it has nothing to show anyway (showBroadCastDefault :154-157).
        profile["broadCastConfig"] = new JsonObject
        {
            ["config"] = new JsonObject { ["isSequence"] = ticker.Count > 0 },
            ["listBroadCast"] = new JsonArray([.. ticker.Select(line => (JsonNode)new JsonObject { ["text"] = line, ["time"] = TickerSeconds })]),
        };

        // The support menu's links, the admin's (V830), each sent while it is set (T606/GameConfigManager.ts, Go88 :867-918, Hitclub :882-932):
        // left out, the client keeps "" and hides or disables the button. Messenger's and Viber's keys are not sent: their icons are off in
        // both lobbies' prefab (NewLobby.prefab, boderHoTro/IconMessenger and iconViber), so no player could press them.
        foreach (var (key, link) in new[]
                 {
                     ("live_chat_url", look.LiveChat), ("hotlines", look.Hotlines), ("support_telegram_url", look.Telegram), ("facebook_url", look.Facebook),
                 })
        {
            if (link is not null)
            {
                profile[key] = link;
            }
        }

        return JsonSerializer.SerializeToUtf8Bytes(profile);
    }

    /// <summary>
    /// The news the admin shows in the lobby's event popup (V834, "Sự kiện" tab), in their order, each a line on the left and a picture
    /// on the right (T587/TabEventController.ts initEventButton :57-74, ItemEventTitleData.init, ItemEventMainContentController
    /// setCurrentEventContent). The tab builds a button only for an event whose <c>isEnable</c> is true, so the ones whose window has
    /// not come are left out here rather than sent off: the tab's "no event" node then shows by itself.
    /// <list type="bullet">
    /// <item><c>url</c> is the picture's name under <c>images_url</c> — the popup draws it at its own pixels (sprite sizeMode RAW,
    /// PopupEventsDaily.prefab node 58), which is why one past the frame is refused when it is uploaded (BannerImages.EventHeight).</item>
    /// <item><c>interactable</c> is the button under the picture: false leaves it dead and grey (setupCurrentEvent :129-139). A tap that
    /// does nothing sends "" as the type and no game, which the click reads as neither (:72) and so opens nothing — but the button would
    /// still look alive, so it is sent off.</item>
    /// <item><c>indexPrefab</c> is -1: a custom layout is one of the client's own packed prefabs, and ours is the normal one (:62-71).</item>
    /// </list>
    /// </summary>
    private static JsonArray EventsOf(IReadOnlyList<ShownEvent> events)
    {
        var list = new JsonArray();
        foreach (var shown in events)
        {
            // A tap the popup's button cannot do is left out, picture and all, as a banner's is: a profile every page reads must not fall
            // over on one row the table's CHECK does not allow today.
            if (BannerTapTargets.EventRefusal(shown.Tap, shown.TapArgument) is not null)
            {
                continue;
            }

            var opens = shown.Tap != BannerTap.Nothing;
            list.Add(new JsonObject
            {
                ["title"] = shown.Title,
                ["url"] = shown.FileName,
                ["isEnable"] = true,
                ["interactable"] = opens,
                ["indexPrefab"] = -1,
                ["eventType"] = shown.EventType,
                ["gameid"] = shown.GameId ?? string.Empty,
            });
        }

        return list;
    }

    /// <summary>The brand code of both clients' G0 group (BRAND_CODE.BC102, T117/GbBrandChecker.ts:2).</summary>
    private const string BrandCode = "bc114102";

    /// <summary>The <c>comingsoon</c> entry that turns the client's device log off (Go88 GamePlayManager.ts:988, Hitclub :882).</summary>
    private const string LogDeviceOff = "logdevice";

    /// <summary>The real sites' <c>gameremove</c> (16/12, the same on both), comma-separated as the client splits it (GCM:930-935).</summary>
    private const string RemovedGames =
        "kts_9982,kts_9996,kts_9967,vgmn_113,vgmn_112,vgmn_111,vgmn_888,vgmn_889,lcvv_10011_evo,lcvv_10011_vivo,gps_football";

    /// <summary>
    /// The tiles of the real sites' lobby no game of ours stands behind, comma-separated as the client splits it (GCM Go88 :1121-1127,
    /// Hitclub :1136-1141): Đá Gà and Sportsbook (the owner, 28/12: under maintenance for now) and the two other sports sites; and Kho Báu
    /// Aztec 635, ours, whose scene in the released clients still calls its maker's own address: it leaves the list with the client build
    /// that has AZ1 (docs/cong/go88/HOP-DONG-AZTEC.md). A tile leaves the list in the commit that brings its game: GenerationBLobbyTests.
    /// </summary>
    internal const string TilesUnderMaintenance = "sb_cockfight,sbt_1004,sbt_1000,bop_1,gp-slot-aztec";

    /// <summary>Lô Đề 302's REST root on the game host (LoDeClassicRest.Prefix).</summary>
    private const string LoDeRestRoot = "/lode";

    /// <summary>The operator's name in both Lô Đề chats (listCSKHLoDe): the one name this portal answers players under.</summary>
    private const string SupportName = "CSKH";

    /// <summary>Siêu Tốc MD5's REST root on the game host (LoDeMd5Rest.Prefix).</summary>
    private const string LoDeMd5RestRoot = "/lodestmd5";

    /// <summary>Siêu Tốc MD5's socket on the game host (LoDeMd5Rest.SocketPath): not one of the dialect's, so not written as a literal <c>Wss</c>.</summary>
    private const string LoDeMd5SocketPath = "/ws/lodestmd5";

    /// <summary>Keno 2415's REST root on the game host (KenoTwentyOfEightyRoutes.Rest), with the "/" the client joins its paths after.</summary>
    private const string KenoRest = "/keno/";

    /// <summary>Keno 2415's socket on the game host (KenoTwentyOfEightyRoutes.Socket): no dialect's, a socket of its own (§5).</summary>
    private const string KenoSocket = "/ws/keno";

    /// <summary>Number Game 609's REST root on the game host (NumberGameRoutes.Rest), with the "/" the client joins its paths after.</summary>
    private const string NumberGameRest = "/numbergame/";

    /// <summary>Number Game 609's socket on the game host (NumberGameRoutes.Socket): no dialect's, a socket of its own (§5).</summary>
    private const string NumberGameSocket = "/ws/numbergame";

    /// <summary>The bundle's default of a field nothing of ours decides (C5Config, XD:7097-7098): no bundle reads limitSessionIdle.</summary>
    private const int LimitSessionIdle = 5;

    /// <summary>The seconds before the close at which Bầu Cua, Rồng Hổ and Sicbo say "stop": at least their own 4 (BC:9218-9220).</summary>
    private const int RemainTimeLockBet = 1;

    /// <summary>
    /// Each table's entry, every field its bundle's <c>C5Config</c> takes from it (XD:7084-7138, the same class in all eight), spelled as it
    /// reads them. The game socket's URL gets the token and the table's number in place of its two marks, then <c>&amp;gameId=</c> and the
    /// table's id (XD:7251-7261); the chat's gets the token, its room named whole (XD:1667-1671). The video is our own page
    /// (<see cref="SimmsJsonC5Player"/>, §2.14): the bundle loads <c>urlLive + urlLivePath</c> in an iframe with <c>groupId</c> and
    /// <c>streamName</c> in its query (C5Config.getLiveUrl, XD:7162-7213), the two names the page asks the table's ticket by;
    /// <c>urlApiAuthLive</c> stays empty, our page knowing its own. The stakes are the rules' (LiveRulesCatalog): the least bet is every
    /// bundle's smallest chip, 10 000 (CHIP_VALUES, XD:1545-1575), and Bầu Cua, Rồng Hổ and Sicbo send nothing under it (BC:10299). Nothing
    /// else is sent: the other fields the bundles read (delayShowScore, liveScoreEdge, liveZoom, liveShiftY, liveMiniGameCorner, urlWsTip…)
    /// keep their defaults, and totalTimeBet is left to the bundles' own 20, 20 and 30 seconds, what the upstream's configuration gives too.
    /// </summary>
    private static JsonObject C5Config(PublicOrigin origin)
    {
        var rules = new LiveRulesCatalog();
        var config = new JsonObject();
        foreach (var table in C5GenerationBTables.All)
        {
            var limits = (rules.RulesOf(table.GameId) ?? throw new InvalidOperationException($"No rules for the C5 table {table.GameId}.")).Limits;
            var video = C5GameOptions.All.Single(game => game.GameId == table.GameId);
            config[table.ConfigKey] = new JsonObject
            {
                ["gameId"] = table.PageId,
                ["tableId"] = table.TableId,
                ["wsGame"] = origin.Wss(C5Paths.GameSocket) + "?token={{token}}&tableId={{tableId}}",
                ["urlSocketChat"] = origin.Wss(C5Paths.ChatSocket) + "?access_token={{token}}&room_id=" + table.ChatRoom,
                ["urlLive"] = origin.Https(SimmsJsonRest.C5PlayerPath),
                ["urlLivePath"] = SimmsJsonC5Player.Page,
                ["urlApiAuthLive"] = "",
                ["minBet"] = limits.LeastBet,
                ["maxBet"] = limits.MostPerGate,
                ["limitSessionIdle"] = LimitSessionIdle,
                ["balanceRequiredToChat"] = C5GenerationBTables.BalanceToChat,
                ["remainTimeLockBet"] = RemainTimeLockBet,
                ["groupId"] = video.GroupId,
                ["streamName"] = video.StreamName,
            };
        }

        return config;
    }
}
