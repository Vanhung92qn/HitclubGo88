using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.Infrastructure.Hosting;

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
/// and (Live L4a) <c>configLivestream</c>, the Live socket. Not sent: <c>activePublicLobbyWeb</c> (the owner, 13/12: no public lobby, as the real Hitclub), the
/// lobby REST keys nothing serves yet (<c>jackpot_url</c>, <c>top_user_url</c>, <c>inbox</c>, <c>quest</c>, <c>gameStatusConfig</c>)
/// and every third party's (§1.5's table).
/// </para>
/// </summary>
internal static class SimmsJsonProfile
{
    /// <summary>The client's <c>configName</c>s (Go88's and Hitclub's) and their <c>demo</c> overlays, on every generation-B portal alike.</summary>
    public static readonly IReadOnlyList<string> Paths = ["/8go88", "/8go88demo", "/ahit", "/ahitdemo"];

    /// <summary>The profile's JSON, UTF-8 without a BOM: built once, as the API starts.</summary>
    public static byte[] Build(PublicOrigin origin)
    {
        ArgumentNullException.ThrowIfNull(origin);
        var profile = new JsonObject
        {
            ["user"] = new JsonObject
            {
                ["login_url"] = origin.Https(SimmsJsonRest.LoginPath),
                ["verify_token_url"] = origin.Https(SimmsJsonRest.VerifyPath),
                ["logout_url"] = origin.Https(SimmsJsonRest.LogoutPath),
                ["auth_url"] = origin.Https(SimmsJsonRest.AuthPath),
                ["register_url"] = origin.Https(SimmsJsonRest.RegisterPath),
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
            },
            ["pay"] = new JsonObject
            {
                ["urls"] = new JsonObject { ["postSafeLoad"] = origin.Https(SimmsJsonRest.SafeLoadPath) },
            },
            ["isEnableRecaptcha"] = 0,
            // The mini games' history button (Pha 3, C7a): SlotLSCView reads it as getSlotsTransactionURL (GCM:754) and appends
            // "/?from=…&size=…&game_id=vgmn_N".
            ["bet_history_url"] = origin.Https(SimmsJsonRest.BetHistoryPath),
            // Their jackpot history and ranking (Pha 3, C7b): SlotLSHView appends "?game_id=N&offset=…&limit=…" (GCM:754 jackpot_history_url),
            // PopupXepHangGame "?type=turnover&from=0&size=20&gid=vgmn_N" (GCM:754 dua_top_tx, duatopTxURL).
            ["jackpot_history_url"] = origin.Https(SimmsJsonRest.JackpotHistoryPath),
            ["dua_top_tx"] = origin.Https(SimmsJsonRest.TopPath),
            // Tài Xỉu's ranking (Pha 3, C7c): PopupXepHangGame appends "top/vgmn_100/daily|weekly/win" or "top-jp/vgmn_100/daily|weekly"
            // to urlRanking (GCM:1283-1284). Only urlRanking: the popup opens on the client's own tabs (Tổng thắng, the week; PXH:111-125).
            ["rankingConfig"] = new JsonObject { ["urlRanking"] = origin.Https(SimmsJsonRest.RankingRoot) },
            // An object, empty while no remote FAQ is served: without it every help button throws on its first line
            // (CommonPrefabsManager.showPopupHelpImage and showPopupFAQRemote read popupFAQRemoteConfig[...] off a null). Still empty after
            // C7b (lead, 14/12): the portrait FAQ popup shows a 1195 px image in a 614 px view that scrolls only up and down
            // (PopupFAQ/PopupFAQRemote_portrait.prefab, sizeMode RAW), so the built-in rules images are not served; HOP-DONG-MINI-SLOT.md §7.4.
            ["popupFAQRemoteConfig"] = new JsonObject(),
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
            // An object, empty: the client keeps null without one (Hitclub GCM:366 and :1272-1273, Go88 GCM:357 and :1251-1252),
            // and the lobby's jackpot node reads configLobby.configJackpotsNode off it unchecked (JackpotsNode.ts:40-41). Every
            // other reader checks it and falls back to the lobby's JSON packed in the build (LobbyViewController.ts:379-381 in
            // Hitclub, :328-330 in Go88).
            ["configLobby"] = new JsonObject(),
            // The Live socket (Live L4a, docs/cong/go88/HOP-DONG-LIVE.md §1.1): the client merges this object over its own defaults
            // (LivestreamConfigManager.ts:30-39, its defaults :3-13 without a URL or a zone) and opens Tài Xỉu Live's and Xóc Đĩa Live's
            // socket at urlSocketLiveGames, zone zoneNameLiveGames, unless an entry of urlCustomLiveGames names the game
            // (WSLiveGamesHandle.ts:80-92). Every key named: isSubProtocol true, as both other sockets' (the host refuses a socket with no
            // handle); urlCustomLiveGames empty, so both games share the one socket. The zone is LiveGenerationBWire.Zone of
            // Platform.Protocol, which this project does not reference: DeployConsistencyTests holds the two the same.
            ["configLivestream"] = new JsonObject
            {
                ["urlSocketLiveGames"] = origin.Wss("/ws/live"),
                ["zoneNameLiveGames"] = "MiniGame2",
                ["isSubProtocol"] = true,
                ["urlCustomLiveGames"] = new JsonArray(),
            },
        };
        return JsonSerializer.SerializeToUtf8Bytes(profile);
    }
}
