using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Platform.Infrastructure.Games.Live.Shell;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The generation-B profile's <c>configLobby</c> (C5 step C7b; docs/cong/THIET-KE-C5-DOI-B.md §2.11). The client builds its lobby from
/// the server's <c>lobbyInfo</c> and orders it by the server's <c>sortLobby</c> when they are sent, its packed lobby replaced whole
/// (LobbyViewController.ts initGameIcons and initTabConfigs: Go88 :327-331 and :546-550, Hitclub :378-382 and :577-581). So each client is
/// sent its own packed lobby, byte for byte, the C5 tables' tiles added, and Volta's (Volta V6) where its lobby packs none — chosen by the
/// configName it asks, never by the portal.
/// <para>
/// From now on the copy here IS the client's lobby: a client patch that changes the lobby changes this copy, not the client's file
/// (VA-CLIENT.md of both portals).
/// </para>
/// </summary>
internal static class SimmsJsonLobby
{
    /// <summary>The six tabs initTabConfigs reads, none of them checked: every one is sent.</summary>
    private static readonly string[] Tabs = ["allGame", "gameHot", "gameBai", "slots", "live", "khac"];

    /// <summary>The tabs whose C5 block comes right after their first block; the others have it at their end (lead, 15/12).</summary>
    private static readonly string[] TabsWithTheBlockAfterTheFirst = ["live", "allGame"];

    /// <summary>A tab's separator between two blocks of tiles.</summary>
    private const string Line = "line";

    /// <summary>
    /// The C5 tables' tiles in the lobby's order, each opening its bundle's scene (GameBundleConfig.ts SCENE_BUNDLE:11-18, both clients):
    /// the scene's bundle is downloaded and its scene opened by the lobby's common path (LobbyGameLaunchHandler.ts:93-101, 186).
    /// </summary>
    private static readonly (short GameId, string Name, string Scene)[] Tables =
    [
        (321, "Xóc Đĩa BigWin", "C5XocDiaLiveBigWinBuild"),
        (327, "Tài Xỉu Jackpot", "C5TaiXiuJackpotBuild"),
        (323, "Bầu Cua Live", "C5BauCua103Build"),
        (320, "Rồng Hổ Live", "C5RongHoBuild"),
        (324, "Baccarat BigWin", "C5Baccarat2Build"),
        (328, "Baccarat Long Bảo", "C5BaccaratBuild"),
        (322, "Sicbo BigWin", "C5SicboBigWinBuild"),
        (435, "Roulette", "C5RouletteBuild"),
    ];

    /// <param name="ConfigPaths">The configNames the client asks its profile at (SimmsJsonProfile.Paths).</param>
    /// <param name="Lobby">Its packed <c>configLobby.json</c>, an embedded resource, and its sha256.</param>
    /// <param name="Sort">Its packed <c>configSortLobby.json</c>, and its sha256.</param>
    /// <param name="Icons">The tables whose icon its lobby's atlas has (the lobby's <c>spritesLobby</c>), by gid.</param>
    /// <param name="DrawsDefaultTile">
    /// Whether its lobby draws a tile whose frame its atlas lacks as its default tile with the name (Go88's addIconDefault): if not, such a
    /// tile would be empty yet clickable, so a table without its icon gets no tile.
    /// </param>
    /// <param name="JackpotClocks">
    /// The tables whose tile shows its jackpot, by gid: where the label goes on the tile (docs/cong/THIET-KE-C5-DOI-B.md §2.12). Only 324's
    /// tile reads one (JackpotConfigManager.ts:158-161), told by the game host's 10000 (SlotFrames.LobbyKeyedJackpots).
    /// </param>
    /// <param name="VoltaSpine">
    /// The spine of its lobby (<c>spinesLobby</c>, looked up by name: LobbyViewController.ts Go88 :313-315, :353-364) that draws Volta's tile,
    /// when its packed lobby has no such tile; null when it has (docs/cong/THIET-KE-VOLTA-DOI-B.md §7 V6).
    /// </param>
    private sealed record ClientLobby(
        string[] ConfigPaths,
        string Lobby,
        string LobbySha256,
        string Sort,
        string SortSha256,
        IReadOnlyDictionary<short, string> Icons,
        bool DrawsDefaultTile,
        IReadOnlyDictionary<short, (int X, int Y)> JackpotClocks,
        string? VoltaSpine);

    /// <summary>Volta's tile (GAMEID.VOLTA: LobbyConstants.ts:71, both clients) and the Sportsbook tile it stands right before (:58).</summary>
    private const string Volta = "sb_volta";

    private const string Sportsbook = "sbt_1004";

    /// <summary>
    /// Whether the Hitclub release the players run draws the default tile with the name: the Client lane's patch C7b-(c) (iconDefault,
    /// addIconDefault, commonFont; VA-CLIENT.md of Hitclub), waiting for the next client package. True in the commit that goes out with the
    /// owner's release of that build, never before: 321, 327 and 323 then join, and the running release would draw them empty yet clickable.
    /// </summary>
    private const bool HitclubReleaseDrawsDefaultTile = false;

    /// <summary>
    /// Both clients' lobbies, from the release candidates (Go88 6c6370ff7, Hitclub 7c84fc633; the same bytes as the releases the portals
    /// serve, Go88 41bdc9a86 and Hitclub a4589828e: their configLobby_3b7c5b6e.json and configSortLobby_636ead77.json, the portal lead,
    /// 15/12). Go88 keeps its two icons and six default tiles: the other three frames exist only in game_chung's atlas, Hitclub's style and
    /// 38 px narrower, so its lobby atlas gets none of them (the Client lane, 15/12).
    /// </summary>
    private static readonly ClientLobby[] Clients =
    [
        new(
            ["/8go88", "/8go88demo"],
            "go88.configLobby.json",
            "0cdae5a46a8c43441eafb1d57ec61134d963546e13d9aa81af18a7f24881845a",
            "go88.configSortLobby.json",
            "50f26dc2483436430405f2cede91c02124bc143dbe7527fa33c90c3288b5989c",
            // _atlas/gameIcon.plist: the other six are drawn as its default tile (LobbyViewController.ts:638-660).
            new Dictionary<short, string> { [320] = "icon_tp_rongho_big", [328] = "icon_tp_baccaratLongBao_big" },
            DrawsDefaultTile: true,
            // None: 324 is a default tile here, with no "$" box — a bare number sits on its frame. A clock waits for Go88-style art (lead, Q2).
            JackpotClocks: new Dictionary<short, (int X, int Y)>(),
            // Spines/icon lobby 2/icon lobby 2.json, in NewLobby.prefab's spinesLobby of the candidate and of the release, its animation
            // "volta" among its seven.
            VoltaSpine: "icon lobby 2"),
        new(
            ["/ahit", "/ahitdemo"],
            "hitclub.configLobby.json",
            "a991d3dbf07d5deedd185719e234333dc990564d65b8b207694544a95a592b16",
            "hitclub.configSortLobby.json",
            "dc01951623f12da8d5945251549386e4d5d9a23057a8cbe766c0aff7f13e427b",
            // _atlas/Hit_IconGame.plist; without a frame the tile's sprite is left empty (LobbyViewController.ts:400-403).
            new Dictionary<short, string>
            {
                [320] = "icon_tp_rongho_big",
                [324] = "icon_tp_baccaratBigWin_big",
                [328] = "icon_tp_baccaratLongBao_big",
                [322] = "icon_tp_sicboBigWin_big",
                [435] = "icon_tp_rouletteBigWin",
            },
            DrawsDefaultTile: HitclubReleaseDrawsDefaultTile,
            // icon_tp_baccaratBigWin_big has its "$" box at the bottom: the packed kts_9985's place puts the label in it (e2e, §2.12).
            JackpotClocks: new Dictionary<short, (int X, int Y)> { [324] = (-92, -141) },
            // Its packed lobby has Volta's tile, in every tab.
            VoltaSpine: null),
    ];

    /// <summary>
    /// The <c>configLobby</c> of the client that asks its profile at <paramref name="configPath"/>; for any other configName the empty object
    /// the profile sent before C7b (the client then keeps its packed lobby).
    /// </summary>
    public static JsonObject ConfigLobbyOf(string configPath)
    {
        ArgumentNullException.ThrowIfNull(configPath);
        return Array.Find(Clients, client => client.ConfigPaths.Contains(configPath, StringComparer.Ordinal)) is { } found
            ? Build(found)
            : new JsonObject();
    }

    private static JsonObject Build(ClientLobby client)
    {
        // The packed file is {"lobbyInfo": [...]}: kept whole, every tile as it is, the C5 tiles after them.
        var lobby = JsonNode.Parse(Read(client.Lobby, client.LobbySha256))!.AsObject();
        var tiles = lobby["lobbyInfo"]!.AsArray();
        var shown = Tables.Where(table => client.Icons.ContainsKey(table.GameId) || client.DrawsDefaultTile).ToList();
        foreach (var (gameId, name, scene) in shown)
        {
            tiles.Add(TileOf(
                PageIdOf(gameId),
                name,
                scene,
                client.Icons.GetValueOrDefault(gameId, ""),
                client.JackpotClocks.TryGetValue(gameId, out var clock) ? clock : null));
        }

        if (client.VoltaSpine is { } spine)
        {
            tiles.Add(VoltaTileOf(spine));
        }

        var sort = JsonNode.Parse(Read(client.Sort, client.SortSha256))!.AsObject();
        var block = shown.Select(table => PageIdOf(table.GameId)).ToList();
        foreach (var tab in Tabs)
        {
            var ids = sort[tab]?.AsArray() ?? throw new InvalidOperationException($"The packed lobby order {client.Sort} has no tab {tab}.");
            if (client.VoltaSpine is not null)
            {
                // Right before Sportsbook, as Hitclub packs it in four of its six tabs.
                var sportsbook = ids.Select(id => (string?)id).ToList().IndexOf(Sportsbook);
                ids.Insert(
                    sportsbook >= 0 ? sportsbook : throw new InvalidOperationException($"The packed lobby order {client.Sort} has no {Sportsbook} in its tab {tab}."),
                    Volta);
            }

            var firstLine = ids.Select(id => (string?)id).ToList().IndexOf(Line);
            if (TabsWithTheBlockAfterTheFirst.Contains(tab) && firstLine >= 0)
            {
                var at = firstLine + 1;
                foreach (var id in block)
                {
                    ids.Insert(at++, id);
                }

                ids.Insert(at, Line);
            }
            else
            {
                ids.Add(Line);
                foreach (var id in block)
                {
                    ids.Add(id);
                }
            }
        }

        lobby["sortLobby"] = sort;
        return lobby;
    }

    /// <summary>
    /// A C5 table's tile, its fields as the packed tiles spell them: a large sprite tile ("NodeSpriteLarge") of the lobby's atlas, an empty
    /// icon the client's default; "None", the network check alone (LobbyGameLaunchHandler.ts:124); the "Live" badge (LobbyViewController.ts
    /// Go88 :401, Hitclub :430); checkDownload read by native builds alone (BaseScene.ts:524).
    /// <para>
    /// With a <paramref name="jackpotClock"/>, the tile's jackpot label: "SingleLarge" puts the lobby's JackPotSingleLarge there
    /// (LobbyViewController.ts Go88 :529-545, Hitclub :560-574), its fields in the packed tiles' order; <c>jackPotDefault</c> is read only for
    /// a tile coming soon, unchecked, so it is sent all the same — empty, no number made up. Until the game host tells a number the label
    /// shows the prefab's own "50,000,000", as a packed tile not yet told (the lead's Q1, 15/12).
    /// </para>
    /// </summary>
    private static JsonObject TileOf(string pageId, string name, string scene, string icon, (int X, int Y)? jackpotClock)
    {
        var tile = new JsonObject
        {
            ["id"] = pageId,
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
            ["jackPotType"] = jackpotClock is null ? "" : "SingleLarge",
        };
        if (jackpotClock is { } at)
        {
            tile["jackPotDefault"] = new JsonArray(JsonValue.Create(""));
            tile["jackPot"] = new JsonArray(new JsonObject { ["x"] = at.X, ["y"] = at.Y });
        }

        tile["live"] = true;
        return tile;
    }

    /// <summary>
    /// Volta's tile where the packed lobby has none: Hitclub's packed tile (its configLobby.json, the tile <c>sb_volta</c>), field for field,
    /// drawn with this lobby's own <paramref name="spine"/>. Its animation "volta" is the one Hitclub's names; the tile opens VoMainScene, the
    /// bundle "vo" (GameBundleConfig.ts:86), after the network check alone ("None", LobbyGameLaunchHandler.ts:124-132). Neither lobby reads
    /// <c>posYBonus</c>: kept as packed.
    /// </summary>
    private static JsonObject VoltaTileOf(string spine) => new()
    {
        ["id"] = Volta,
        ["name"] = "Volta",
        ["sceneName"] = "VoMainScene",
        ["type"] = "None",
        ["icon"] = spine,
        ["anim"] = "volta",
        ["nodeType"] = "NodeSpine",
        ["new"] = false,
        ["comingSoon"] = false,
        ["lsc"] = false,
        ["live"] = false,
        ["checkDownload"] = false,
        ["jackPotType"] = "",
        ["posYBonus"] = 40,
    };

    private static string PageIdOf(short gameId) => C5GenerationBTables.All.Single(table => table.GameId == gameId).PageId;

    /// <summary>The embedded copy, refused if it is not the client's bytes: a hand edit of the copy stops the api at its start.</summary>
    private static byte[] Read(string name, string sha256)
    {
        using var stream = typeof(SimmsJsonLobby).Assembly.GetManifestResourceStream("SimmsJsonLobby." + name)
            ?? throw new InvalidOperationException($"The packed lobby {name} is not embedded.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        var bytes = copy.ToArray();
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        return hash == sha256 ? bytes : throw new InvalidOperationException($"The packed lobby {name} is not the client's: its sha256 is {hash}.");
    }
}
