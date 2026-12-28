using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Platform.Api.Dialects.SimmsJson;
using Platform.Infrastructure.Games.Live.Shell;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Lobby;

namespace Platform.Api.Tests.Dialects;

/// <summary>
/// The generation-B profile's lobby (docs/cong/THIET-KE-SANH-DOI-B.md §2; before it C5 step C7b, docs/cong/THIET-KE-C5-DOI-B.md §2.11). The
/// client's lobby is the server's <c>configLobby</c> when it is sent, its packed lobby replaced whole (LobbyViewController.ts initGameIcons
/// and initTabConfigs: Go88 :327-331 and :546-550, Hitclub :378-382 and :577-581; JackpotsNode.ts:40-46): every tile, tab and jackpot line of
/// the real site's lobby must come through as captured, but the tiles our release has no art for — ours in their place, or left out — and
/// the C5 tables the real site has no tile for, at the end of the Live tab alone.
/// </summary>
public sealed class GenerationBLobbyTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The sha256 of each client's lobbies the API embeds: the real site's <c>configLobby</c> as captured on 16/12 (<c>capturedLobby.json</c>),
    /// two tiles of it edited to fit our art (<see cref="The_two_tiles_edited_to_fit_our_art_are_sent_as_pinned"/>), Cào Rùa's to fit
    /// our game (<see cref="Cao_rua_s_tile_opens_its_game_after_catte_s_in_every_tab"/>) and Hitclub's Tây Du Ký to open on the mini socket
    /// (<see cref="Tay_du_ky_s_tile_opens_on_the_mini_socket_in_both_clients"/>), and the client's
    /// packed <c>configLobby.json</c> of the release candidates (Go88 6c6370ff7, Hitclub 7c84fc633, <c>assets/_frompack/</c>).
    /// </summary>
    private static readonly Dictionary<string, (string Captured, string Packed)> Sha256 = new(StringComparer.Ordinal)
    {
        ["go88"] = ("14361144d63030893e55d9b28f8fa9c322ea25947f213d37f0fc21dadbfa197a", "0cdae5a46a8c43441eafb1d57ec61134d963546e13d9aa81af18a7f24881845a"),
        ["hitclub"] = ("84c78dbfaf5d03a5b76c539687ac3ca75839f8bcb826b1b8297051560c7542aa", "a991d3dbf07d5deedd185719e234333dc990564d65b8b207694544a95a592b16"),
    };

    /// <summary>
    /// The real tiles whose art the release lacks (tools/lobby_art_check.py on the capture and H:\clients\_build\*-1512, less the twelve
    /// frames of patch X1; its output in docs/cong/THIET-KE-SANH-DOI-B.md §2), copied by hand: the ones the client's packed lobby has a tile
    /// for (ours kept in their place), the C5 table's that it draws (ours), and the ones left out (none since X1).
    /// </summary>
    private static readonly Dictionary<string, (string[] Packed, string[] Table, string[] LeftOut)> ArtMissing = new(StringComparer.Ordinal)
    {
        ["go88"] = (["kts_9967", "chan"], [], []),
        ["hitclub"] = (["kts_9967", "chan"], [], []),
    };

    /// <summary>
    /// Each C5 scene of SCENE_BUNDLE (_bundle/GameBundleConfig.ts:11-18, both clients) and the c5Config entry its bundle reads, copied by
    /// hand: C5XocDiaLiveBigWinBuild.ts:11905, C5TaiXiuJackpotBuild.ts:11600, C5BauCua103Build.ts:9071, C5RongHoBuild.ts:11512,
    /// C5Baccarat2Build.ts:11616, C5BaccaratBuild.ts:12399, C5SicboBigWinBuild.ts:10616, C5RouletteBuild.ts:14244 (Go88's bundles; Hitclub's
    /// are the same bytes).
    /// </summary>
    private static readonly Dictionary<string, string> SceneConfigKeys = new(StringComparer.Ordinal)
    {
        ["C5XocDiaLiveBigWinBuild"] = "xocdialbw",
        ["C5TaiXiuJackpotBuild"] = "taixiujp",
        ["C5BauCua103Build"] = "bauCua",
        ["C5RongHoBuild"] = "rongHo",
        ["C5Baccarat2Build"] = "baccarat2",
        ["C5BaccaratBuild"] = "baccarat",
        ["C5SicboBigWinBuild"] = "sicboBigWin",
        ["C5RouletteBuild"] = "rouletteBigWin",
    };

    /// <summary>
    /// The <c>icon_tp_*</c> frames of each client's lobby atlas (<c>spritesLobby</c> of NewLobby.prefab), copied by hand: Go88
    /// <c>_atlas/gameIcon.plist</c>, Hitclub <c>_atlas/Hit_IconGame.plist</c>; <c>icon_tp_xocdiaBigwin_small</c> since patch X1.
    /// </summary>
    private static readonly Dictionary<string, string[]> AtlasFrames = new(StringComparer.Ordinal)
    {
        ["go88"] =
        [
            "icon_tp_baccaratLongBao_big", "icon_tp_baccaratLongBao_small", "icon_tp_rongho_big", "icon_tp_rongho_small",
            "icon_tp_xocdiaBigwin_small",
        ],
        ["hitclub"] =
        [
            "icon_tp_baccaratBigWin_big", "icon_tp_baccaratBigWin_small", "icon_tp_baccaratLongBao_big", "icon_tp_baccaratLongBao_small",
            "icon_tp_rongho_big", "icon_tp_rongho_small", "icon_tp_rouletteBigWin", "icon_tp_rouletteBigWin_small", "icon_tp_sicboBigWin_big",
            "icon_tp_sicboBigWin_small", "icon_tp_xocdiaBigwin_small",
        ],
    };

    /// <summary>
    /// The three frames of Xóc Đĩa BigWin's (321) tiles, 3.27's, which patch X1 adds to both clients' lobby atlas (VA-CLIENT.md of both
    /// portals; Go88 5ff3298b0, Hitclub 9518ed716), copied by hand from those plists.
    /// </summary>
    private static readonly string[] XocDiaBigWinFrames = ["icon_xocdia_bigwin_big", "icon_xocdia_bigwin_small", "icon_tp_xocdiaBigwin_small"];

    /// <summary>
    /// The jackpot lines whose <c>sceneName</c> the real sites send wrong, by game, the scene sent and the scene served, copied by hand from
    /// the captures (the same three on both sites, nine lines each): no release of either client has <c>DTGameScene_sd</c>, <c>g9994</c> or
    /// <c>g9999</c> — neither client's SCENE_BUNDLE has the key and neither has such a <c>.fire</c>. Each is served with its own tile's scene.
    /// </summary>
    private static readonly (string Game, string Sent, string Served)[] JackpotScenesCorrected =
    [
        ("ktf_1999", "DTGameScene_sd", "ktf1999Loading"),
        ("kts_9987", "g9994", "g9987"),
        ("kts_9999", "g9999", "g9999b"),
    ];

    /// <summary>
    /// Every scene of SCENE_BUNDLE (<c>_bundle/GameBundleConfig.ts</c>:4-156 Go88, :4-157 Hitclub), copied by hand: the same 151 keys in both
    /// clients, Hitclub's one more being <c>TestEditbox</c>, no game's. A scene outside this table is opened by cc.director alone
    /// (BundleLoader.bundleOfScene:24-26), which of the nine scenes outside the bundles can only be the lobby's own
    /// (DownloadScene, LoadingWebcc, LobbyNew, Login, LoginWebccNoWallet, MiniGameScene, PreloadDownloadScene, TestData, TestLoadAvatar):
    /// no tile and no jackpot line names one.
    /// </summary>
    private static readonly string[] SceneBundle =
    [
        "9998_VFX_Particle_BigWin", "BaCayScene", "BaccaratLive", "BauCuaBonus", "BauCuaLive", "BauCuaMini", "C5Baccarat2Build",
        "C5BaccaratBuild", "C5BauCua103Build", "C5RongHoBuild", "C5RouletteBuild", "C5SicboBigWinBuild", "C5TaiXiuJackpotBuild",
        "C5XocDiaLiveBigWinBuild", "C6_AZTEC_Game", "C6_AZTEC_Loading", "C6_CAPY_main", "CatteScene", "DaGaLive", "DaoVang",
        "DragonTigerLive", "EightGate", "EightGateTest", "GPS_FOOTBALL_Game", "GPS_FOOTBALL_Loading", "HacHong", "Keno", "KimCuong",
        "LiengScene", "LiveStream", "LiveStreamWebViewer", "Lode", "LodeST", "LongTu", "MainAviator", "MainBauCua", "MainMauBinh",
        "MainPoker", "MainXiTo", "MainXocDia", "MeoTaiLoc", "MiniPoker", "NumberGame", "PhomScene", "Plinko", "PlinkoTestCircle", "R3919",
        "R3919L", "R3932", "R3932L", "R3997", "R3997L", "R3998", "R3998L", "R7994", "R7994L", "RussianRoulette", "SBTesting",
        "SamLocRemake", "SbG1Scene", "SbLoadingPortrait", "SbLogin", "SbMainScene", "SbMainScenePortrait", "SbSplashScene", "SbTestScene",
        "SbTestScene2", "SbTestScene3", "SicboLive", "SlotFootball", "SlotTable", "SlotTayDuKy", "TLDLScene", "TLMNRemakeScene",
        "TXSTLive", "TaiXiu", "TaiXiuLive", "TamHoa", "TestDealCard", "ThanTai", "TrenDuoi", "VoMainScene", "XDLive", "XDLiveV2", "g5998P",
        "g5998twomode", "g9000", "g9000H", "g9000L", "g9000P", "g9697", "g9697-VI", "g9697H", "g9697L", "g9710", "g9710-VI", "g9710H",
        "g9710L", "g9775", "g9775-VI", "g9775H", "g9775L", "g9809", "g9809-VI", "g9809H", "g9809L", "g9831", "g9831H", "g9831L", "g9848",
        "g9848H", "g9848L", "g9906", "g9906H", "g9906L", "g9968", "g9968H", "g9968L", "g9985", "g9985H", "g9985L", "g9987", "g9987H",
        "g9987L", "g9988", "g9988-EN-USD", "g9988-TH-USD", "g9988H", "g9988H-EN-USD", "g9988H-TH-USD", "g9988L", "g9988L-EN-USD",
        "g9988L-TH-USD", "g9991", "g9991H", "g9991L", "g9998H", "g9998b", "g9998bL", "g9999H", "g9999b", "g9999bL", "ktf1999Game_1",
        "ktf1999Game_3", "ktf1999Game_4", "ktf1999Loading", "ktf1999Lobby", "ktf1999SetupLanguages", "ktf1999SetupLanguages-EN",
        "ktf1999SetupLanguages-KM", "ktf1999SetupLanguages-TH",
    ];

    /// <summary>
    /// The real lobby's tiles drawn with the other nine frames patch X1 adds (3.27's <c>TQ</c>, <c>aztec</c>, <c>batmon</c>, <c>bongdanova</c>,
    /// <c>capybara</c>, <c>coquay</c>, <c>hachong</c>, <c>longtu</c>, <c>thoquaduong</c>; Go88 2e78ac011, Hitclub d3deb9999), by tile and frame,
    /// copied by hand from the capture: tools/lobby_art_check.py found each lacking that frame alone on H:\clients\_build\*-1512. No tile uses
    /// <c>capybara</c> yet.
    /// </summary>
    private static readonly (string Id, string Frame)[] X1Tiles =
    [
        ("vgmn_88", "hachong"), ("vgmn_99", "batmon"), ("vgmn_89", "TQ"), ("vgmn_98", "coquay"), ("vgmn_203", "longtu"),
        ("kts_9697", "thoquaduong"), ("gp-slot-aztec", "aztec"), ("gps_football", "bongdanova"),
    ];

    /// <summary>
    /// Our C5 tiles each client is sent, in the lead's order (321, 327, 323, 320, 324, 328, 322, 435), less 321 and 328, whose tiles the real
    /// lobby has (321's with its own frame: <see cref="Xoc_dia_bigwin_321_is_sent_as_captured_its_frame_in_our_atlas"/>). Both draw a tile
    /// without its frame as the default tile with the name, so all six: Go88's own (LobbyViewController.ts:638-660), Hitclub's since its
    /// release of package X (patch C7b-(c), Hitclub 7800956ec, LobbyViewController.ts:413-421; before it only the four its atlas has, the
    /// tile being left empty yet clickable). The jackpot clock: Hitclub's 324 alone, where its art's "$" box
    /// is (THIET-KE-C5-DOI-B.md §2.12, e2e); Go88's 324 is a default tile with no box, so none (the lead's Q2, 15/12). All are added at the end
    /// of the Live tab.
    /// </summary>
    private static readonly Dictionary<string, (string Id, string Name, string Scene, string Icon, (int X, int Y)? Clock)[]> Tiles =
        new(StringComparer.Ordinal)
        {
            ["go88"] =
            [
                ("lctp_sicbo_77782", "Tài Xỉu Jackpot", "C5TaiXiuJackpotBuild", "", null),
                ("lctp_baucua_77784", "Bầu Cua Live", "C5BauCua103Build", "", null),
                ("lctp_dragontiger_314", "Rồng Hổ Live", "C5RongHoBuild", "icon_tp_rongho_big", null),
                ("lctp_baccarat_77778", "Baccarat BigWin", "C5Baccarat2Build", "", null),
                ("lctp_sicbo_77783", "Sicbo BigWin", "C5SicboBigWinBuild", "", null),
                ("lctp_roulette_77886", "Roulette", "C5RouletteBuild", "", null),
            ],
            ["hitclub"] =
            [
                ("lctp_sicbo_77782", "Tài Xỉu Jackpot", "C5TaiXiuJackpotBuild", "", null),
                ("lctp_baucua_77784", "Bầu Cua Live", "C5BauCua103Build", "", null),
                ("lctp_dragontiger_314", "Rồng Hổ Live", "C5RongHoBuild", "icon_tp_rongho_big", null),
                ("lctp_baccarat_77778", "Baccarat BigWin", "C5Baccarat2Build", "icon_tp_baccaratBigWin_big", (-92, -141)),
                ("lctp_sicbo_77783", "Sicbo BigWin", "C5SicboBigWinBuild", "icon_tp_sicboBigWin_big", null),
                ("lctp_roulette_77886", "Roulette", "C5RouletteBuild", "icon_tp_rouletteBigWin", null),
            ],
        };

    /// <summary>
    /// The spine each real lobby draws Volta's tile with, its animation "volta", copied by hand from the capture: one of the <c>spinesLobby</c>
    /// of its NewLobby.prefab, which the lobby looks up by name (LobbyViewController.ts Go88 :313-315, :353-364). Go88: <c>Spines/icon lobby
    /// 2/icon lobby 2.json</c> (animations XDST, batmon, daovang, hachong, plinko, sicbo, volta). Hitclub: <c>Spines/icon lobby2/icon
    /// lobby2.json</c> (baucua, md5, sicbo, tai xiu, volta, xocdia).
    /// </summary>
    private static readonly Dictionary<string, string> VoltaSpines = new(StringComparer.Ordinal)
    {
        ["go88"] = "icon lobby 2",
        ["hitclub"] = "icon lobby2",
    };

    /// <summary>The configName decides the lobby, never the portal: both portals serve both clients' configNames.</summary>
    public static TheoryData<string, string, string> PortalsPathsAndClients => new()
    {
        { "go88", "/8go88", "go88" }, { "hitclub", "/ahit", "hitclub" }, { "hitclub", "/8go88demo", "go88" }, { "go88", "/ahitdemo", "hitclub" },
    };

    [Theory]
    [MemberData(nameof(PortalsPathsAndClients))]
    public async Task Each_configName_gets_the_real_sites_tiles_one_by_one_ours_where_our_art_lacks_then_the_c5_tables_it_draws(
        string portal, string path, string client)
    {
        var lobby = await ConfigLobbyAsync(portal, path);
        var captured = Captured(client)["lobbyInfo"]!.AsArray();
        var packed = JsonNode.Parse(Embedded($"{client}.configLobby.json", Sha256[client].Packed))!["lobbyInfo"]!.AsArray();
        var served = lobby["lobbyInfo"]!.AsArray();
        var (ours, table, leftOut) = ArtMissing[client];
        var c5 = Tiles[client].ToDictionary(tile => tile.Id, StringComparer.Ordinal);

        // The real site's, in its order: as captured, ours in place of a tile we lack the art of, none for a tile left out.
        var at = 0;
        foreach (var tile in captured)
        {
            var id = (string)tile!["id"]!;
            if (leftOut.Contains(id))
            {
                continue;
            }

            var expected = ours.Contains(id) ? packed.Single(own => (string?)own!["id"] == id)!.DeepClone()
                : table.Contains(id) ? C5Tile(c5[id])
                : tile.DeepClone();
            if (expected["urlIconRemote"] is { } remote)
            {
                // Its remote icon is our copy, on the portal's own origin (GenerationBBannerTests serves it).
                expected["urlIconRemote"] = RemoteIconOf(client, (string)remote!);
            }

            Assert.True(at < served.Count, $"{client}'s lobby ends before {id}.");
            Assert.True(JsonNode.DeepEquals(expected, served[at]), $"Tile {at} is not {id} as expected: {served[at]!.ToJsonString()}");
            at++;
        }

        // Every tile of the lists was in the capture (a list of the wrong lobby would pass on nothing).
        var ids = captured.Select(tile => (string)tile!["id"]!).ToList();
        Assert.All(ours.Concat(table).Concat(leftOut), id => Assert.Contains(id, ids));
        Assert.Equal(76, captured.Count);

        // Then our C5 tables the real lobby has no tile for.
        var added = Tiles[client].Where(tile => !ids.Contains(tile.Id)).ToList();
        Assert.Equal(served.Count, at + added.Count);
        for (var i = 0; i < added.Count; i++)
        {
            Assert.True(JsonNode.DeepEquals(C5Tile(added[i]), served[at + i]), $"C5 tile {added[i].Id}: {served[at + i]!.ToJsonString()}");
        }

        foreach (var (id, _, scene, icon, _) in Tiles[client])
        {
            // The tile opens its own table: the scene's bundle reads the c5Config entry that names this page (C7a).
            Assert.Equal(id, C5GenerationBTables.All.Single(entry => entry.ConfigKey == SceneConfigKeys[scene]).PageId);
            Assert.True(
                icon.Length == 0 || AtlasFrames[client].Contains(icon, StringComparer.Ordinal),
                $"{id}'s icon \"{icon}\" is no frame of {client}'s lobby atlas, nor the default tile.");
        }
    }

    [Theory]
    [MemberData(nameof(PortalsPathsAndClients))]
    public async Task Each_configName_gets_the_real_sites_six_tabs_less_the_tiles_left_out_and_the_other_c5_tables_at_the_end_of_live(
        string portal, string path, string client)
    {
        var lobby = await ConfigLobbyAsync(portal, path);
        var real = Captured(client)["sortLobby"]!.AsObject();
        var served = lobby["sortLobby"]!.AsObject();
        var leftOut = ArtMissing[client].LeftOut;
        var ids = Captured(client)["lobbyInfo"]!.AsArray().Select(tile => (string)tile!["id"]!).ToHashSet(StringComparer.Ordinal);
        string[] added = [.. Tiles[client].Select(tile => tile.Id).Where(id => !ids.Contains(id))];
        var tiles = lobby["lobbyInfo"]!.AsArray().Select(tile => (string)tile!["id"]!).ToHashSet(StringComparer.Ordinal);

        // The six tabs initTabConfigs reads (LobbyViewController.ts Go88 :551-556), none missing, none added.
        string[] tabs = ["allGame", "gameBai", "gameHot", "khac", "live", "slots"];
        Assert.Equal(tabs, real.Select(tab => tab.Key).Order(StringComparer.Ordinal));
        Assert.Equal(tabs, served.Select(tab => tab.Key).Order(StringComparer.Ordinal));
        foreach (var tab in tabs)
        {
            List<string> expected = [.. real[tab]!.AsArray().Select(id => (string)id!).Where(id => !leftOut.Contains(id))];
            if (tab == "live")
            {
                expected = [.. expected, "line", .. added];
            }

            List<string> order = [.. served[tab]!.AsArray().Select(id => (string)id!)];
            Assert.Equal(expected, order);
            // Each names a tile the lobby has: the client would drop it (cleanInvalidEntries).
            Assert.All(order.Where(id => id != "line"), id => Assert.Contains(id, tiles));
        }

        Assert.Equal(added, served["live"]!.AsArray().TakeLast(added.Length).Select(id => (string)id!));
        Assert.Equal(6, added.Length);

        // The front of allGame, its first block, is the real one, Xóc Đĩa BigWin (321) in it on both: its tile drawn with its own frame (X1).
        List<string> First(JsonObject sort) => [.. sort["allGame"]!.AsArray().Select(id => (string)id!).TakeWhile(id => id != "line")];
        Assert.Equal(First(real).Where(id => !leftOut.Contains(id)), First(served));
        Assert.Equal(
            ["vgmn_100", "vgmn_101", "vgcg_9", "qs_txgo-101", "qs_xocdia-102", "vgmn_113", "vgmn_111", "vgmn_112", "vgmn_888", "vgmn_889", "lctp_baccarat_77779"],
            First(served).Where(id => id != "lctp_xocdia_77786"));
        Assert.Contains("lctp_xocdia_77786", First(served));
    }

    /// <summary>
    /// The jackpot table (JackpotsNode.ts:40-46): the real site's, but the lines of a game whose tile is left out — a line opens its game by
    /// the tile (JackpotItem.ts onClickItem :78-104). Hitclub's real lobby also sends a <c>mucCuocJackpots</c> of its own, which no code of the
    /// client reads: as captured.
    /// </summary>
    [Theory]
    [MemberData(nameof(PortalsPathsAndClients))]
    public async Task The_jackpot_table_is_the_real_sites_less_the_lines_of_a_game_left_out(string portal, string path, string client)
    {
        var lobby = await ConfigLobbyAsync(portal, path);
        var real = Captured(client);
        var leftOut = ArtMissing[client].LeftOut;

        var expected = real["configJackpotsNode"]!.DeepClone().AsObject();
        var removed = 0;
        foreach (var level in expected["mucCuocJackpots"]!.AsArray())
        {
            var lines = level!.AsArray();
            removed += lines.Count;
            foreach (var line in lines.Where(line => leftOut.Contains((string)line!["gameId"]!)).ToList())
            {
                lines.Remove(line);
            }

            removed -= lines.Count;
        }

        // The three lines whose scene no release of either client has are served with their own tile's; nothing else of the table changes.
        var fixes = JackpotScenesCorrected.ToDictionary(fix => fix.Game, StringComparer.Ordinal);
        var corrected = 0;
        foreach (var line in expected["mucCuocJackpots"]!.AsArray().SelectMany(level => level!.AsArray()))
        {
            if (!fixes.TryGetValue((string)line!["gameId"]!, out var fix))
            {
                continue;
            }

            Assert.Equal(fix.Sent, (string?)line["sceneName"]);
            line["sceneName"] = fix.Served;
            corrected++;
        }

        Assert.Equal(9, corrected);
        Assert.True(JsonNode.DeepEquals(expected, lobby["configJackpotsNode"]), lobby["configJackpotsNode"]!.ToJsonString());
        Assert.Equal(["1K", "5K", "10K", "100K"], expected["mucCuoc"]!.AsArray().Select(level => (string)level!));
        // None left out since patch X1. Seen: the lines of the tiles X1 draws are served — Tam Quốc's and Cò Quay Nga's (and Thỏ Ngố's at
        // Go88), once left out, and at Hitclub also the eight it kept when its own tiles stood in for vgmn_88 and vgmn_99.
        Assert.Equal(0, removed);
        Assert.Equal(
            client == "go88" ? 11 : 16,
            lobby["configJackpotsNode"]!["mucCuocJackpots"]!.AsArray()
                .SelectMany(level => level!.AsArray())
                .Count(line => X1Tiles.Any(tile => tile.Id == (string)line!["gameId"]!)));
        Assert.Equal(
            client == "go88" ? ["configJackpotsNode", "lobbyInfo", "sortLobby"] : ["configJackpotsNode", "lobbyInfo", "mucCuocJackpots", "sortLobby"],
            lobby.Select(field => field.Key));
        if (client == "hitclub")
        {
            Assert.True(JsonNode.DeepEquals(real["mucCuocJackpots"], lobby["mucCuocJackpots"]));
        }
    }

    /// <summary>
    /// Every jackpot line and every tile of a tab opens a scene the clients have. A line opened in the lobby opens its game by the tile, but
    /// a line opened while the jackpot table is shown inside a game opens its own <c>sceneName</c> (JackpotItem.ts onClickItem :78-108):
    /// cc.director.loadScene of a name no bundle and no build has leaves the loading overlay up and the name in listSceneLoading, so every
    /// later tap of that game only says "Đang tải game xin vui lòng chờ" (BaseScene.openSceneGame:486-506, BundleLoader.loadScene:91-94). So
    /// a line's scene must be its own tile's, and every scene either names must be a key of SCENE_BUNDLE.
    /// <para>
    /// The two tiles whose scene no release has — <c>kts_9967</c> (<c>g9967</c>) and <c>chan</c> (<c>ChanScene</c>) — are in no tab of either
    /// real site, so neither is shown: 9967 is in the profile's gameremove as well, and Chắn's tile is coming soon, which opens a notice and
    /// no scene (LobbyGameLaunchHandler.ts:112-115). A tile added to a tab would have to have its scene.
    /// </para>
    /// </summary>
    [Theory]
    [MemberData(nameof(PortalsPathsAndClients))]
    public async Task Every_jackpot_line_and_every_tile_of_a_tab_opens_a_scene_the_clients_have(string portal, string path, string client)
    {
        var lobby = await ConfigLobbyAsync(portal, path);
        var scenes = lobby["lobbyInfo"]!.AsArray()
            .ToDictionary(tile => (string)tile!["id"]!, tile => (string?)tile!["sceneName"], StringComparer.Ordinal);
        var bundle = SceneBundle.ToHashSet(StringComparer.Ordinal);

        var lines = 0;
        foreach (var line in lobby["configJackpotsNode"]!["mucCuocJackpots"]!.AsArray().SelectMany(level => level!.AsArray()))
        {
            var game = (string)line!["gameId"]!;
            if (line["sceneName"] is not { } scene)
            {
                // Its game is opened by the gameIdJackpot alone (onClickItem :110-150): Tài Xỉu, Bầu Cua Mini, the three mini games, Tài Xỉu Live.
                Assert.Contains(game, (string[])["vgs_100", "ktmn_5998", "vgmn_199", "vgmn_202", "vgmn_206", "qs_txgo-101"]);
                continue;
            }

            Assert.True(scenes.TryGetValue(game, out var tile), $"The jackpot line of {game} has no tile in {client}'s lobby.");
            Assert.Equal(tile, (string)scene!);
            Assert.Contains((string)scene!, bundle);
            lines++;
        }

        var shown = lobby["sortLobby"]!.AsObject()
            .SelectMany(tab => tab.Value!.AsArray().Select(id => (string)id!))
            .Where(id => id != "line")
            .ToHashSet(StringComparer.Ordinal);
        var tiles = 0;
        foreach (var (id, scene) in scenes.Where(tile => shown.Contains(tile.Key) && !string.IsNullOrEmpty(tile.Value)))
        {
            Assert.True(bundle.Contains(scene!), $"{client}'s tile {id} opens {scene}, which no SCENE_BUNDLE of the two clients has.");
            tiles++;
        }

        // The scan saw the whole table and the whole lobby: Hitclub's real site sends Hắc Hồng's and Bát Môn's four lines each, which Go88's
        // does not, and Go88's sends Thỏ Ngố's three, which Hitclub's does not; both lobbies show 64 tiles with a scene and our six C5 tables.
        Assert.Equal(client == "go88" ? 90 : 95, lines);
        Assert.Equal(70, tiles);
    }

    /// <summary>
    /// Every tile a tab shows opens a game of ours or says it is under maintenance (<c>listMaintenance</c>, which the client's
    /// checkLaunchGuards reads before it opens anything, T589/LobbyGameLaunchHandler.ts:120-123), and none does both: a game that comes takes
    /// its tile off the list in its own commit. The history's table has the tile of every game of the switch (GenBAllGamesGuardTests) but the
    /// two Live tables of the socket live, whose history has ids of its own; the Livestream tile opens the rooms of all ten. One game of ours
    /// is still under maintenance: Kho Báu Aztec 635, which the released clients cannot reach (their scene calls its maker's address until the
    /// build with AZ1 is out); it leaves <see cref="AwaitingTheirClient"/> and the list with that build.
    /// </summary>
    [Theory]
    [MemberData(nameof(PortalsPathsAndClients))]
    public async Task Every_tile_of_a_tab_opens_a_game_of_ours_or_is_under_maintenance(string portal, string path, string client)
    {
        var profile = await ProfileAsync(portal, path);
        string[] Listed(string key) => ((string)profile[key]!).Split(',');
        var shown = profile["configLobby"]!["sortLobby"]!.AsObject()
            .SelectMany(tab => tab.Value!.AsArray().Select(id => (string)id!))
            .Where(id => id != "line")
            .Except(Listed("gameremove"))
            .ToHashSet(StringComparer.Ordinal);
        var ours = SimmsJsonRest.AllGamesGames.Values.Select(game => game.ClientId)
            .Concat(["qs_txgo-101", "qs_xocdia-102", "lcvv_10011"])
            .ToHashSet(StringComparer.Ordinal);
        Assert.All(AwaitingTheirClient, id => Assert.Contains(id, ours));

        Assert.True(shown.Count == 71, $"{client}'s tabs show {shown.Count} tiles.");
        Assert.Equal(
            shown.Where(id => !ours.Contains(id) || AwaitingTheirClient.Contains(id)).Order(StringComparer.Ordinal),
            Listed("listMaintenance").Order(StringComparer.Ordinal));

        // The two the owner put there (28/12).
        Assert.Contains("sb_cockfight", Listed("listMaintenance"));
        Assert.Contains("sbt_1004", Listed("listMaintenance"));
    }

    /// <summary>The tiles of games of ours that no released client can open yet.</summary>
    private static readonly string[] AwaitingTheirClient = ["gp-slot-aztec"];

    /// <summary>
    /// Volta, 313 (V6; docs/cong/THIET-KE-VOLTA-DOI-B.md §7 V6): both real lobbies have its tile now, each drawn with a spine of its own lobby
    /// that has the animation "volta", opening VoMainScene — one tile, in every tab once.
    /// </summary>
    [Theory]
    [MemberData(nameof(PortalsPathsAndClients))]
    public async Task Each_lobby_has_the_real_sites_one_volta_tile_drawn_with_its_own_spine_in_every_tab(string portal, string path, string client)
    {
        var lobby = await ConfigLobbyAsync(portal, path);

        var volta = Assert.Single(lobby["lobbyInfo"]!.AsArray(), tile => (string?)tile!["id"] == "sb_volta")!;
        Assert.Equal(VoltaSpines[client], (string?)volta["icon"]);
        Assert.Equal("VoMainScene", (string?)volta["sceneName"]);
        Assert.Equal("NodeSpine", (string?)volta["nodeType"]);
        Assert.Equal("volta", (string?)volta["anim"]);
        foreach (var (tab, ids) in lobby["sortLobby"]!.AsObject())
        {
            Assert.Equal(1, ids!.AsArray().Count(id => (string?)id == "sb_volta"));
        }
    }

    /// <summary>
    /// The two tiles of the real lobby edited to fit the art of the release we serve, the real sites' client being 3.27 and ours 3.26
    /// (docs/cong/THIET-KE-SANH-DOI-B.md §2.1), every field written here by hand: the test above holds the served lobby to the capture, the
    /// edits in it, so an edit undone there passes there.
    /// <list type="bullet">
    /// <item><c>kts_9710</c>: 3.27's <c>icon_ndsc</c> is a mini frame (Go88 213x217, Hitclub 212x210), ours the large card with its
    /// three-line jackpot box printed on (Go88 291x439, Hitclub 276x433): a large tile with three labels, as <c>vgmn_224</c> beside it, at
    /// its place and with its defaults (tools/lobby_art_check.py flags the real one a misfit on our release).</item>
    /// <item><c>ktf_1999</c>: the real tile, its spine and animation in both releases, but its scene: <c>ktf1999Loading</c>, the one Bắn Cá
    /// 2400 opens (3.27's <c>ktf1999Loading-VI</c> is not in our release).</item>
    /// </list>
    /// </summary>
    [Theory]
    [MemberData(nameof(PortalsPathsAndClients))]
    public async Task The_two_tiles_edited_to_fit_our_art_are_sent_as_pinned(string portal, string path, string client)
    {
        var lobby = await ConfigLobbyAsync(portal, path);
        var tiles = lobby["lobbyInfo"]!.AsArray();
        JsonNode Tile(string id) => Assert.Single(tiles, tile => (string?)tile!["id"] == id)!;
        void Same(string expected, JsonNode served) =>
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), served), $"{client}: {served.ToJsonString()}");
        var go88 = client == "go88";

        Same(
            """
            {"anim":"","checkDownload":true,"comingSoon":false,"icon":"icon_ndsc","id":"kts_9710","jackPot":[{"x":X,"y":Y}],
             "jackPotDefault":["500,000","5,000,000","50,000,000"],"jackPotType":"Mini","lsc":false,"name":"Nhịp Điệu Sân Cỏ","new":false,
             "nodeType":"NodeSpriteLarge","sceneName":"g9710-VI","type":"Ktek"}
            """.Replace("X", go88 ? "-93" : "-105", StringComparison.Ordinal).Replace("Y", go88 ? "-218" : "-205", StringComparison.Ordinal),
            Tile("kts_9710"));
        Assert.True(JsonNode.DeepEquals(Tile("vgmn_224")["jackPot"], Tile("kts_9710")["jackPot"]));
        Assert.True(JsonNode.DeepEquals(Tile("vgmn_224")["jackPotDefault"], Tile("kts_9710")["jackPotDefault"]));
        Assert.Equal(["NodeSpriteLarge", "Mini"], [(string)Tile("vgmn_224")["nodeType"]!, (string)Tile("vgmn_224")["jackPotType"]!]);

        Same(
            go88
                ? """
                  {"anim":"animation_banca_xmas","checkDownload":true,"comingSoon":false,"icon":"1999_BanCa_Banner","id":"ktf_1999",
                   "jackPot":[{"x":-78,"y":-102}],"jackPotDefault":["55,000,000"],"jackPotType":"SingleLarge","lsc":false,"name":"Ban Ca",
                   "new":false,"nodeType":"NodeSpine","sceneName":"ktf1999Loading","type":"Ktek"}
                  """
                : """
                  {"anim":"animation_banca_xmas","checkDownload":true,"comingSoon":false,"icon":"1999_BanCa_Banner","id":"ktf_1999",
                   "jackPot":[{"x":-92,"y":-141}],"jackPotDefault":["55,000,000"],"jackPotType":"SingleLarge","lsc":false,"name":"Ban Ca",
                   "new":false,"nodeType":"NodeSpine","posY":-253,"sceneName":"ktf1999Loading","type":"Ktek"}
                  """,
            Tile("ktf_1999"));
    }

    /// <summary>
    /// Xóc Đĩa BigWin's tile (321) as the real site sends it, every field written here by hand: its frame, 3.27's
    /// <c>icon_xocdia_bigwin_big</c>, is in our atlas since patch X1, so no remote icon stands in for it any more (the one cut from the site's
    /// atlas, 17/12, is no longer served).
    /// </summary>
    [Theory]
    [MemberData(nameof(PortalsPathsAndClients))]
    public async Task Xoc_dia_bigwin_321_is_sent_as_captured_its_frame_in_our_atlas(string portal, string path, string client)
    {
        var lobby = await ConfigLobbyAsync(portal, path);
        var bigWin = Assert.Single(lobby["lobbyInfo"]!.AsArray(), tile => (string?)tile!["id"] == "lctp_xocdia_77786")!;
        var expected = JsonNode.Parse(
            """
            {"anim":"","checkDownload":false,"comingSoon":false,"icon":"icon_xocdia_bigwin_big","id":"lctp_xocdia_77786","live":true,"lsc":false,
             "name":"Xóc Đĩa Bigwin","new":true,"nodeType":"NodeSpriteLarge","posY":-253,"sceneName":"C5XocDiaLiveBigWinBuild","type":"None"}
            """);
        Assert.True(JsonNode.DeepEquals(expected, bigWin), $"{client}: {bigWin.ToJsonString()}");
        // Its frame is in our atlas, and the tile opens its own table (C7a).
        Assert.Contains((string)bigWin["icon"]!, XocDiaBigWinFrames);
        Assert.Contains("icon_tp_xocdiaBigwin_small", AtlasFrames[client]);
        Assert.Equal(
            "lctp_xocdia_77786", C5GenerationBTables.All.Single(entry => entry.ConfigKey == SceneConfigKeys["C5XocDiaLiveBigWinBuild"]).PageId);

        // The stand-in icon is gone: neither client's cut is served.
        await using var api = ApiHost.Create(portal: portal);
        using var http = api.CreateClient();
        foreach (var gone in new[] { "/banner/c5_xocdia_bigwin-937ed526.png", "/banner/c5_xocdia_bigwin-5f069b0e.png" })
        {
            using var response = await http.GetAsync(new Uri(gone, UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    /// <summary>
    /// Xóc Đĩa's tile and its lines of the jackpot table as the real sites have them (the owner, 2026-12-26: our 2009 has a jackpot, "Hũ
    /// Phụng"), every field written here by hand: one jackpot label (<c>jackPotType "SingleLarge"</c>: LobbyViewController.setupJackpotForIcon,
    /// Go88 6c6370ff7 :519-554, Hitclub 7c84fc633 :548-584) and its road (<c>soiCauData</c>), both fed by its lobby row of gid 9; and one
    /// line of it at each of the jackpot table's four levels, which JackpotsNode reads.
    /// </summary>
    [Theory]
    [MemberData(nameof(PortalsPathsAndClients))]
    public async Task Xoc_dia_s_tile_has_the_jackpot_label_and_the_jackpot_table_a_line_of_it_at_each_level(string portal, string path, string client)
    {
        var lobby = await ConfigLobbyAsync(portal, path);
        var go88 = client == "go88";

        var tile = Assert.Single(lobby["lobbyInfo"]!.AsArray(), tile => (string?)tile!["id"] == "vgcg_9")!;
        var expected = go88
            ? """
              {"anim":"xocdia","checkDownload":false,"comingSoon":false,"icon":"icon lobby","id":"vgcg_9","jackPot":[{"x":-80,"y":-110}],
               "jackPotDefault":["0,000,000"],"jackPotType":"SingleLarge","lsc":false,"name":"Xoc Dia","new":false,"nodeType":"NodeSpine",
               "sceneName":"MainXocDia","soiCauData":{"jackpotGameID":9,"position":{"x":0,"y":-177}},"type":"Card"}
              """
            : """
              {"anim":"xocdia","checkDownload":false,"comingSoon":false,"icon":"icon lobby2","id":"vgcg_9","jackPot":[{"x":-88,"y":-116}],
               "jackPotDefault":["0,000,000"],"jackPotType":"SingleLarge","lsc":false,"name":"Xoc Dia","new":false,"nodeType":"NodeSpine",
               "sceneName":"MainXocDia","soiCauData":{"jackpotGameID":9,"position":{"x":0,"y":-195}},"type":"Card"}
              """;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), tile), $"{client}: {tile.ToJsonString()}");

        // The table: four levels, each with one line of Xóc Đĩa's, read by gid 9.
        var levels = lobby["configJackpotsNode"]!["mucCuocJackpots"]!.AsArray();
        Assert.Equal(4, levels.Count);
        foreach (var lines in levels.Select(level => level!.AsArray()))
        {
            var line = Assert.Single(lines, line => (string?)line!["gameId"] == "vgcg_9")!;
            Assert.True(
                JsonNode.DeepEquals(
                    JsonNode.Parse("""{"gameIcon":"smallIconXocdia","gameId":"vgcg_9","gameIdJackpot":"9","gameName":"Xóc Đĩa","mucCuoc":"","sceneName":"MainXocDia"}"""),
                    line),
                $"{client}: {line.ToJsonString()}");
        }

        if (!go88)
        {
            Assert.Equal(4, lobby["mucCuocJackpots"]!.AsArray().Count(level => level!.AsArray().Any(line => (string?)line!["gameId"] == "vgcg_9")));
        }
    }

    /// <summary>
    /// Catte's tile (<c>vgcg_18</c>, our 603) as the real sites have it, and Cào Rùa's (<c>vgcg_15</c>, our 604), edited in the capture to fit
    /// our game, every field written here by hand: each opens its own scene (GameBundleConfig: CatteScene, BaCayScene), neither is coming
    /// soon, and Cào Rùa's comes right after Catte's in each of the six tabs.
    /// </summary>
    [Theory]
    [MemberData(nameof(PortalsPathsAndClients))]
    public async Task Cao_rua_s_tile_opens_its_game_after_catte_s_in_every_tab(string portal, string path, string client)
    {
        var lobby = await ConfigLobbyAsync(portal, path);
        var catte = client == "go88" ? "30Copy3" : "catte@2x";
        foreach (var (id, expected) in new[]
        {
            ("vgcg_18", $$"""
                {"anim":"","checkDownload":false,"comingSoon":false,"icon":"{{catte}}","id":"vgcg_18","jackPotType":"","lsc":false,"name":"Catte",
                 "new":false,"nodeType":"NodeSpriteMini","posYNew":94,"sceneName":"CatteScene","type":"Card"}
                """),
            ("vgcg_15", """
                {"anim":"","checkDownload":false,"comingSoon":false,"icon":"37","id":"vgcg_15","jackPotType":"","lsc":false,"name":"Cào Rùa",
                 "new":false,"nodeType":"NodeSpriteMini","sceneName":"BaCayScene","type":"Card"}
                """),
        })
        {
            var tile = Assert.Single(lobby["lobbyInfo"]!.AsArray(), tile => (string?)tile!["id"] == id)!;
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), tile), $"{client}: {tile.ToJsonString()}");
        }

        var tabs = lobby["sortLobby"]!.AsObject();
        Assert.Equal(6, tabs.Count);
        foreach (var (tab, order) in tabs)
        {
            var ids = order!.AsArray().Select(id => (string)id!).ToList();
            Assert.True(ids.IndexOf("vgcg_18") >= 0 && ids.IndexOf("vgcg_15") == ids.IndexOf("vgcg_18") + 1, $"{client}, tab {tab}");
        }
    }

    /// <summary>
    /// Tây Du Ký's tile (<c>vgs_218</c>, our 606) as each real site has it, every field written here by hand, with one edit: Hitclub's says
    /// <c>type: "Ktek"</c>, which only checks the network before it opens the scene (T589/LobbyGameLaunchHandler.ts:124-131, both clients),
    /// and the game runs on the mini socket. Both are sent <c>"Mini"</c>, which waits for that socket to be open (:145-150). <c>cayHu</c>
    /// stays false in both, as both sites have it: it is a sticker on the tile (LobbyViewController.ts:449), not the three jackpot numbers,
    /// which the tile draws from <c>jackPotDefault</c> until the 10000 frame tells them.
    /// </summary>
    [Theory]
    [MemberData(nameof(PortalsPathsAndClients))]
    public async Task Tay_du_ky_s_tile_opens_on_the_mini_socket_in_both_clients(string portal, string path, string client)
    {
        var lobby = await ConfigLobbyAsync(portal, path);
        var expected = client == "go88"
            ? """
                {"anim":"MonkeyKingWild2","cayHu":false,"checkDownload":true,"comingSoon":false,"icon":"Icongame_tayduky","id":"vgs_218",
                 "jackPot":[{"x":-93,"y":-215}],"jackPotDefault":["1,000,000","10,000,000","100,000,000"],"jackPotType":"Mini","lsc":false,
                 "name":"TayDuKy","new":false,"nodeType":"NodeSpine","posYNew":191,"sceneName":"SlotTayDuKy","type":"Mini"}
                """
            : """
                {"anim":"tayduky","cayHu":false,"checkDownload":true,"comingSoon":false,"icon":"icon lobby1","id":"vgs_218",
                 "jackPot":[{"x":-102,"y":-205}],"jackPotDefault":["1,000,000","10,000,000","100,000,000"],"jackPotType":"Mini","lsc":false,
                 "name":"TayDuKy","new":false,"nodeType":"NodeSpine","posYNew":191,"sceneName":"SlotTayDuKy","type":"Mini"}
                """;
        var tile = Assert.Single(lobby["lobbyInfo"]!.AsArray(), tile => (string?)tile!["id"] == "vgs_218")!;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), tile), $"{client}: {tile.ToJsonString()}");
    }

    [Fact]
    public void A_configName_no_generation_b_client_reads_keeps_the_empty_lobby_and_gets_no_banners()
    {
        // The original portal serves no generation-B route (GenerationBRestTests.The_original_portal_serves_none_of_the_generation_b_routes):
        // its profile is its own dialect's. Any configName but the four is an empty configLobby, the client's packed lobby kept.
        foreach (var configPath in new[] { "/swebv363.json", "/8go88x", "/AHIT", "/ahit/", "", "/" })
        {
            Assert.Equal("{}", SimmsJsonLobby.ConfigLobbyOf(configPath).ToJsonString());
            Assert.Null(SimmsJsonLobby.ClientOf(configPath));
        }

        var profile = JsonNode.Parse(SimmsJsonProfile.Build(PublicOrigin.Parse(ApiHost.Origin), "/swebv363.json", LobbyLook.Default, [], [], [], phoneByBot: false))!;
        Assert.Equal("{}", profile["configLobby"]!.ToJsonString());
        Assert.Null(profile["bannerInfo"]);
        string[] configNames = ["/8go88", "/8go88demo", "/ahit", "/ahitdemo"];
        Assert.Equal(configNames, SimmsJsonProfile.Paths);
        Assert.Equal(["go88", "go88", "hitclub", "hitclub"], configNames.Select(SimmsJsonLobby.ClientOf));
    }

    /// <summary>
    /// The lobby's announcements bar at page load (T602/BroadCast.ts onLoad :44-55, the node HeaderUi holds as nodeBroadCast): the ticker
    /// lines the admin set, in their order, ten seconds each, cycled in order. With none: an empty list and isSequence false — true there
    /// would make the client read listBroadCast[0].time at the first pushed message and fall over (setString :103-111).
    /// </summary>
    [Fact]
    public void The_announcements_bar_is_given_the_tickers_lines_at_page_load()
    {
        var origin = PublicOrigin.Parse(ApiHost.Origin);
        foreach (var path in SimmsJsonProfile.Paths.Append("/swebv363.json"))
        {
            Assert.Equal(
                """{"config":{"isSequence":false},"listBroadCast":[]}""",
                JsonNode.Parse(SimmsJsonProfile.Build(origin, path, LobbyLook.Default, [], [], [], phoneByBot: false))!["broadCastConfig"]!.ToJsonString());

            Assert.Equal(
                """{"config":{"isSequence":true},"listBroadCast":[{"text":"Maintenance at 22:00","time":10},{"text":"Welcome to LAB.EXAMPLE","time":10}]}""",
                JsonNode.Parse(SimmsJsonProfile.Build(origin, path, LobbyLook.Default, [], [], ["Maintenance at 22:00", "Welcome to LAB.EXAMPLE"], phoneByBot: false))!["broadCastConfig"]!.ToJsonString());
        }
    }

    /// <summary>
    /// The eight real tiles patch X1's other frames draw: each sent as captured (no longer left out, nor ours in its place), in every tab the
    /// real lobby puts it in, its frame the one the capture names.
    /// </summary>
    [Theory]
    [MemberData(nameof(PortalsPathsAndClients))]
    public async Task The_tiles_patch_x1_draws_are_sent_as_captured(string portal, string path, string client)
    {
        var lobby = await ConfigLobbyAsync(portal, path);
        var served = lobby["lobbyInfo"]!.AsArray();
        var real = Captured(client);
        foreach (var (id, frame) in X1Tiles)
        {
            var captured = Assert.Single(real["lobbyInfo"]!.AsArray(), tile => (string?)tile!["id"] == id)!;
            Assert.Equal(frame, (string?)captured["icon"]);
            var sent = Assert.Single(served, tile => (string?)tile!["id"] == id)!;
            Assert.True(JsonNode.DeepEquals(captured, sent), $"{client} {id}: {sent.ToJsonString()}");
            foreach (var (tab, ids) in real["sortLobby"]!.AsObject())
            {
                var inReal = ids!.AsArray().Any(entry => (string?)entry == id);
                var inServed = lobby["sortLobby"]![tab]!.AsArray().Any(entry => (string?)entry == id);
                Assert.True(inReal == inServed, $"{client} {id} in tab {tab}: real {inReal}, served {inServed}");
            }
        }
    }

    /// <summary>
    /// A remote icon of the lobby (<c>/banner/c5_longbao.png?v=3</c>) as our api serves its copy: the
    /// client's own when the folder has one, else the one both share; the query dropped.
    /// </summary>
    private static string RemoteIconOf(string client, string remote)
    {
        var image = remote.Split('?')[0]["/banner/".Length..];
        var own = Path.Combine(GenerationBBannerTests.Folder, $"{client}.{image}");
        var bytes = File.ReadAllBytes(File.Exists(own) ? own : Path.Combine(GenerationBBannerTests.Folder, image));
        return $"/banner/{Path.GetFileNameWithoutExtension(image)}-{Convert.ToHexStringLower(SHA256.HashData(bytes))[..8]}{Path.GetExtension(image)}";
    }

    private static JsonObject C5Tile((string Id, string Name, string Scene, string Icon, (int X, int Y)? Clock) tile)
    {
        var expected = new JsonObject
        {
            ["id"] = tile.Id,
            ["name"] = tile.Name,
            ["sceneName"] = tile.Scene,
            ["type"] = "None",
            ["icon"] = tile.Icon,
            ["anim"] = "",
            ["nodeType"] = "NodeSpriteLarge",
            ["new"] = false,
            ["comingSoon"] = false,
            ["lsc"] = false,
            ["checkDownload"] = true,
            ["jackPotType"] = tile.Clock is null ? "" : "SingleLarge",
        };
        if (tile.Clock is { } at)
        {
            // LobbyViewController.ts:560-574 (Hitclub): one JackPotSingleLarge label at jackPot[0]; jackPotDefault read only when coming soon,
            // unchecked — sent, empty: no number made up (THIET-KE-C5-DOI-B.md §2.12).
            expected["jackPotDefault"] = new JsonArray("");
            expected["jackPot"] = new JsonArray(new JsonObject { ["x"] = at.X, ["y"] = at.Y });
        }

        expected["live"] = true;
        return expected;
    }

    private static JsonObject Captured(string client) =>
        JsonNode.Parse(Embedded($"{client}.capturedLobby.json", Sha256[client].Captured))!.AsObject();

    private static async Task<JsonObject> ConfigLobbyAsync(string portal, string path) => (await ProfileAsync(portal, path))["configLobby"]!.AsObject();

    private static async Task<JsonObject> ProfileAsync(string portal, string path)
    {
        await using var api = ApiHost.Create(portal: portal);
        using var client = api.CreateClient();
        using var response = await client.GetAsync(new Uri($"{path}?key=1765600000000", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsByteArrayAsync(Ct))!.AsObject();
    }

    /// <summary>The API's embedded copy of a lobby, which must be the pinned bytes.</summary>
    private static byte[] Embedded(string name, string sha256)
    {
        using var stream = typeof(SimmsJsonLobby).Assembly.GetManifestResourceStream("SimmsJsonLobby." + name);
        Assert.NotNull(stream);
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        var bytes = copy.ToArray();
        Assert.Equal(sha256, Convert.ToHexStringLower(SHA256.HashData(bytes)));
        return bytes;
    }
}
