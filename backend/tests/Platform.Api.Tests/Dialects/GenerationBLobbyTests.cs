using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Platform.Api.Dialects.SimmsJson;
using Platform.Infrastructure.Games.Live.Shell;
using Platform.Infrastructure.Hosting;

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
    /// The sha256 of each client's lobbies the API embeds: the real site's <c>configLobby</c> as captured on 16/12 (<c>capturedLobby.json</c>)
    /// and the client's packed <c>configLobby.json</c> of the release candidates (Go88 6c6370ff7, Hitclub 7c84fc633, <c>assets/_frompack/</c>).
    /// </summary>
    private static readonly Dictionary<string, (string Captured, string Packed)> Sha256 = new(StringComparer.Ordinal)
    {
        ["go88"] = ("05a65bed41c198c090c990780c2c4e6574c3ff1907e8e14baa77716ee77918ab", "0cdae5a46a8c43441eafb1d57ec61134d963546e13d9aa81af18a7f24881845a"),
        ["hitclub"] = ("a3e3ebd4ffd0d51f5155e9b8d8536567aa4a814079bbd30bc3c8c37bb5f307bb", "a991d3dbf07d5deedd185719e234333dc990564d65b8b207694544a95a592b16"),
    };

    /// <summary>
    /// The real tiles whose art the release lacks (tools/lobby_art_check.py on the capture and H:\clients\_build\*-1512; its output in
    /// docs/cong/THIET-KE-SANH-DOI-B.md §2), copied by hand: the ones the client's packed lobby has a tile for (ours kept in their place), the
    /// C5 table's that it draws (ours), and the ones left out.
    /// </summary>
    private static readonly Dictionary<string, (string[] Packed, string[] Table, string[] LeftOut)> ArtMissing = new(StringComparer.Ordinal)
    {
        ["go88"] = (
            ["kts_9967", "ktf_1999", "chan"],
            ["lctp_xocdia_77786"],
            ["vgmn_88", "vgmn_99", "vgmn_89", "vgmn_98", "vgmn_203", "kts_9697", "gp-slot-aztec", "gps_football"]),
        ["hitclub"] = (
            ["kts_9967", "ktf_1999", "vgcg_15", "chan", "vgmn_88", "vgmn_99"],
            [],
            ["kts_9697", "vgmn_98", "vgmn_89", "vgmn_203", "gp-slot-aztec", "gps_football", "lctp_xocdia_77786"]),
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
    /// <c>_atlas/gameIcon.plist</c>, Hitclub <c>_atlas/Hit_IconGame.plist</c>.
    /// </summary>
    private static readonly Dictionary<string, string[]> AtlasFrames = new(StringComparer.Ordinal)
    {
        ["go88"] = ["icon_tp_baccaratLongBao_big", "icon_tp_baccaratLongBao_small", "icon_tp_rongho_big", "icon_tp_rongho_small"],
        ["hitclub"] =
        [
            "icon_tp_baccaratBigWin_big", "icon_tp_baccaratBigWin_small", "icon_tp_baccaratLongBao_big", "icon_tp_baccaratLongBao_small",
            "icon_tp_rongho_big", "icon_tp_rongho_small", "icon_tp_rouletteBigWin", "icon_tp_rouletteBigWin_small", "icon_tp_sicboBigWin_big",
            "icon_tp_sicboBigWin_small",
        ],
    };

    /// <summary>
    /// Our C5 tiles each client is sent, in the lead's order (321, 327, 323, 320, 324, 328, 322, 435), less 328, whose tile the real lobby has
    /// with its art. Go88 draws a tile without its frame as its default tile with the name (LobbyViewController.ts:638-660), so all seven;
    /// Hitclub would leave it empty yet clickable (:400-403), so only the four its atlas has (C7b, choice (b)). The jackpot clock: Hitclub's
    /// 324 alone, where its art's "$" box is (THIET-KE-C5-DOI-B.md §2.12, e2e); Go88's 324 is a default tile with no box, so none (the lead's
    /// Q2, 15/12). Go88's 321 stands in the real tile's place; the others are added at the end of the Live tab.
    /// </summary>
    private static readonly Dictionary<string, (string Id, string Name, string Scene, string Icon, (int X, int Y)? Clock)[]> Tiles =
        new(StringComparer.Ordinal)
        {
            ["go88"] =
            [
                ("lctp_xocdia_77786", "Xóc Đĩa BigWin", "C5XocDiaLiveBigWinBuild", "", null),
                ("lctp_sicbo_77782", "Tài Xỉu Jackpot", "C5TaiXiuJackpotBuild", "", null),
                ("lctp_baucua_77784", "Bầu Cua Live", "C5BauCua103Build", "", null),
                ("lctp_dragontiger_314", "Rồng Hổ Live", "C5RongHoBuild", "icon_tp_rongho_big", null),
                ("lctp_baccarat_77778", "Baccarat BigWin", "C5Baccarat2Build", "", null),
                ("lctp_sicbo_77783", "Sicbo BigWin", "C5SicboBigWinBuild", "", null),
                ("lctp_roulette_77886", "Roulette", "C5RouletteBuild", "", null),
            ],
            ["hitclub"] =
            [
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
            if (expected["urlIconRemote"] is not null)
            {
                // Its remote icon is our copy, on the portal's own origin (GenerationBBannerTests serves it).
                expected["urlIconRemote"] = RemoteIcon;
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
                icon.Length == 0 ? client == "go88" : AtlasFrames[client].Contains(icon, StringComparer.Ordinal),
                $"{id}'s icon \"{icon}\" is no frame of {client}'s lobby atlas.");
        }

        // Bắn Cá's tile, the Phương ngữ lane's (IBanCaDialect): every field as the client packs it — the real one opens a scene our release
        // does not have (ktf1999Loading-VI).
        var fish = served.Single(tile => (string?)tile!["id"] == "ktf_1999")!;
        Assert.Equal("ktf1999Loading", (string?)fish["sceneName"]);
        Assert.Equal("Ktek", (string?)fish["type"]);
        Assert.Equal(client == "go88" ? "33" : "1999_BanCa_Banner", (string?)fish["icon"]);
        Assert.Equal(client == "go88" ? "" : "animation_banca_xmas", (string?)fish["anim"]);
        Assert.Equal(client == "go88" ? "NodeSpriteLarge" : "NodeSpine", (string?)fish["nodeType"]);
        Assert.Equal(1, packed.Count(tile => (string?)tile!["id"] == "ktf_1999"));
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
        Assert.Equal(client == "go88" ? 6 : 4, added.Length);

        // The front of allGame, its first block, is the real one — but for a tile left out (Hitclub's 321 until its release draws the
        // default tile).
        List<string> First(JsonObject sort) => [.. sort["allGame"]!.AsArray().Select(id => (string)id!).TakeWhile(id => id != "line")];
        Assert.Equal(First(real).Where(id => !leftOut.Contains(id)), First(served));
        Assert.Equal(
            ["vgmn_100", "vgmn_101", "vgcg_9", "qs_txgo-101", "qs_xocdia-102", "vgmn_113", "vgmn_111", "vgmn_112", "vgmn_888", "vgmn_889", "lctp_baccarat_77779"],
            First(served).Where(id => id != "lctp_xocdia_77786"));
        Assert.Equal(client == "go88", First(served).Contains("lctp_xocdia_77786"));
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

        Assert.True(JsonNode.DeepEquals(expected, lobby["configJackpotsNode"]), lobby["configJackpotsNode"]!.ToJsonString());
        Assert.Equal(["1K", "5K", "10K", "100K"], expected["mucCuoc"]!.AsArray().Select(level => (string)level!));
        // Seen: Tam Quốc and Cò Quay Nga (and Thỏ Ngố at Go88) have lines in the real table, at every level they are left out of.
        Assert.Equal(client == "go88" ? 11 : 8, removed);
        Assert.Equal(
            client == "go88" ? ["configJackpotsNode", "lobbyInfo", "sortLobby"] : ["configJackpotsNode", "lobbyInfo", "mucCuocJackpots", "sortLobby"],
            lobby.Select(field => field.Key));
        if (client == "hitclub")
        {
            Assert.True(JsonNode.DeepEquals(real["mucCuocJackpots"], lobby["mucCuocJackpots"]));
        }
    }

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

        var profile = JsonNode.Parse(SimmsJsonProfile.Build(PublicOrigin.Parse(ApiHost.Origin), "/swebv363.json"))!;
        Assert.Equal("{}", profile["configLobby"]!.ToJsonString());
        Assert.Null(profile["bannerInfo"]);
        string[] configNames = ["/8go88", "/8go88demo", "/ahit", "/ahitdemo"];
        Assert.Equal(configNames, SimmsJsonProfile.Paths);
        Assert.Equal(["go88", "go88", "hitclub", "hitclub"], configNames.Select(SimmsJsonLobby.ClientOf));
    }

    /// <summary>The real lobby's remote icon of Baccarat Long Bảo (<c>/banner/c5_longbao.png?v=3</c>), as our api serves its copy.</summary>
    private static string RemoteIcon =>
        "/banner/c5_longbao-" + Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(GenerationBBannerTests.Folder, "c5_longbao.png"))))[..8] + ".png";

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

    private static async Task<JsonObject> ConfigLobbyAsync(string portal, string path)
    {
        await using var api = ApiHost.Create(portal: portal);
        using var client = api.CreateClient();
        using var response = await client.GetAsync(new Uri($"{path}?key=1765600000000", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsByteArrayAsync(Ct))!["configLobby"]!.AsObject();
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
