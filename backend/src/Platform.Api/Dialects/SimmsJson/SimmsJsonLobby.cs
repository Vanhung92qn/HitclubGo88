using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Platform.Infrastructure.Games.Live.Shell;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The generation-B profile's <c>configLobby</c> (docs/cong/THIET-KE-SANH-DOI-B.md; before it C5 step C7b, docs/cong/THIET-KE-C5-DOI-B.md
/// §2.11). The client builds its lobby from the server's <c>lobbyInfo</c> and orders it by the server's <c>sortLobby</c> when they are sent,
/// its packed lobby replaced whole (LobbyViewController.ts initGameIcons and initTabConfigs: Go88 :327-331 and :546-550, Hitclub :378-382
/// and :577-581); JackpotsNode reads <c>configJackpotsNode</c> the same way (JackpotsNode.ts:40-46). So each client is sent the lobby the
/// real site of its brand sends (captured 16/12, <c>*.capturedLobby.json</c>, two tiles of it edited to fit our art, Xóc Đĩa's and Cào
/// Rùa's to our games, and Hitclub's Tây Du Ký from <c>type: "Ktek"</c> to <c>"Mini"</c> so it waits for the mini socket its game runs
/// on: <see cref="Clients"/>):
/// every tile, every tab, the jackpot table — but where a tile needs art the release we serve lacks (tools/lobby_art_check.py), and the C5
/// tables the real site has no tile for, at the end of the Live tab. Chosen by the configName it asks, never by the portal.
/// <list type="bullet">
/// <item>A tile whose art we lack: our own tile of that game instead, the client's packed one (<c>*.configLobby.json</c>) or a C5 table's
/// that this client draws; with none, the tile is left out — of <c>lobbyInfo</c>, of every tab, and the jackpot table's lines of that game
/// with it (a line opens its game by the tile: LobbyGameLaunchHandler.ts:82-88).</item>
/// <item>The C5 tables the real site has no tile for: our tiles, after a <c>"line"</c> at the end of <c>live</c> alone; the front of every tab
/// stays the real one.</item>
/// <item>A tile's remote icon (<c>urlIconRemote</c>): our copy of the image (<see cref="SimmsJsonBanner"/>), on the portal's own origin.</item>
/// <item>A jackpot line's <c>sceneName</c>: the one its own tile opens. Three of the real sites' lines name a scene no release of either
/// client has (ktf_1999, kts_9987, kts_9999), and opening the jackpot table inside a game opens a line by that name alone.</item>
/// </list>
/// Every game of the real lobby keeps its tile, ours or not running (the C7b rule: no tile shown or hidden by a switch). The real site hides
/// some by its <c>gameremove</c>, which the profile sends as the site does (<see cref="SimmsJsonProfile"/>).
/// <para>
/// From now on the copy here IS the client's lobby: a client patch that changes the lobby changes this copy, not the client's file
/// (VA-CLIENT.md of both portals).
/// </para>
/// </summary>
internal static class SimmsJsonLobby
{
    /// <summary>The six tabs initTabConfigs reads, none of them checked: every one is sent.</summary>
    private static readonly string[] Tabs = ["allGame", "gameHot", "gameBai", "slots", "live", "khac"];

    /// <summary>The tab the C5 tables the real lobby has no tile for are added to, at its end.</summary>
    private const string LiveTab = "live";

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

    /// <param name="Name">Its files' prefix (<c>go88.</c>, <c>hitclub.</c>), and its own banner images' (<see cref="SimmsJsonBanner"/>).</param>
    /// <param name="ConfigPaths">The configNames the client asks its profile at (SimmsJsonProfile.Paths).</param>
    /// <param name="CapturedSha256">The sha256 of <c>&lt;Name&gt;.capturedLobby.json</c>, the real site's <c>configLobby</c>.</param>
    /// <param name="PackedSha256">The sha256 of <c>&lt;Name&gt;.configLobby.json</c>, the client's packed lobby: our own tiles.</param>
    /// <param name="Icons">The C5 tables whose icon its lobby's atlas has (the lobby's <c>spritesLobby</c>), by gid.</param>
    /// <param name="DrawsDefaultTile">
    /// Whether its lobby draws a tile whose frame its atlas lacks as its default tile with the name (Go88's addIconDefault): if not, such a
    /// tile would be empty yet clickable, so a table without its icon gets no tile.
    /// </param>
    /// <param name="JackpotClocks">
    /// The C5 tables whose tile shows its jackpot, by gid: where the label goes on the tile (docs/cong/THIET-KE-C5-DOI-B.md §2.12). Only 324's
    /// tile reads one (JackpotConfigManager.ts:158-161), told by the game host's 10000 (SlotFrames.LobbyKeyedJackpots).
    /// </param>
    /// <param name="ArtMissing">
    /// The real lobby's tiles that need art its release lacks (a frame, a spine's animation, a scene), in the real lobby's order:
    /// tools/lobby_art_check.py on the capture and the release (docs/cong/THIET-KE-SANH-DOI-B.md §2 keeps its output).
    /// </param>
    private sealed record ClientLobby(
        string Name,
        string[] ConfigPaths,
        string CapturedSha256,
        string PackedSha256,
        IReadOnlyDictionary<short, string> Icons,
        bool DrawsDefaultTile,
        IReadOnlyDictionary<short, (int X, int Y)> JackpotClocks,
        string[] ArtMissing);

    /// <summary>
    /// Whether the Hitclub release the players run draws the default tile with the name: the Client lane's patch C7b-(c) (iconDefault,
    /// addIconDefault, commonFont; VA-CLIENT.md of Hitclub), in the release built from Hitclub 7800956ec (package X, 17/12). True since the
    /// commit that goes out with the owner's release of that build, never before it: 327 and 323 join at the end of the Live tab as that
    /// default tile, which the release before it drew empty yet clickable. 321 is drawn either way: its real tile's frame is in the atlas of
    /// that same build (patch X1, <see cref="Clients"/>).
    /// </summary>
    private const bool HitclubReleaseDrawsDefaultTile = true;

    /// <summary>
    /// Both clients' lobbies. The real ones as the sites sent them on 16/12 (Go88 17:52Z, Hitclub 17:54Z; their profile read in a browser
    /// without logging in, keys in the capture's order), values verbatim but for two tiles edited to fit the release we serve, the art of
    /// the real sites' client being 3.27 and ours 3.26, and Cào Rùa's edited to fit our game
    /// (docs/cong/THIET-KE-SANH-DOI-B.md §2.1):
    /// <list type="bullet">
    /// <item><c>kts_9710</c>: a large tile with three jackpot labels, as <c>vgmn_224</c> (its place, its three defaults): our
    /// <c>icon_ndsc</c> is the large card with its three-line box printed on, 3.27's a mini.</item>
    /// <item><c>ktf_1999</c>: opens <c>ktf1999Loading</c>, the scene our release has (3.27's <c>ktf1999Loading-VI</c> is not in it).</item>
    /// <item><c>vgcg_15</c> (Cào Rùa, our 604): open (<c>comingSoon</c> false: a tile coming soon opens a notice, LobbyGameLaunchHandler.ts
    /// :112-115), after Catte's in each of the six tabs, where the real sites have it in none, its name with its accents
    /// (docs/cong/go88/HOP-DONG-CAO-RUA.md §1). Go88 draws its frame <c>37</c>; Hitclub, whose atlas has none, its default tile.</item>
    /// </list>
    /// Xóc Đĩa's tile (<c>vgcg_9</c>, our 2009) and its four lines of the jackpot table are the real sites' again since 26/12: they show the
    /// Phoenix room's jackpot, "Hũ Phụng", which its lobby row carries (from 17/12 to then both were taken out, 2009 having none).
    /// <c>lctp_xocdia_77786</c> (321) is sent as captured: the three frames of its tiles (<c>icon_xocdia_bigwin_big</c>,
    /// <c>icon_xocdia_bigwin_small</c>, <c>icon_tp_xocdiaBigwin_small</c>) are 3.27's, added to both clients' lobby atlas by patch X1
    /// (VA-CLIENT.md of both portals; before it, a remote icon cut from the site's atlas stood in). So are the eight tiles whose frames
    /// X1 adds too (<c>TQ</c>, <c>aztec</c>, <c>batmon</c>, <c>bongdanova</c>, <c>coquay</c>, <c>hachong</c>, <c>longtu</c>,
    /// <c>thoquaduong</c>; 3.27's <c>capybara</c> with them, no tile's yet), until then left out or ours.
    /// The packed ones from the release candidates (Go88 6c6370ff7, Hitclub 7c84fc633; the same bytes as the releases the portals serve: the
    /// portal lead, 15/12), their art checked against the releases built from those (H:\clients\_build\*-1512). Go88 keeps its two C5 icons
    /// and draws the others as its default tile: the other three frames exist only in game_chung's atlas, Hitclub's style and 38 px narrower
    /// (the Client lane, 15/12).
    /// </summary>
    private static readonly ClientLobby[] Clients =
    [
        new(
            "go88",
            ["/8go88", "/8go88demo"],
            "14361144d63030893e55d9b28f8fa9c322ea25947f213d37f0fc21dadbfa197a",
            "0cdae5a46a8c43441eafb1d57ec61134d963546e13d9aa81af18a7f24881845a",
            // _atlas/gameIcon.plist: the other six are drawn as its default tile (LobbyViewController.ts:638-660).
            new Dictionary<short, string> { [320] = "icon_tp_rongho_big", [328] = "icon_tp_baccaratLongBao_big" },
            DrawsDefaultTile: true,
            // None: 324 is a default tile here, with no "$" box — a bare number sits on its frame. A clock waits for Go88-style art (lead, Q2).
            JackpotClocks: new Dictionary<short, (int X, int Y)>(),
            // The eight tiles patch X1's frames draw (hachong, batmon, TQ, coquay, longtu, thoquaduong, aztec, bongdanova) left it.
            ArtMissing: ["kts_9967", "chan"]),
        new(
            "hitclub",
            ["/ahit", "/ahitdemo"],
            "84c78dbfaf5d03a5b76c539687ac3ca75839f8bcb826b1b8297051560c7542aa",
            "a991d3dbf07d5deedd185719e234333dc990564d65b8b207694544a95a592b16",
            // _atlas/Hit_IconGame.plist: the other two are drawn as its default tile (patch C7b-(c), LobbyViewController.ts:413-421, :495).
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
            // The eight tiles patch X1's frames draw left it, as on Go88, and vgcg_15, drawn as the default tile.
            ArtMissing: ["kts_9967", "chan"]),
    ];

    /// <summary>The name of the client that asks its profile at <paramref name="configPath"/> (<c>go88</c>, <c>hitclub</c>); null for any other.</summary>
    public static string? ClientOf(string configPath)
    {
        ArgumentNullException.ThrowIfNull(configPath);
        return Array.Find(Clients, client => client.ConfigPaths.Contains(configPath, StringComparer.Ordinal))?.Name;
    }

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

    /// <summary>
    /// The profile's <c>jackpotConfig</c>: which jackpot the lobby's frame 10000 names writes which tile's label. The clients' own defaults
    /// (T588/JackpotConfigManager.ts:6-163, <c>gameIdMapping</c> and <c>jackpots</c>, the same in Hitclub a6d492da4 and Go88 d7536dbc5) and four
    /// games more, Bát Môn (<c>vgmn_99</c>, the frame's game 99), Hắc Hồng (<c>vgmn_88</c>, 88), Tam Hoa (<c>vgmn_89</c>, 89, in neither of the
    /// clients' defaults) and Cò Quay Nga (<c>vgmn_98</c>, 98: its <c>gameIdMapping</c> is the client's own, its <c>jackpots</c> row is not,
    /// docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §11): without the entry the tile's label stays the prefab's number — all four are
    /// <c>SingleMini</c>, read at <c>indexKey</c> "0" (LobbyViewController.ts:1097-1150). One entry is NOT the client's: Ăn Khế Trả Vàng's
    /// (<c>kts_9998</c>), whose default names four keys — 20, 100, 400 and 1000 — of which 1000 is no bet of the game and keeps no pool.
    /// Its tile has ONE label and shows the LAST key that carries a number (:1170-1193 takes <c>a[a.length - 1]</c>), so the entry names the
    /// dearest key alone, <c>AKTV_JP_400_GRAND</c> — the 100,000 tab's, the dearest the lobby's jackpot table reads (the lead, 27/12).
    /// Both objects are sent
    /// whole because the client lays this key over its defaults one level deep (<c>__assign({}, defaults, config)</c>, :171-175): a game left
    /// out here would lose its label. <c>sorts</c> is not sent: the client keeps its own.
    /// </summary>
    public static JsonObject JackpotConfig()
    {
        using var stream = typeof(SimmsJsonLobby).Assembly.GetManifestResourceStream("SimmsJsonLobby.jackpotConfig.json")
            ?? throw new InvalidOperationException("The lobby's jackpot labels are not embedded.");
        return JsonNode.Parse(stream)!.AsObject();
    }

    private static JsonObject Build(ClientLobby client)
    {
        var lobby = JsonNode.Parse(Read($"{client.Name}.capturedLobby.json", client.CapturedSha256))!.AsObject();
        var packed = JsonNode.Parse(Read($"{client.Name}.configLobby.json", client.PackedSha256))!["lobbyInfo"]!.AsArray();
        var captured = lobby["lobbyInfo"]!.AsArray();
        var ids = captured.Select(tile => (string)tile!["id"]!).ToHashSet(StringComparer.Ordinal);
        if (client.ArtMissing.FirstOrDefault(id => !ids.Contains(id)) is { } stale)
        {
            throw new InvalidOperationException($"{client.Name}'s real lobby has no tile {stale}: its art check is not this capture's.");
        }

        // The C5 tables this client draws, in the lobby's order.
        var shown = Tables
            .Where(table => client.Icons.ContainsKey(table.GameId) || client.DrawsDefaultTile)
            .Select(table => (PageId: PageIdOf(table.GameId), Table: table))
            .ToList();
        var tiles = new JsonArray();
        var dropped = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tile in captured)
        {
            var id = (string)tile!["id"]!;
            var kept = !client.ArtMissing.Contains(id, StringComparer.Ordinal)
                ? tile.DeepClone().AsObject()
                : packed.FirstOrDefault(own => (string?)own!["id"] == id)?.DeepClone().AsObject()
                    ?? (shown.FirstOrDefault(entry => entry.PageId == id) is { PageId: not null } table ? TileOf(client, table.PageId, table.Table) : null);
            if (kept is null)
            {
                dropped.Add(id);
                continue;
            }

            if (kept["urlIconRemote"] is { } remote)
            {
                kept["urlIconRemote"] = SimmsJsonBanner.PathOf(client.Name, ImageOf((string)remote!));
            }

            tiles.Add(kept);
        }

        var added = shown.Where(entry => !ids.Contains(entry.PageId)).ToList();
        foreach (var (pageId, table) in added)
        {
            tiles.Add(TileOf(client, pageId, table));
        }

        var sort = lobby["sortLobby"]!.AsObject();
        foreach (var tab in Tabs)
        {
            var order = (sort[tab]?.AsArray() ?? throw new InvalidOperationException($"{client.Name}'s real lobby has no tab {tab}."))
                .Select(id => (string)id!)
                .Where(id => !dropped.Contains(id))
                .ToList();
            if (tab == LiveTab && added.Count > 0)
            {
                order.Add(Line);
                order.AddRange(added.Select(entry => entry.PageId));
            }

            var ordered = new JsonArray();
            foreach (var id in order)
            {
                ordered.Add(id);
            }

            sort[tab] = ordered;
        }

        // The jackpot table's lines of a game left out go with it, and every line left opens the scene its own tile opens: a line opens its
        // game by the tile in the lobby, but by its own sceneName when the table is opened inside a game (JackpotItem.ts onClickItem :78-108,
        // BaseScene.openSceneGame :486). Three of the real sites' lines name a scene no release of either client has — ktf_1999
        // "DTGameScene_sd", kts_9987 "g9994", kts_9999 "g9999" — and cc.director.loadScene of a scene with no bundle leaves the loading
        // overlay up for good (BundleLoader.loadScene:91-94, SCENE_BUNDLE having no such key).
        var scenes = tiles.ToDictionary(tile => (string)tile!["id"]!, tile => (string?)tile!["sceneName"], StringComparer.Ordinal);
        foreach (var level in lobby["configJackpotsNode"]!["mucCuocJackpots"]!.AsArray())
        {
            var lines = level!.AsArray();
            for (var i = lines.Count - 1; i >= 0; i--)
            {
                var game = (string)lines[i]!["gameId"]!;
                if (dropped.Contains(game))
                {
                    lines.RemoveAt(i);
                    continue;
                }

                if (lines[i]!["sceneName"] is null)
                {
                    // A line with no scene of its own: the client opens its game by the gameIdJackpot alone (onClickItem :110-150).
                    continue;
                }

                lines[i]!["sceneName"] = scenes.TryGetValue(game, out var scene) && !string.IsNullOrEmpty(scene)
                    ? scene
                    : throw new InvalidOperationException($"{client.Name}'s jackpot line of {game} names a scene, but its tile names none.");
            }
        }

        lobby["lobbyInfo"] = tiles;
        return lobby;
    }

    /// <summary>The image a remote icon of the real lobby names: <c>/banner/&lt;image&gt;</c>, its query (a cache buster) dropped.</summary>
    private static string ImageOf(string remote)
    {
        var path = remote.Split('?')[0];
        return path.StartsWith(SimmsJsonRest.BannerPath, StringComparison.Ordinal) && path.LastIndexOf('/') == SimmsJsonRest.BannerPath.Length - 1
            ? path[SimmsJsonRest.BannerPath.Length..]
            : throw new InvalidOperationException($"The real lobby's remote icon {remote} is not under {SimmsJsonRest.BannerPath}.");
    }

    /// <summary>
    /// A C5 table's tile, its fields as the packed tiles spell them: a large sprite tile ("NodeSpriteLarge") of the lobby's atlas, an empty
    /// icon the client's default; "None", the network check alone (LobbyGameLaunchHandler.ts:124); the "Live" badge (LobbyViewController.ts
    /// Go88 :401, Hitclub :430); checkDownload read by native builds alone (BaseScene.ts:524).
    /// <para>
    /// With a jackpot clock, the tile's jackpot label: "SingleLarge" puts the lobby's JackPotSingleLarge there (LobbyViewController.ts Go88
    /// :529-545, Hitclub :560-574), its fields in the packed tiles' order; <c>jackPotDefault</c> is read only for a tile coming soon,
    /// unchecked, so it is sent all the same — empty, no number made up. Until the game host tells a number the label shows the prefab's own
    /// "50,000,000", as a packed tile not yet told (the lead's Q1, 15/12).
    /// </para>
    /// </summary>
    private static JsonObject TileOf(ClientLobby client, string pageId, (short GameId, string Name, string Scene) table)
    {
        var jackpotClock = client.JackpotClocks.TryGetValue(table.GameId, out var clock) ? clock : ((int X, int Y)?)null;
        var tile = new JsonObject
        {
            ["id"] = pageId,
            ["name"] = table.Name,
            ["sceneName"] = table.Scene,
            ["type"] = "None",
            ["icon"] = client.Icons.GetValueOrDefault(table.GameId, ""),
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

    internal static string PageIdOf(short gameId) => C5GenerationBTables.All.Single(table => table.GameId == gameId).PageId;

    /// <summary>The embedded copy, refused if it is not the one its sha256 names: a hand edit of the copy stops the api at its start.</summary>
    private static byte[] Read(string name, string sha256)
    {
        using var stream = typeof(SimmsJsonLobby).Assembly.GetManifestResourceStream("SimmsJsonLobby." + name)
            ?? throw new InvalidOperationException($"The lobby {name} is not embedded.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        var bytes = copy.ToArray();
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        return hash == sha256 ? bytes : throw new InvalidOperationException($"The lobby {name} is not the one pinned: its sha256 is {hash}.");
    }
}
