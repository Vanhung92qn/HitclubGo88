using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Platform.Api.Dialects.SimmsJson;
using Platform.Infrastructure.Games.Live.Shell;
using Platform.Infrastructure.Hosting;

namespace Platform.Api.Tests.Dialects;

/// <summary>
/// The generation-B profile's lobby (C5 step C7b; docs/cong/THIET-KE-C5-DOI-B.md §2.11). The client's lobby is the server's
/// <c>configLobby.lobbyInfo</c> and <c>sortLobby</c> when they are sent, its packed lobby replaced whole (LobbyViewController.ts
/// initGameIcons and initTabConfigs: Go88 :327-331 and :546-550, Hitclub :378-382 and :577-581): every packed tile and tab must come
/// through as the client packs it, the C5 tables' tiles added where the lead placed them, each opening its own table's bundle.
/// </summary>
public sealed class GenerationBLobbyTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The sha256 of each client's packed <c>configLobby.json</c> and <c>configSortLobby.json</c> in the release candidates (Go88 6c6370ff7,
    /// Hitclub 7c84fc633, <c>assets/_frompack/</c>; the same bytes as the releases running on 15/12): the copies the API embeds are those.
    /// </summary>
    private static readonly Dictionary<string, (string Lobby, string Sort)> Packed = new(StringComparer.Ordinal)
    {
        ["go88"] = ("0cdae5a46a8c43441eafb1d57ec61134d963546e13d9aa81af18a7f24881845a", "50f26dc2483436430405f2cede91c02124bc143dbe7527fa33c90c3288b5989c"),
        ["hitclub"] = ("a991d3dbf07d5deedd185719e234333dc990564d65b8b207694544a95a592b16", "dc01951623f12da8d5945251549386e4d5d9a23057a8cbe766c0aff7f13e427b"),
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
    /// The C5 tiles each client is sent, in the lead's order (321, 327, 323, 320, 324, 328, 322, 435). Go88 draws a tile without its frame as
    /// its default tile with the name (LobbyViewController.ts:638-660), so all eight; Hitclub would leave it empty yet clickable (:400-403), so
    /// only the five its atlas has (§2.11, choice (b)). The jackpot clock: Hitclub's 324 alone, where its art's "$" box is (§2.12, e2e);
    /// Go88's 324 is a default tile with no box, so none (the lead's Q2, 15/12).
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
                ("lctp_baccarat_77779", "Baccarat Long Bảo", "C5BaccaratBuild", "icon_tp_baccaratLongBao_big", null),
                ("lctp_sicbo_77783", "Sicbo BigWin", "C5SicboBigWinBuild", "", null),
                ("lctp_roulette_77886", "Roulette", "C5RouletteBuild", "", null),
            ],
            ["hitclub"] =
            [
                ("lctp_dragontiger_314", "Rồng Hổ Live", "C5RongHoBuild", "icon_tp_rongho_big", null),
                ("lctp_baccarat_77778", "Baccarat BigWin", "C5Baccarat2Build", "icon_tp_baccaratBigWin_big", (-92, -141)),
                ("lctp_baccarat_77779", "Baccarat Long Bảo", "C5BaccaratBuild", "icon_tp_baccaratLongBao_big", null),
                ("lctp_sicbo_77783", "Sicbo BigWin", "C5SicboBigWinBuild", "icon_tp_sicboBigWin_big", null),
                ("lctp_roulette_77886", "Roulette", "C5RouletteBuild", "icon_tp_rouletteBigWin", null),
            ],
        };

    /// <summary>
    /// The spine each lobby draws Volta's tile with (Volta V6; docs/cong/THIET-KE-VOLTA-DOI-B.md §7 V6), copied by hand: one of the
    /// <c>spinesLobby</c> of its NewLobby.prefab, which the lobby looks up by name (LobbyViewController.ts Go88 :313-315, :353-364), with the
    /// animation "volta". Go88: <c>Spines/icon lobby 2/icon lobby 2.json</c> (uuid b0115bb9, in the candidate's and the release's
    /// spinesLobby; animations XDST, batmon, daovang, hachong, plinko, sicbo, volta). Hitclub: <c>Spines/icon lobby2/icon lobby2.json</c>
    /// (baucua, md5, sicbo, tai xiu, volta, xocdia), the one its packed tile names.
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
    public async Task Each_configName_gets_its_clients_packed_tiles_one_by_one_then_the_c5_tables_it_can_draw(string portal, string path, string client)
    {
        var lobby = await ConfigLobbyAsync(portal, path);
        var packed = JsonNode.Parse(Embedded($"{client}.configLobby.json", Packed[client].Lobby))!["lobbyInfo"]!.AsArray();
        var served = lobby["lobbyInfo"]!.AsArray();

        // Then Volta's, where the packed lobby has none (Go88): its own test's.
        Assert.Equal(packed.Count + Tiles[client].Length + (client == "go88" ? 1 : 0), served.Count);
        for (var i = 0; i < packed.Count; i++)
        {
            Assert.True(JsonNode.DeepEquals(packed[i], served[i]), $"Tile {i} is not the packed {packed[i]!["id"]}: {served[i]!.ToJsonString()}");
        }

        // Bắn Cá's tile, the Phương ngữ lane's (IBanCaDialect): every field as the client packs it.
        var fish = served.Single(tile => (string?)tile!["id"] == "ktf_1999")!;
        Assert.Equal("ktf1999Loading", (string?)fish["sceneName"]);
        Assert.Equal("Ktek", (string?)fish["type"]);
        Assert.Equal(client == "go88" ? "33" : "1999_BanCa_Banner", (string?)fish["icon"]);
        Assert.Equal(client == "go88" ? "" : "animation_banca_xmas", (string?)fish["anim"]);
        Assert.Equal(client == "go88" ? "NodeSpriteLarge" : "NodeSpine", (string?)fish["nodeType"]);
        Assert.Equal(1, packed.Count(tile => (string?)tile!["id"] == "ktf_1999"));

        var tables = served.Skip(packed.Count).Take(Tiles[client].Length).ToList();
        Assert.Equal(Tiles[client].Length, tables.Count);
        for (var i = 0; i < tables.Count; i++)
        {
            var (id, name, scene, icon, clock) = Tiles[client][i];
            var expected = new JsonObject
            {
                ["id"] = id,
                ["name"] = name,
                ["sceneName"] = scene,
                ["type"] = "None",
                ["icon"] = icon,
                ["anim"] = "",
                ["nodeType"] = "NodeSpriteLarge",
                ["new"] = false,
                ["comingSoon"] = false,
                ["lsc"] = false,
                ["checkDownload"] = true,
                ["jackPotType"] = clock is null ? "" : "SingleLarge",
                ["live"] = true,
            };
            if (clock is { } at)
            {
                // LobbyViewController.ts:560-574 (Hitclub): one JackPotSingleLarge label at jackPot[0]; jackPotDefault read only when coming
                // soon, unchecked — sent, empty: no number made up (§2.12).
                expected["jackPotDefault"] = new JsonArray("");
                expected["jackPot"] = new JsonArray(new JsonObject { ["x"] = at.X, ["y"] = at.Y });
            }

            Assert.True(JsonNode.DeepEquals(expected, tables[i]), $"C5 tile {i}: {tables[i]!.ToJsonString()}");

            // The tile opens its own table: the scene's bundle reads the c5Config entry that names this page (C7a).
            Assert.Equal(id, C5GenerationBTables.All.Single(table => table.ConfigKey == SceneConfigKeys[scene]).PageId);
            Assert.True(
                icon.Length == 0 ? client == "go88" : AtlasFrames[client].Contains(icon, StringComparer.Ordinal),
                $"{id}'s icon \"{icon}\" is no frame of {client}'s lobby atlas.");
        }
    }

    [Theory]
    [MemberData(nameof(PortalsPathsAndClients))]
    public async Task Each_configName_gets_its_clients_six_tabs_with_the_c5_block_where_the_lead_placed_it(string portal, string path, string client)
    {
        var lobby = await ConfigLobbyAsync(portal, path);
        var packed = JsonNode.Parse(Embedded($"{client}.configSortLobby.json", Packed[client].Sort))!.AsObject();
        var packedTiles = JsonNode.Parse(Embedded($"{client}.configLobby.json", Packed[client].Lobby))!["lobbyInfo"]!.AsArray();
        var liveTiles = packedTiles.Where(tile => (bool?)tile!["live"] == true).Select(tile => (string)tile!["id"]!).ToHashSet(StringComparer.Ordinal);
        var served = lobby["sortLobby"]!.AsObject();
        string[] block = [.. Tiles[client].Select(tile => tile.Id)];

        // The six tabs initTabConfigs reads (LobbyViewController.ts Go88 :551-556), none missing, none added.
        string[] tabs = ["allGame", "gameBai", "gameHot", "khac", "live", "slots"];
        Assert.Equal(tabs, packed.Select(tab => tab.Key).Order(StringComparer.Ordinal));
        Assert.Equal(tabs, served.Select(tab => tab.Key).Order(StringComparer.Ordinal));
        foreach (var tab in tabs)
        {
            List<string> before = [.. packed[tab]!.AsArray().Select(id => (string)id!)];
            if (client == "go88")
            {
                // Volta's tile, which Go88's lobby does not pack, right before Sportsbook's (Volta V6), as Hitclub packs it in four tabs.
                Assert.DoesNotContain("sb_volta", before);
                var sportsbook = before.IndexOf("sbt_1004");
                Assert.True(sportsbook >= 0, $"{client}'s {tab} tab has no Sportsbook tile.");
                before.Insert(sportsbook, "sb_volta");
            }

            List<string> expected;
            if (tab is "live" or "allGame")
            {
                // Right after the tab's first block, which is its Live block in both clients: it holds a Live tile.
                var firstLine = before.IndexOf("line");
                Assert.True(firstLine > 0, $"{client}'s {tab} tab has no first block.");
                Assert.Contains(before.Take(firstLine), liveTiles.Contains);
                expected = [.. before.Take(firstLine + 1), .. block, "line", .. before.Skip(firstLine + 1)];
            }
            else
            {
                expected = [.. before, "line", .. block];
            }

            Assert.Equal(expected, served[tab]!.AsArray().Select(id => (string)id!));
        }
    }

    /// <summary>
    /// Volta, 313 (V6; docs/cong/THIET-KE-VOLTA-DOI-B.md §7 V6): Hitclub packs its tile, Go88 does not. Each lobby gets exactly one, opening
    /// VoMainScene with a spine of its own lobby that has the animation "volta" — Go88's is Hitclub's packed tile, field for field, but for its
    /// spine — and in each tab one place, Go88's right before Sportsbook.
    /// </summary>
    [Theory]
    [MemberData(nameof(PortalsPathsAndClients))]
    public async Task Each_lobby_gets_one_volta_tile_drawn_with_its_own_spine_go88_s_before_sportsbook_in_every_tab(string portal, string path, string client)
    {
        var lobby = await ConfigLobbyAsync(portal, path);
        var packed = JsonNode.Parse(Embedded("hitclub.configLobby.json", Packed["hitclub"].Lobby))!["lobbyInfo"]!.AsArray();
        var hitclubs = packed.Single(tile => (string?)tile!["id"] == "sb_volta")!;

        var volta = Assert.Single(lobby["lobbyInfo"]!.AsArray(), tile => (string?)tile!["id"] == "sb_volta")!;
        var expected = hitclubs.DeepClone().AsObject();
        expected["icon"] = VoltaSpines[client];
        Assert.True(JsonNode.DeepEquals(expected, volta), $"{client}'s Volta tile: {volta.ToJsonString()}");
        Assert.Equal("VoMainScene", (string?)volta["sceneName"]);
        Assert.Equal("NodeSpine", (string?)volta["nodeType"]);
        Assert.Equal("volta", (string?)volta["anim"]);

        var sort = lobby["sortLobby"]!.AsObject();
        Assert.Equal(6, sort.Count);
        foreach (var (tab, ids) in sort)
        {
            List<string> order = [.. ids!.AsArray().Select(id => (string)id!)];
            var at = order.IndexOf("sb_volta");
            Assert.True(at >= 0 && order.LastIndexOf("sb_volta") == at, $"{client}'s {tab} tab has Volta's tile {order.Count(id => id == "sb_volta")} times.");
            if (client == "go88")
            {
                Assert.Equal("sbt_1004", order[at + 1]);
            }
        }
    }

    [Fact]
    public void A_configName_no_generation_b_client_reads_keeps_the_empty_lobby()
    {
        // The original portal serves no generation-B route (GenerationBRestTests.The_original_portal_serves_none_of_the_generation_b_routes):
        // its profile is its own dialect's. Any configName but the four is an empty configLobby, the client's packed lobby kept.
        foreach (var configPath in new[] { "/swebv363.json", "/8go88x", "/AHIT", "/ahit/", "", "/" })
        {
            Assert.Equal("{}", SimmsJsonLobby.ConfigLobbyOf(configPath).ToJsonString());
        }

        var profile = JsonNode.Parse(SimmsJsonProfile.Build(PublicOrigin.Parse(ApiHost.Origin), "/swebv363.json"))!;
        Assert.Equal("{}", profile["configLobby"]!.ToJsonString());
        string[] configNames = ["/8go88", "/8go88demo", "/ahit", "/ahitdemo"];
        Assert.Equal(configNames, SimmsJsonProfile.Paths);
    }

    private static async Task<JsonObject> ConfigLobbyAsync(string portal, string path)
    {
        await using var api = ApiHost.Create(portal: portal);
        using var client = api.CreateClient();
        using var response = await client.GetAsync(new Uri($"{path}?key=1765600000000", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsByteArrayAsync(Ct))!["configLobby"]!.AsObject();
    }

    /// <summary>The API's embedded copy of a packed file, which must be the client's bytes.</summary>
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
