using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Platform.Api.Dialects.SimmsJson;
using Platform.Infrastructure.Hosting;

namespace Platform.Api.Tests.Dialects;

/// <summary>
/// The remote FAQ's images (Tài Xỉu MD5 step M6, part 1, docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §11 item 3; Tài Xỉu 100's rules,
/// docs/cong/go88/HOP-DONG-TAI-XIU.md §6; Xóc Đĩa 2009's, docs/cong/go88/HOP-DONG-XOC-DIA.md §20; Aviator's, docs/cong/go88/HOP-DONG-AVIATOR.md §1;
/// the Live tables', docs/cong/THIET-KE-C5-DOI-B.md §2.15; Long Tu 612's, docs/cong/go88/HOP-DONG-LONG-TU.md §10; Đào Vàng 607's,
/// docs/cong/go88/HOP-DONG-DAO-VANG.md §16; Cò Quay Nga 611's, docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §10; Tam Hoa 602's,
/// docs/cong/go88/HOP-DONG-TAM-HOA.md §10):
/// on a generation-B api, each image tools/faq-images drew, under <c>/faq/&lt;image&gt;-&lt;sha8&gt;.png</c>
/// alone, GET alone; on Sunwin's, none. The profile's popupFAQRemoteConfig points each help button at its own
/// (<see cref="SimmsJsonFaq.ReleaseLoadsRemoteImages"/>, true since package X).
/// </summary>
public sealed class GenerationBFaqTests
{
    private static readonly string Root = RepositoryRoot();

    private static readonly string Faq = Path.Combine(Root, "backend", "src", "Platform.Api", "Dialects", "SimmsJson", "Faq");

    /// <summary>The key each C5 table asks for with an empty <c>faqKey</c> (T067/C5GameAdapter.ts :59-65, :311-318 of both clients).</summary>
    private static readonly string[] C5Keys =
        ["c5BaccaratLongBao", "c5BaccaratBigWin", "c5RongHo", "c5BauCua", "C5XocDiaLiveBigWin", "c5SicboBigWin", "c5Roulette", "c5TaiXiuJp"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("hitclub")]
    [InlineData("go88")]
    public async Task A_generation_b_api_serves_each_faq_image_under_its_hashed_name_and_nothing_else(string portal)
    {
        await using var api = ApiHost.Create(portal: portal);
        using var client = api.CreateClient();
        var images = Images();

        foreach (var (name, bytes) in images)
        {
            using var response = await client.GetAsync(new Uri("/faq/" + name, UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("image/png", response.Content.Headers.ContentType?.ToString());
            Assert.Equal("public, max-age=31536000, immutable", response.Headers.CacheControl?.ToString());
            Assert.Equal(bytes, await response.Content.ReadAsByteArrayAsync(Ct));
        }

        // Seen: the thirty-two images were there to serve, MD5's four, Tài Xỉu 100's two, Lô Đề's two, Xóc Đĩa's three, Aviator's, Bầu Cua
        // Bonus's, Đào Vàng's, Plinko's, Bát Môn's two, Hắc Hồng's two, Tam Hoa's, Long Tu's, Cò Quay Nga's and the Live tables' ten (a folder read wrongly would pass on
        // nothing).
        Assert.Equal(32, images.Count);
        Assert.Contains(images.Keys, name => name.StartsWith("txmd5-rules-landscape-", StringComparison.Ordinal));
        Assert.Contains(images.Keys, name => name.StartsWith("taixiu-rules-portrait-", StringComparison.Ordinal));

        var known = images.Keys.First();
        string[] unknown =
        [
            "/faq/", "/faq", "/faq/txmd5-rules-landscape.png", "/faq/txmd5-rules-landscape-00000000.png", "/faq/txmd5.lock.json",
            "/faq/" + known.ToUpperInvariant(), "/faq/" + known[..^4], "/faq/..%2FPlatform.Api.dll",
            "/faq/%2e%2e/appsettings.json",
        ];
        foreach (var path in unknown)
        {
            using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);
            Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{path}: {response.StatusCode}");
            Assert.Empty(await response.Content.ReadAsByteArrayAsync(Ct));
        }

        foreach (var method in new[] { HttpMethod.Head, HttpMethod.Post, HttpMethod.Put, HttpMethod.Delete })
        {
            using var request = new HttpRequestMessage(method, new Uri("/faq/" + known, UriKind.Relative));
            using var response = await client.SendAsync(request, Ct);
            Assert.True(response.StatusCode == HttpStatusCode.MethodNotAllowed, $"{method} /faq/{known}: {response.StatusCode}");
            Assert.Empty(await response.Content.ReadAsByteArrayAsync(Ct));
        }
    }

    [Fact]
    public async Task The_original_portal_serves_no_faq_image()
    {
        await using var api = ApiHost.Create();
        using var client = api.CreateClient();
        var images = Images();

        foreach (var name in images.Keys)
        {
            using var response = await client.GetAsync(new Uri("/faq/" + name, UriKind.Relative), Ct);
            Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"/faq/{name}: {response.StatusCode}");
        }

        Assert.Equal(32, images.Count);
    }

    [Theory]
    [InlineData("hitclub", "/ahit")]
    [InlineData("go88", "/8go88")]
    public async Task The_releases_load_remote_images_so_the_profile_sends_the_remote_config(string portal, string path)
    {
        // On since package X (the client patch FAQ-1) on both portals; the profile's other tests follow the switch on their own.
        await using var api = ApiHost.Create(portal: portal);
        using var client = api.CreateClient();

        var profile = JsonNode.Parse(await client.GetStringAsync(new Uri($"{path}?key=1", UriKind.Relative), Ct))!;

        Assert.Equal(
            SimmsJsonFaq.ProfileEntry(PublicOrigin.Parse(ApiHost.Origin), releaseLoadsRemoteImages: true).ToJsonString(),
            profile["popupFAQRemoteConfig"]!.ToJsonString());
    }

    [Theory]
    [InlineData("hitclub")]
    [InlineData("go88")]
    public async Task Each_help_button_is_pointed_at_its_own_images_the_api_serves(string portal)
    {
        await using var api = ApiHost.Create(portal: portal);
        using var client = api.CreateClient();
        var config = SimmsJsonFaq.ProfileEntry(PublicOrigin.Parse(ApiHost.Origin), releaseLoadsRemoteImages: true);
        var keyOf = ImageKeys();
        var pointedAt = new List<string>();

        // The images' folder on the portal's origin (fetchImg loads url + URLs[i]), then each help button, in the client's keys.
        Assert.Equal(
            ["url", "taixiuBalance", "taiXiuMD5", "taiXiuMD5GuideCheck", "lodeST", "xocDia", "aviator", "bauCuaBonus", "daovang", "plinko", "8Gates", "hacHong", "tamhoa", "taixiuLive", "vgmn_203", "RussianRoulette", .. C5Keys],
            config.Select(p => p.Key));
        Assert.Equal(ApiHost.Origin + "/faq/", config["url"]!.GetValue<string>());
        foreach (var (key, landscapePrefab, portraitPrefab, pages, portraits) in new[]
        {
            ("taixiuBalance", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", 1, 1),
            ("taiXiuMD5", "PopupFAQ/PopupFAQRemoteTXMD5", "PopupFAQ/PopupFAQRemoteTXMD5_portrait", 1, 1),
            ("taiXiuMD5GuideCheck", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", 1, 1),
            ("lodeST", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", 1, 1),
            // Three pages to turn, their numbers shown; no portrait image (the client falls back to URLs on an empty list).
            ("xocDia", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", 3, 0),
            ("aviator", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", 1, 0),
            ("bauCuaBonus", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", 1, 0),
            ("daovang", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", 1, 0),
            ("plinko", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", 1, 0),
            ("8Gates", "8Gates/PopupFAQ", "8Gates/PopupFAQ", 2, 0),
            // Hắc Hồng opens a prefab of its own and asks for no path (HHPopupManager.showHelpPopup): the entry carries the common popup's.
            ("hacHong", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote", 2, 0),
            // Tam Hoa opens its own prefab as Hắc Hồng does (DWPopupManager.showHelpPopup): one page, whose arrows the client leaves hidden.
            ("tamhoa", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote", 1, 0),
            ("taixiuLive", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", 1, 1),
            // Long Tu asks under the client's own GAMEID.LONG_TU and opens its own prefab, so neither path is read; landscape alone.
            ("vgmn_203", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", 1, 0),
            // Cò Quay Nga opens its own prefab too (RRPopupManager.showHelpPopup), so neither path is read; one page, landscape alone.
            ("RussianRoulette", "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", 1, 0),
        }.Concat(C5Keys.Select(key => (key, "PopupFAQ/PopupFAQRemote", "PopupFAQ/PopupFAQRemote_portrait", 1, 0))))
        {
            var entry = config[key]!.AsObject();
            var landscape = entry["URLs"]!.AsArray().Select(name => name!.GetValue<string>()).ToList();
            var portrait = entry["URLsPortrait"]!.AsArray().Select(name => name!.GetValue<string>()).ToList();
            Assert.Equal((pages, portraits), (landscape.Count, portrait.Count));
            // All twelve fields of the client's own class, in its order (T616/PopupFAQRemote.ts:14-25): it takes the entry whole.
            Assert.Equal(
                "{\"URLs\":" + entry["URLs"]!.ToJsonString() + ",\"URLsPortrait\":" + entry["URLsPortrait"]!.ToJsonString() + ","
                    + $"\"path\":\"{landscapePrefab}\",\"pathPortrait\":\"{portraitPrefab}\",\"isShowPage\":{(pages > 1 ? "true" : "false")},\"isChangeTitleContent\":false,"
                    + "\"titleContent\":\"\",\"isScrollView\":false,\"isScrollViewPortrait\":false,\"isStackImages\":false,"
                    + "\"openLinksAction\":null,\"openLinksActionPortrait\":null}",
                entry.ToJsonString());
            foreach (var served in landscape.Concat(portrait))
            {
                // Served, and drawn for this very key (each manifest's image names the key it is for).
                using var response = await client.GetAsync(new Uri("/faq/" + served, UriKind.Relative), Ct);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal(key, keyOf[served[..^"-00000000.png".Length]]);
                pointedAt.Add(served);
            }
        }

        // The pages the client asks for by index (XocDiaController.ts:1700, 1709): 1 the MD5 check, 2 the jackpot.
        Assert.Equal(
            ["xocdia-rules-landscape", "xocdia-md5-landscape", "xocdia-hu-landscape"],
            config["xocDia"]!["URLs"]!.AsArray().Select(name => name!.GetValue<string>()[..^"-00000000.png".Length]));

        // Every image is pointed at, once: none drawn for nothing.
        Assert.Equal(Images().Keys.Order(StringComparer.Ordinal), pointedAt.Order(StringComparer.Ordinal));
        Assert.Contains(pointedAt, name => name.StartsWith("taixiu-rules-landscape-", StringComparison.Ordinal));
    }

    /// <summary>Each image tools/faq-images draws, by its name, with the key of the help button it is for.</summary>
    private static Dictionary<string, string> ImageKeys() =>
        Directory.GetFiles(Path.Combine(Root, "tools", "faq-images"), "*.json")
            .SelectMany(file => JsonNode.Parse(File.ReadAllBytes(file))!["images"]!.AsArray())
            .ToDictionary(image => image!["name"]!.GetValue<string>(), image => image!["key"]!.GetValue<string>(), StringComparer.Ordinal);

    /// <summary>Each image in the repository by the name the api must serve it under: <c>&lt;image&gt;-&lt;sha8 of its bytes&gt;.png</c>.</summary>
    private static Dictionary<string, byte[]> Images() =>
        Directory.GetFiles(Faq, "*.png").ToDictionary(
            file => $"{Path.GetFileNameWithoutExtension(file)}-{Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)))[..8]}.png",
            File.ReadAllBytes,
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
