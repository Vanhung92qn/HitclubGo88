using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Platform.Api.Dialects.SimmsJson;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Lobby;

namespace Platform.Api.Tests.Dialects;

/// <summary>
/// The lobby's remote images and the profile's <c>bannerInfo</c> (docs/cong/THIET-KE-SANH-DOI-B.md §3): on a generation-B api, each image
/// copied from the real sites under <c>/banner/&lt;image&gt;-&lt;sha8&gt;.&lt;png|jpg&gt;</c> alone, GET alone; on Sunwin's, none. Each client's
/// banners are the real site's, less its dated football matches, each image its own site's, on the portal's own origin, and none of them
/// leads where no game of ours is.
/// </summary>
public sealed class GenerationBBannerTests
{
    /// <summary>The images as the repository keeps them: a client's own copy is <c>&lt;client&gt;.&lt;image&gt;</c>.</summary>
    internal static readonly string Folder = Path.Combine(RepositoryRoot(), "backend", "src", "Platform.Api", "Dialects", "SimmsJson", "Banner");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Each client's banners in order, and the file of each image it loads, copied by hand: the real sites' own (the 1.1.1.1 banner and the
    /// brand ambassador's bear each site's brand), the others the same bytes on both. The passcode's alone keeps its real action: off on the
    /// web, a setting on a phone; the three others the client's "none" (BannerActionHandler.ts:101-102).
    /// </summary>
    private static readonly Dictionary<string, (string Name, string File)[]> Banners = new(StringComparer.Ordinal)
    {
        ["go88"] =
        [
            ("support247", "go88.banner_install_1111.png"),
            ("banner_carlos_0406", "go88.banner_daisuthuonghieu.png"),
            ("banner_passcode_2705", "banner_passcode_2705.png"),
            ("banner_eventjp", "banner_eventjp.jpg"),
        ],
        ["hitclub"] =
        [
            ("support247", "hitclub.banner_install_1111.png"),
            ("banner_carlos_0406", "hitclub.banner_daisuthuonghieu.png"),
            ("banner_passcode_2705", "banner_passcode_2705.png"),
            ("banner_eventjp", "banner_eventjp.jpg"),
        ],
    };

    public static TheoryData<string, string, string> PortalsPathsAndClients => new()
    {
        { "go88", "/8go88", "go88" }, { "hitclub", "/ahit", "hitclub" }, { "hitclub", "/8go88demo", "go88" }, { "go88", "/ahitdemo", "hitclub" },
    };

    [Theory]
    [InlineData("hitclub")]
    [InlineData("go88")]
    public async Task A_generation_b_api_serves_each_lobby_image_under_its_hashed_name_and_nothing_else(string portal)
    {
        await using var api = ApiHost.Create(portal: portal);
        using var client = api.CreateClient();
        var images = Images();

        foreach (var (name, (bytes, contentType)) in images)
        {
            using var response = await client.GetAsync(new Uri("/banner/" + name, UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(contentType, response.Content.Headers.ContentType?.ToString());
            Assert.Equal("public, max-age=31536000, immutable", response.Headers.CacheControl?.ToString());
            Assert.Equal(bytes, await response.Content.ReadAsByteArrayAsync(Ct));
        }

        // Seen: the nine images were there to serve, a JPEG among them, both sites' own 1.1.1.1 banner, the pictures of the two Live rooms (a
        // folder read wrongly would pass on nothing). Xóc Đĩa BigWin's stand-in icon is gone since patch X1 put its frame in both atlases.
        Assert.Equal(9, images.Count);
        Assert.Contains(images.Values, image => image.ContentType == "image/jpeg");
        Assert.Equal(2, images.Keys.Count(name => name.StartsWith("banner_install_1111-", StringComparison.Ordinal)));
        Assert.Equal(2, images.Keys.Count(name => name.StartsWith("room_", StringComparison.Ordinal)));
        Assert.DoesNotContain(images.Keys, name => name.StartsWith("c5_xocdia_bigwin-", StringComparison.Ordinal));

        var known = images.Keys.First(name => name.StartsWith("c5_longbao-", StringComparison.Ordinal));
        string[] unknown =
        [
            "/banner/", "/banner", "/banner/c5_longbao.png", "/banner/c5_longbao.png?v=3", "/banner/c5_longbao-00000000.png",
            "/banner/go88.banner_install_1111.png", "/banner/go88." + images.Keys.First(name => name.StartsWith("banner_install_1111-", StringComparison.Ordinal)),
            "/banner/" + known.ToUpperInvariant(), "/banner/" + known[..^4], "/banner/" + known[..^4] + ".jpg", "/banner/..%2FPlatform.Api.dll",
            "/banner/%2e%2e/appsettings.json",
        ];
        foreach (var path in unknown)
        {
            using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);
            Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{path}: {response.StatusCode}");
            Assert.Empty(await response.Content.ReadAsByteArrayAsync(Ct));
        }

        foreach (var method in new[] { HttpMethod.Head, HttpMethod.Post, HttpMethod.Put, HttpMethod.Delete })
        {
            using var request = new HttpRequestMessage(method, new Uri("/banner/" + known, UriKind.Relative));
            using var response = await client.SendAsync(request, Ct);
            Assert.True(response.StatusCode == HttpStatusCode.MethodNotAllowed, $"{method} /banner/{known}: {response.StatusCode}");
            Assert.Empty(await response.Content.ReadAsByteArrayAsync(Ct));
        }
    }

    [Fact]
    public async Task The_original_portal_serves_no_lobby_image()
    {
        await using var api = ApiHost.Create();
        using var client = api.CreateClient();
        var images = Images();

        foreach (var name in images.Keys)
        {
            using var response = await client.GetAsync(new Uri("/banner/" + name, UriKind.Relative), Ct);
            Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"/banner/{name}: {response.StatusCode}");
        }

        Assert.Equal(9, images.Count);
    }

    [Theory]
    [MemberData(nameof(PortalsPathsAndClients))]
    public async Task Each_client_gets_the_real_sites_banners_its_own_images_on_the_portals_origin_none_leading_where_no_game_of_ours_is(
        string portal, string path, string client)
    {
        await using var api = ApiHost.Create(portal: portal);
        using var http = api.CreateClient();
        using var response = await http.GetAsync(new Uri($"{path}?key=1765600000000", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var info = JsonNode.Parse(await response.Content.ReadAsByteArrayAsync(Ct))!["bannerInfo"]!.AsObject();

        // Both keys, or the client falls back to its packed banner (BannerController.ts resolveData :64-73).
        Assert.Equal(["config", "configBanner"], info.Select(field => field.Key));
        Assert.Equal("""{"defineMoneyOfUserVip":1000000}""", info["config"]!.ToJsonString());
        var banners = info["configBanner"]!.AsArray();
        Assert.Equal(Banners[client].Select(banner => banner.Name), banners.Select(banner => (string?)banner!["namebanner"]));
        for (var i = 0; i < banners.Count; i++)
        {
            var banner = banners[i]!.AsObject();
            var file = Banners[client][i].File;
            Assert.Equal(["action", "namebanner", "urlBannerRemote"], banner.Select(field => field.Key));

            // The image this client's site shows, a path the page loads from its own origin (homeUrl is empty), which the api serves.
            var remote = (string)banner["urlBannerRemote"]!;
            Assert.StartsWith("/banner/", remote, StringComparison.Ordinal);
            using var image = await http.GetAsync(new Uri(remote, UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.OK, image.StatusCode);
            Assert.Equal(File.ReadAllBytes(Path.Combine(Folder, file)), await image.Content.ReadAsByteArrayAsync(Ct));

            var action = banner["action"]!.AsObject();
            var expected = banner["namebanner"]!.GetValue<string>() == "banner_passcode_2705"
                ? """{"mobile":{"enable":true,"gameid":"openPopupSetting","settingKey":"passcode"},"web":{"enable":false,"gameid":"openPopupSetting"}}"""
                : """{"mobile":{"enable":true,"gameid":"none"},"web":{"enable":true,"gameid":"none"}}""";
            Assert.Equal(expected, action.ToJsonString());
        }

        // No match of the days the sites captured, no Sportsbook, no other site.
        var text = info.ToJsonString();
        Assert.DoesNotContain("timeConfig", text, StringComparison.Ordinal);
        Assert.DoesNotContain("sbt_1004", text, StringComparison.Ordinal);
        Assert.DoesNotContain("://", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// The banners the admin shows (V530, V831) take the place of the real sites' four, in their order: each one's name
    /// <c>admin&lt;id&gt;</c>, which no atlas of either client holds and no list of theirs hides (BannerTapTargets.NameOf), its picture at
    /// the name this api serves it under, and one action on both platforms — the tap's case of the client's switch, with the one key that
    /// case reads. Same profile for both clients: a banner the admin set is not a site's own picture.
    /// </summary>
    [Fact]
    public void The_banners_the_admin_shows_take_the_place_of_the_real_sites_four_in_both_clients_profile()
    {
        var origin = PublicOrigin.Parse(ApiHost.Origin);
        ShownBanner[] shown =
        [
            Stored(7, BannerTap.Tile, "vgmn_100", BannerImageType.Png),
            Stored(12, BannerTap.Setting, "blockLoginWeb", BannerImageType.Jpeg),
            Stored(31, BannerTap.Link, "https://example.test/one", BannerImageType.Png),
            Stored(44, BannerTap.Nothing, null, BannerImageType.Jpeg),
            Stored(45, BannerTap.Deposit, null, BannerImageType.Png),
        ];

        foreach (var (path, client) in new[] { ("/ahit", "hitclub"), ("/8go88", "go88"), ("/ahitdemo", "hitclub"), ("/8go88demo", "go88") })
        {
            var info = JsonNode.Parse(SimmsJsonProfile.Build(origin, path, LobbyLook.Default, shown, [], [], phoneByBot: false))!["bannerInfo"]!.AsObject();
            Assert.Equal(["config", "configBanner"], info.Select(field => field.Key));
            Assert.Equal("""{"defineMoneyOfUserVip":1000000}""", info["config"]!.ToJsonString());

            var banners = info["configBanner"]!.AsArray();
            Assert.Equal(["admin7", "admin12", "admin31", "admin44", "admin45"], banners.Select(banner => (string?)banner!["namebanner"]));
            for (var i = 0; i < banners.Count; i++)
            {
                var banner = banners[i]!.AsObject();
                Assert.Equal(["action", "namebanner", "urlBannerRemote"], banner.Select(field => field.Key));
                Assert.Equal("/banner/" + shown[i].FileName, (string?)banner["urlBannerRemote"]);
            }

            Assert.Equal(
                """{"mobile":{"enable":true,"gameid":"vgmn_100"},"web":{"enable":true,"gameid":"vgmn_100"}}""",
                banners[0]!["action"]!.ToJsonString());
            Assert.Equal(
                """{"mobile":{"enable":true,"gameid":"openPopupSetting","settingKey":"blockLoginWeb"},"web":{"enable":true,"gameid":"openPopupSetting","settingKey":"blockLoginWeb"}}""",
                banners[1]!["action"]!.ToJsonString());
            Assert.Equal(
                """{"mobile":{"enable":true,"gameid":"url","url":"https://example.test/one"},"web":{"enable":true,"gameid":"url","url":"https://example.test/one"}}""",
                banners[2]!["action"]!.ToJsonString());
            Assert.Equal(
                """{"mobile":{"enable":true,"gameid":"none"},"web":{"enable":true,"gameid":"none"}}""",
                banners[3]!["action"]!.ToJsonString());
            Assert.Equal(
                """{"mobile":{"enable":true,"gameid":"popupnap"},"web":{"enable":true,"gameid":"popupnap"}}""",
                banners[4]!["action"]!.ToJsonString());

            // The names the pictures are served under are this api's own, and the only https in the profile's banners is the admin's link.
            Assert.Equal("/banner/7-0123456789abcdef.png", (string?)banners[0]!["urlBannerRemote"]);
            Assert.Equal("/banner/12-0123456789abcdef.jpg", (string?)banners[1]!["urlBannerRemote"]);
            var text = info.ToJsonString();
            Assert.Equal(2, text.Split("https://example.test/one").Length - 1);
            Assert.DoesNotContain("://", text.Replace("https://example.test/one", "link", StringComparison.Ordinal), StringComparison.Ordinal);

            // Seen: with none shown the same build gives the real site's four back, this client's own (the fallback is not dead).
            var none = JsonNode.Parse(SimmsJsonProfile.Build(origin, path, LobbyLook.Default, [], [], [], phoneByBot: false))!["bannerInfo"]!["configBanner"]!.AsArray();
            Assert.Equal(Banners[client].Select(banner => banner.Name), none.Select(banner => (string?)banner!["namebanner"]));
        }
    }

    /// <summary>
    /// A stored banner's picture is served under the name fetchBanner's own file name builds, read through the table each time: a name no
    /// <see cref="BannerCommands.FileNameOf"/> builds is a 404 without the database asked, and a database that cannot answer is a 503 that
    /// is never cached — the lobby keeps the frame it drew and the next page asks again.
    /// </summary>
    [Theory]
    [InlineData("hitclub")]
    [InlineData("go88")]
    public async Task A_stored_banners_picture_is_read_through_the_table_and_a_database_that_cannot_answer_is_never_cached(string portal)
    {
        await using var api = ApiHost.Create(portal: portal);
        using var client = api.CreateClient();

        var name = BannerCommands.FileNameOf(7, Convert.FromHexString("0123456789abcdef0123456789abcdef"), BannerImageType.Png, BannerAction.Nothing);
        Assert.Equal("7-0123456789abcdef.png", name);
        using var asked = await client.GetAsync(new Uri("/banner/" + name, UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, asked.StatusCode);
        Assert.Equal("no-store", asked.Headers.CacheControl?.ToString());
        Assert.Empty(await asked.Content.ReadAsByteArrayAsync(Ct));

        // Not a name this api builds: refused before any read (the hash is 16 hex digits, the id is digits, the kind is png or jpg).
        foreach (var other in new[] { "7-0123456789abcde.png", "7-0123456789abcdefg.png", "07-0123456789abcdef.png", "0-0123456789abcdef.png", "7-0123456789ABCDEF.png", "7-0123456789abcdef.gif", "7-0123456789abcdef.png.png" })
        {
            using var response = await client.GetAsync(new Uri("/banner/" + other, UriKind.Relative), Ct);
            Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"/banner/{other}: {response.StatusCode}");
            Assert.Empty(await response.Content.ReadAsByteArrayAsync(Ct));
        }
    }

    /// <summary>A banner as the table holds it: its picture's hash the same for each, so a test reads the name alone.</summary>
    private static ShownBanner Stored(long id, BannerTap tap, string? argument, BannerImageType type) =>
        new(id, Convert.FromHexString("0123456789abcdef0123456789abcdef"), type, BannerAction.Nothing, null, null, tap, argument);

    private static ShownEvent Event(long id, string title, BannerTap tap, string? argument, BannerImageType type) =>
        new(id, title, Convert.FromHexString("0123456789abcdef0123456789abcdef"), type, tap, argument);

    /// <summary>
    /// The news the admin shows in the lobby's event popup (V834, ticket 01 of batch 4, item 5) are <c>popupEventConfig.lsEvents</c>, in
    /// their order, with <c>images_url</c> pointing at this api's own picture folder — the one place the tab loads a picture from
    /// (T587/ItemEventMainContentController.ts:20-24, which joins the two). Each is on (the store reads the ones showing), its button
    /// interactable only when it opens something, and its layout the popup's own (indexPrefab -1). The same profile for both clients:
    /// nothing here is a site's own picture. With none, the key stays an empty list, which the tab's "no event" node answers — the key
    /// itself may never be left out (TabEventController.initData :42-52 reads lsEvents.length unguarded).
    /// </summary>
    [Fact]
    public void The_news_the_admin_shows_are_the_event_popups_list_in_both_clients_profile()
    {
        var origin = PublicOrigin.Parse(ApiHost.Origin);
        ShownEvent[] news =
        [
            Event(7, "Khuyến mãi cuối tuần", BannerTap.Nothing, null, BannerImageType.Png),
            Event(12, "Nạp đầu 100%", BannerTap.Deposit, null, BannerImageType.Jpeg),
            Event(31, "Đua top Tài Xỉu", BannerTap.Tile, "vgmn_100", BannerImageType.Png),
        ];

        foreach (var path in SimmsJsonProfile.Paths)
        {
            var profile = JsonNode.Parse(SimmsJsonProfile.Build(origin, path, LobbyLook.Default, [], news, [], phoneByBot: false))!;
            Assert.Equal(ApiHost.Origin + "/banner/", (string?)profile["images_url"]);

            var events = profile["popupEventConfig"]!["lsEvents"]!.AsArray();
            Assert.Equal(
                ["Khuyến mãi cuối tuần", "Nạp đầu 100%", "Đua top Tài Xỉu"],
                events.Select(item => (string?)item!["title"]));
            for (var i = 0; i < events.Count; i++)
            {
                var item = events[i]!.AsObject();
                Assert.Equal(["title", "url", "isEnable", "interactable", "indexPrefab", "eventType", "gameid"], item.Select(field => field.Key));
                Assert.Equal(news[i].FileName, (string?)item["url"]);
                Assert.True((bool?)item["isEnable"]);
                Assert.Equal(-1, (int?)item["indexPrefab"]);
            }

            // What the button does: nothing at all (dead), the deposit popup, the lobby's tile. The line is compared apart: the profile is
            // serialized with the default encoder, which writes a Vietnamese letter as \uXXXX (every ticker line goes the same way).
            Assert.Equal(
                """{"title":"\u1EC4","url":"7-0123456789abcdef.png","isEnable":true,"interactable":false,"indexPrefab":-1,"eventType":"","gameid":""}""",
                JsonNode.Parse(SimmsJsonProfile.Build(origin, path, LobbyLook.Default, [], [Event(7, "Ễ", BannerTap.Nothing, null, BannerImageType.Png)], [], phoneByBot: false))!
                    ["popupEventConfig"]!["lsEvents"]![0]!.ToJsonString());
            Assert.Equal("nap", (string?)events[1]!["eventType"]);
            Assert.Equal("", (string?)events[1]!["gameid"]);
            Assert.True((bool?)events[1]!["interactable"]);
            Assert.Equal("game", (string?)events[2]!["eventType"]);
            Assert.Equal("vgmn_100", (string?)events[2]!["gameid"]);

            // The picture's address is this api's own, and nothing else in the key is a URL.
            Assert.DoesNotContain("://", events.ToJsonString(), StringComparison.Ordinal);

            // With none: the key is still there, empty.
            var empty = JsonNode.Parse(SimmsJsonProfile.Build(origin, path, LobbyLook.Default, [], [], [], phoneByBot: false))!;
            Assert.Equal("""{"lsEvents":[]}""", empty["popupEventConfig"]!.ToJsonString());
            Assert.Equal(ApiHost.Origin + "/banner/", (string?)empty["images_url"]);
        }
    }

    /// <summary>
    /// The tiles the admin page may send a banner to (V831, BannerTapTargets.Tiles) are tiles of BOTH clients' lobby that the lobby will
    /// draw a banner for: not in the profile's <c>gameremove</c>, not coming soon (<c>gameStatusConfig.lsCommingSoon</c> or the tile's own
    /// <c>comingSoon</c>) — for any of those three the client hides the banner, picture and all (BannerController.ts:136-140 shouldHideBanner,
    /// which reads the resolved gameid). One tile fewer in the capture, or one more taken out of it, turns this RED.
    /// </summary>
    [Fact]
    public async Task Every_tile_a_banner_may_open_is_one_both_lobbies_draw_a_banner_for()
    {
        var offered = BannerTapTargets.Tiles;
        var seen = new List<int>();
        foreach (var (portal, path) in new[] { ("go88", "/8go88"), ("hitclub", "/ahit") })
        {
            await using var api = ApiHost.Create(portal: portal);
            using var http = api.CreateClient();
            using var response = await http.GetAsync(new Uri(path, UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var profile = JsonNode.Parse(await response.Content.ReadAsByteArrayAsync(Ct))!;

            var tiles = profile["configLobby"]!["lobbyInfo"]!.AsArray()
                .ToDictionary(tile => (string)tile!["id"]!, tile => (bool?)tile!["comingSoon"] ?? false, StringComparer.Ordinal);
            var removed = ((string)profile["gameremove"]!).Split(',').ToHashSet(StringComparer.Ordinal);
            var soon = profile["gameStatusConfig"]!["lsCommingSoon"]!.AsObject().Select(entry => entry.Key).ToHashSet(StringComparer.Ordinal);

            foreach (var id in offered)
            {
                Assert.True(tiles.ContainsKey(id), $"{path}: the lobby has no tile {id}.");
                Assert.False(tiles[id], $"{path}: the tile {id} is coming soon, so the lobby would hide its banner.");
                Assert.DoesNotContain(id, removed);
                Assert.DoesNotContain(id, soon);
            }

            // Seen: a lobby of tiles was read, and the three lists that hide a banner were not empty by accident.
            seen.Add(tiles.Count);
            Assert.Contains("vgmn_100", tiles.Keys);
            Assert.Contains("vgmn_111", removed);
            Assert.Contains("vgmn_890", soon);
            Assert.Contains(tiles, tile => tile.Value);
        }

        // Every tile of the real capture that a banner may lead to: 76 shared ids, less the nine of gameremove among them and Chắn's.
        Assert.Equal(66, offered.Count);
        Assert.All(seen, count => Assert.True(count >= 76, $"only {count} tiles"));
    }

    /// <summary>
    /// Each image in the repository by the name the api must serve it under, <c>&lt;image&gt;-&lt;sha8 of its bytes&gt;.&lt;png|jpg&gt;</c> — a
    /// client's own copy without its client's name —, with the type it is served as.
    /// </summary>
    private static Dictionary<string, (byte[] Bytes, string ContentType)> Images() =>
        Directory.GetFiles(Folder).ToDictionary(
            file =>
            {
                var image = Path.GetFileNameWithoutExtension(file);
                image = image.StartsWith("go88.", StringComparison.Ordinal) || image.StartsWith("hitclub.", StringComparison.Ordinal) ? image[(image.IndexOf('.', StringComparison.Ordinal) + 1)..] : image;
                return $"{image}-{Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)))[..8]}{Path.GetExtension(file)}";
            },
            file => (File.ReadAllBytes(file), Path.GetExtension(file) switch
            {
                ".png" => "image/png",
                ".jpg" => "image/jpeg",
                var other => throw new InvalidOperationException($"The banner folder holds a {other}."),
            }),
            StringComparer.Ordinal);

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "backend", "src")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The repository's root was not found.");
    }
}
