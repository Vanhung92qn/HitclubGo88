using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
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

        // Seen: the seven images were there to serve, a JPEG among them, both sites' own 1.1.1.1 banner (a folder read wrongly would pass on
        // nothing). Xóc Đĩa BigWin's stand-in icon is gone since patch X1 put its frame in both atlases.
        Assert.Equal(7, images.Count);
        Assert.Contains(images.Values, image => image.ContentType == "image/jpeg");
        Assert.Equal(2, images.Keys.Count(name => name.StartsWith("banner_install_1111-", StringComparison.Ordinal)));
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

        Assert.Equal(7, images.Count);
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

        // Every tile of the real capture that a banner may lead to: 76 shared ids, less the ten of gameremove among them and Chắn's.
        Assert.Equal(65, offered.Count);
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
