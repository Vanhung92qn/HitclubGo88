using System.Text.Json.Serialization;

namespace Platform.Api.ClientConfig;

// Wire shapes of the REST calls the client makes before login. Every field name is declared explicitly
// (CLAUDE.md §2) and cites the client line that reads it. Client sources live under Client/assets/; abbreviations:
//   BEC = lobby/_restored_scripts/r002/BEConfigLoaderView.ts
//   GCM = base/_restored_scripts/r000/GameConfigManager.ts
//   GHN = base/_restored_scripts/r001/GameHTTPNetwork.ts
//   LP  = lobby/_restored_scripts/r005/LoginPopup.ts
// The serializer runs WITHOUT a naming policy (BootJson), so a missing attribute shows up as a PascalCase key and
// fails the golden contract tests instead of being silently camel-cased.

/// <summary>Reply of <c>GET /gw/distributor?command=regdis</c> (BEC:281-293, URL from GCM:244-247).</summary>
public sealed record RegdisReply(
    // GHN:116-117: sendGET hands the body to the caller only if status != 500 (500 starts a refresh-token loop).
    [property: JsonPropertyName("status")] int Status,
    // BEC:289: JSON.parse(body).data — status itself is not checked by the caller.
    [property: JsonPropertyName("data")] RegdisData Data);

public sealed record RegdisData(
    // BEC:290,292,295: pasted UNENCODED into the get-bid URL (%distId%) — plain [A-Za-z0-9] only.
    [property: JsonPropertyName("distId")] string DistId,
    // BEC:291,293,295: pasted UNENCODED into the get-bid URL (%appId%) — plain [A-Za-z0-9] only.
    [property: JsonPropertyName("applicationId")] string ApplicationId);

/// <summary>Reply of <c>GET /gw/acs?command=get-bid</c> (BEC:294-302 sends it, BEC:306-483 parses it).</summary>
public sealed record GetBidReply(
    // BEC:313: only status == 0 configures the client; anything else jumps to BEC:480-481.
    [property: JsonPropertyName("status")] int Status,
    // BEC:312.
    [property: JsonPropertyName("data")] GetBidData Data);

public sealed record GetBidData(
    // BEC:314.
    [property: JsonPropertyName("config")] BackendConfig Config);

/// <summary>
/// <c>data.config</c> of get-bid, in the order BEC reads it. Keys that BEC null-checks and that the boot does not
/// need are left out on purpose (the other livestream URLs, webUploadComplain): the client then keeps
/// its own defaults, which point at <c>*.invalid</c> or stay unused.
/// </summary>
public sealed record BackendConfig(
    // BEC:315 -> helpURL (no null check: absent would become undefined). A card table's "Luật chơi" opens helpURL + gid
    // in a web view (CardGameOptionsPopup.ts:93-96): an absolute URL ending in "/".
    [property: JsonPropertyName("gameRulesUrl")] string GameRulesUrl,
    // BEC:316 -> liveChatURL.
    [property: JsonPropertyName("liveChatUrl")] string LiveChatUrl,
    // BEC:317 -> vipLiveChatURL.
    [property: JsonPropertyName("vipLiveChatUrl")] string VipLiveChatUrl,
    // BEC:318 -> fanpageURL.
    [property: JsonPropertyName("fanpage")] string Fanpage,
    // BEC:319 -> sportTopDomainURL.
    [property: JsonPropertyName("topSport")] string TopSport,
    // BEC:320 -> sportDomainURL.
    [property: JsonPropertyName("sport_domain")] string SportDomain,
    // BEC:321 -> LPDomain.
    [property: JsonPropertyName("landing_page_url")] string LandingPageUrl,
    // BEC:322 -> phishing_domain: an array (GCM:92 default [], indexed by GCM:296-298).
    [property: JsonPropertyName("phishing_domain")] IReadOnlyList<string> PhishingDomain,
    // BEC:323-326 -> hotlineNumber: an array (GCM:90 default []).
    [property: JsonPropertyName("hotlines")] IReadOnlyList<string> Hotlines,
    // BEC:327-335 -> MainWSURL (GCM:50 default "", fed to new URL() at LP:421,458).
    [property: JsonPropertyName("cardGameLobby")] CardGameLobby CardGameLobby,
    // BEC:336-339 -> GamePlayManager.servers: an array (BEC:351 pushes into it). The table servers a page may open a
    // socket to; empty on a platform without card tables.
    [property: JsonPropertyName("servers")] IReadOnlyList<TableServer> Servers,
    // BEC:340-347 -> MiniWSURL (GCM:52 default "", fed to new URL() at LP:421,459).
    [property: JsonPropertyName("miniGameServer")] MiniGameServer MiniGameServer,
    // BEC:348-353 -> BCWSURL, and pushed into GamePlayManager.servers: the classic Bầu Cua's own socket (docs/HOP-DONG-BAU-CUA.md §9).
    [property: JsonPropertyName("cardGameServer2")] CardGameServer2 CardGameServer2,
    // BEC:354-358 -> XDTLWSURL and DualWSURL (GCM:54,56 default a *.invalid URL, ?token= set at LP:461-462): the Dual
    // socket of Bầu Cua Lộc Thú and Xóc Đĩa Tứ Linh (DualSocket.ts:47, docs/HOP-DONG-DUAL.md). Its JSON frames only.
    [property: JsonPropertyName("shakedisk_ws_url")] string ShakediskWsUrl,
    // BEC:359-360: read and dereferenced WITHOUT a null check — absent means a TypeError that is swallowed and the
    // boot (and later the login) dies silently. Must always be an object.
    [property: JsonPropertyName("livestreamConfigs")] LivestreamConfigs LivestreamConfigs,
    // BEC:376-377: absent or null means TRUE (the event popup opens at boot).
    [property: JsonPropertyName("isShowEventPopup")] bool IsShowEventPopup,
    // BEC:394-401 -> IDdomainURL, SAdomainURL, CTTdomainURL, MissionDomainURL, CAdomainURL.
    [property: JsonPropertyName("services")] BootServices Services,
    // BEC:402-405 -> use2FA (GCM:230 default TRUE): a withdrawal's slip goes through initWithdrawalSlip + confirmWithdrawalSlip and an OTP
    // when true (NganHangCashoutView.ts:205-206, OTPCashoutHandler.ts:69-144); false sends createTransactionSlip at once (:208-212) —
    // the players' withdrawal requests (docs/THIET-KE-NAP-RUT.md §4). The cashier's three cash-out views are its only readers.
    [property: JsonPropertyName("use2FA")] bool Use2Fa,
    // BEC:406-410 -> LDSTdomainURL, LDdomainURL, LDLivedomainURL (GCM:40-46, default ""): where both Lô Đề clients send
    // their REST calls and 302 opens its live socket (docs/HOP-DONG-LO-DE.md §1.2). Absent, their REST went to "".
    [property: JsonPropertyName("lodeConfigs")] LodeConfigs LodeConfigs,
    // BEC:413-416 -> sdbWsURL (GCM:78 default "", fed to new URL() at LP:421,466).
    [property: JsonPropertyName("dragon_ball_ws_url")] string DragonBallWsUrl,
    // BEC:417-420 -> sportWSDomainURL (GCM:80 default "", fed to new URL() at LP:421,470).
    [property: JsonPropertyName("ws_sport_domain")] string WsSportDomain,
    // BEC:458 -> c5Config (`|| {}`): the keys Bầu Cua live reads before its endpoints.json defaults (C5BCLGameController.ts:66-78),
    // the core's sockets on this origin (docs/THIET-KE-LIVE.md §6.2 step 5). Xóc Đĩa JP reads its own only when S_GAME_CONFIG has an
    // api_domain (C5XDLJPGameController.ts:67), which ours has not: it reads its CONFIG_URL (LiveEndpoints).
    [property: JsonPropertyName("c5_config")] C5BootConfig C5Config,
    // BEC:459 -> nccGamesConfig (`|| {}`).
    [property: JsonPropertyName("ncc_games")] EmptyObject NccGames,
    // BEC:460 -> sportConfigs (`|| {}`).
    [property: JsonPropertyName("sportConfigs")] EmptyObject SportConfigs,
    // Client patch #63, BEC:406-410 (a string, else the default "" of GCM:234) -> GameConfigManager.telegramBot: the players' Telegram bot,
    // its username without "@", which the activation popup opens in the player's click (KichHoatSDTPopup.ts:46, :57-62) and names on its
    // button (:103-114); "" while phone verification is closed (TelegramBotGate), and then the popup is as it was. Last, so every key
    // before it keeps its bytes; the one key get-bid reads from the database.
    [property: JsonPropertyName("telegramBot")] string TelegramBot);

/// <summary>get-bid's <c>c5_config</c> (GameConfigManager.c5Config): what Bầu Cua live reads of it, every name as it reads it.</summary>
public sealed record C5BootConfig(
    // C5BCLGameController.ts:73 -> WSURL: its game socket.
    [property: JsonPropertyName("c5_baucualive_ws_url")] string BauCuaLiveWsUrl,
    // :74 -> CHAT_WSURL: its chat socket.
    [property: JsonPropertyName("c5_chat_ws_url")] string ChatWsUrl,
    // :75 -> STREAM_TOKEN_API_URL: its video ticket (served from C3a.2).
    [property: JsonPropertyName("c5_stream_token_api_url")] string StreamTokenApiUrl);

public sealed record CardGameLobby(
    // BEC:329-330: used when the page URL has ?useCardGameWSJson=true (GCM:333-338).
    [property: JsonPropertyName("jsonWebsocketEndpoint")] string JsonWebsocketEndpoint,
    // BEC:331-332: the default (MessagePack).
    [property: JsonPropertyName("binaryWebsocketEndpoint")] string BinaryWebsocketEndpoint);

/// <summary>
/// One table server of <c>servers[]</c>: where the page opens its socket to join a room that <c>ri.sid</c> (cmd 313) or
/// <c>lr.sid</c> (cmd 100) names (GamePlayManager.ts:106-128). "?token=" is pasted behind the URL: no query here.
/// </summary>
public sealed record TableServer(
    // GPM:106-108: servers.find(s => s.id == sid). A number, as sid is.
    [property: JsonPropertyName("id")] int Id,
    // GPM:114-116: opened when the page URL has ?useCardGameWSJson=true.
    [property: JsonPropertyName("websocketEndpoint")] string WebsocketEndpoint,
    // GPM:117-119: the default (MessagePack).
    [property: JsonPropertyName("binaryWebsocketEndpoint")] string BinaryWebsocketEndpoint);

/// <summary>
/// The classic Bầu Cua's own socket, a path of house rooms only (docs/HOP-DONG-BAU-CUA.md §9, docs/HOP-DONG-PHONG-NHA.md §4):
/// BEC:348-353 sets BCWSURL from <c>websocketEndpoint</c> (JSON frames only, GameNetworkBauCuaHandler.ts:40, 100) and pushes
/// the object into GamePlayManager.servers, where a card table's join looks its sid up by <c>id</c> (GamePlayManager.ts:106-122).
/// The id (1012) is none of the sids a card room or the lobby gives (0, the table slots), so no card join is ever sent to this
/// socket; no game host here serves the path. "?token=" is pasted behind the URL: no query here.
/// </summary>
public sealed record CardGameServer2(
    // GPM:106-108: servers.find(s => s.id == sid). A number, as sid is.
    [property: JsonPropertyName("id")] int Id,
    // BEC:350 -> BCWSURL (GameConfigManager.ts:66, ?token= set at LoginPopup.ts:463).
    [property: JsonPropertyName("websocketEndpoint")] string WebsocketEndpoint);

/// <summary>The Lô Đề clients' bases (docs/HOP-DONG-LO-DE.md §1.2), each read by its bundle's config when the game opens.</summary>
public sealed record LodeConfigs(
    // BEC:409 -> LDdomainURL -> Lô Đề's Config.LoDeURL (lode/…/r001/Config.ts:36). It ENDS with "/": the 302 client appends
    // "user" and "live-schedule" with none (CallApi.ts:28, 229) and every other path with one, which its prefix folds.
    [property: JsonPropertyName("lodeEndpoint")] string LodeEndpoint,
    // BEC:408 -> LDSTdomainURL -> LDSTConfig.LoDeURL (lodesieutoc/…/r001/LDSTConfig.ts:39). No game host here serves this path
    // (its one reader is the lodesieutoc bundle); the boot keeps the field its client reads. No "/" at the end (LDSTCallApi.ts:26-193).
    [property: JsonPropertyName("lodesieutocEndpoint")] string LodesieutocEndpoint,
    // BEC:410 -> LDLivedomainURL -> Config.LodeLiveWS (lode/…/r001/Config.ts:37): the 302 client's live results socket.
    [property: JsonPropertyName("lodeWsEndpoint")] string LodeWsEndpoint);

public sealed record MiniGameServer(
    // BEC:342-343: used when the page URL has ?useWSJson=true (GCM:326-331).
    [property: JsonPropertyName("websocketEndpoint")] string WebsocketEndpoint,
    // BEC:344-345: the default (MessagePack).
    [property: JsonPropertyName("binaryWebsocketEndpoint")] string BinaryWebsocketEndpoint);

public sealed record LivestreamConfigs(
    // BEC:372-373 (sic, "phissing"): absent already means false; sent explicitly.
    [property: JsonPropertyName("enable_popup_phissing")] bool EnablePopupPhissing,
    // BEC:374-375: absent already means false; sent explicitly.
    [property: JsonPropertyName("enable_popup_idol")] bool EnablePopupIdol,
    // BEC:378-381 -> X88WSURL (GCM:68 default "", fed to new URL() at LP:421,467).
    [property: JsonPropertyName("tx88_livestream_ws_url")] string Tx88LivestreamWsUrl,
    // NetworkStandaloneBrigde.ts:285-286 -> TxLiveWSURL: Tài Xỉu Live's socket (docs/THIET-KE-LIVE.md §6.1).
    [property: JsonPropertyName("tx_livestream_ws_url")] string TxLivestreamWsUrl,
    // NetworkStandaloneBrigde.ts:287-288 -> XdLiveWSURL: Xóc Đĩa Live's socket.
    [property: JsonPropertyName("xd_livestream_ws_url")] string XdLivestreamWsUrl);

public sealed record BootServices(
    // BEC:396 -> IDdomainURL; the client appends "?command=…" (e.g. getTime) and "/?command=…".
    [property: JsonPropertyName("id")] string Id,
    // BEC:397 -> SAdomainURL; the client appends "?command=…".
    [property: JsonPropertyName("sa")] string Sa,
    // BEC:398 -> CTTdomainURL; the client appends "?command=…".
    [property: JsonPropertyName("paygate")] string Paygate,
    // BEC:399 -> MissionDomainURL; the client appends "/api/missions/…" (GCM getMissionURL), hence no trailing slash.
    [property: JsonPropertyName("mission")] string Mission,
    // BEC:400 -> CAdomainURL; the client appends "?command=getIP".
    [property: JsonPropertyName("ca")] string Ca);

/// <summary>Serializes as <c>{}</c>.</summary>
public sealed record EmptyObject;

/// <summary>Reply of <c>GET /api100/gameapi/public/jackpot/all</c> (BEC:461-479, URL from GCM:619-621).</summary>
public sealed record JackpotsReply(
    // BEC:464-465: the envelope key is "code", NOT "status"; code != 0 makes the client invent random jackpots
    // (JackpotRandomUpdateAll, BEC:474-475).
    [property: JsonPropertyName("code")] int Code,
    // BEC:466-467.
    [property: JsonPropertyName("data")] JackpotsData Data);

public sealed record JackpotsData(
    // BEC:486: iterated with for..of — must be an array. Elements carry gameId, gameName, betting, balance
    // (BEC:487-496): a JackpotEntry for each game whose jackpot runs, none otherwise.
    [property: JsonPropertyName("jackpots")] IReadOnlyList<object> Jackpots);

/// <summary>A game's pool in the public jackpot list (BEC:485-519; FullScreenGameItemView.ts:178-186).</summary>
public sealed record JackpotEntry(
    // BEC:468-471: the icon of this game id (FullScreenGameItemView.ts:180) is told the balances.
    [property: JsonPropertyName("gameId")] int GameId,
    // BEC:489-490: kept, never shown.
    [property: JsonPropertyName("gameName")] string GameName,
    // BEC:505-513: a game's entries are sorted by it, the icon's labels taking their balances in that order — one entry a
    // game, so 0.
    [property: JsonPropertyName("betting")] long Betting,
    // BEC:469 -> JackpotItemView.updateAmount: the pool.
    [property: JsonPropertyName("balance")] long Balance);

/// <summary>
/// Reply to a command a public route does not know (the client never sends one before login). HTTP 400 with a body
/// status that is neither 500 (GHN:118-121: refresh-token loop) nor 503 (GHN:124: "server under maintenance").
/// </summary>
public sealed record UnknownCommandReply(
    [property: JsonPropertyName("status")] int Status,
    [property: JsonPropertyName("message")] string Message);
