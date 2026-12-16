using System.Collections.Frozen;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The lobby's remote images (docs/cong/THIET-KE-SANH-DOI-B.md §3): the banners of the profile's <c>bannerInfo</c> and the remote tile
/// icons of its lobby (<c>urlIconRemote</c>), copied once from the real Go88 and Hitclub sites (16/12; Xóc Đĩa BigWin's icon cut from their
/// lobby atlas, 17/12) and served from the portal's own origin, so the page loads nothing from another (CSP <c>img-src 'self'</c>). The client prefixes a path without "https://" with its
/// homeUrl, which no profile of ours sets, so it loads from the page's own origin (BannerController.ts loadRemoteBanner :123-135,
/// LobbyViewController.ts applyRemoteTileIcons: Hitclub :507-523, Go88 :478-494).
/// <list type="bullet">
/// <item>Served: <c>GET /banner/&lt;image&gt;-&lt;sha8&gt;.&lt;png|jpg&gt;</c>, <c>sha8</c> the first 8 hex digits of the sha256 of its own
/// bytes. A changed image is a new name, so each is cached for good.</item>
/// <item>Those names only: any other path under <c>/banner/</c> is a 404, and nothing lists them. GET only.</item>
/// <item>On this wire alone (<see cref="RestDialects"/>): Sunwin's api has no such path.</item>
/// </list>
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>The images' folder; an image's whole path is this, then its served name.</summary>
    public const string BannerPath = "/banner/";

    private static IResult BannerImage(HttpContext http, string name)
    {
        if (!SimmsJsonBanner.Images.TryGetValue(name, out var image))
        {
            return Results.NotFound();
        }

        // As the FAQ's: an image's bytes never change under its name.
        http.Response.Headers.CacheControl = FaqCacheControl;
        return Results.Bytes(image.Bytes, image.ContentType);
    }
}

/// <summary>
/// The lobby's remote images, embedded (Banner/*), and the profile's <c>bannerInfo</c> that points at them. An image one client alone shows
/// is embedded as <c>&lt;client&gt;.&lt;image&gt;</c> (the two sites draw their own brand on it), one both show as <c>&lt;image&gt;</c>; either is
/// served under the image's own name and hash.
/// </summary>
internal static class SimmsJsonBanner
{
    private const string ResourcePrefix = "SimmsJsonBanner.";

    /// <summary>What the client reads <c>bannerInfo.config</c> for: the money that makes a player a VIP (as both sites send it, 16/12).</summary>
    private const long VipMoney = 1_000_000;

    /// <summary>
    /// The real sites' banners (16/12), in their order, less the three of football matches (dated, each opening Sportsbook on its match).
    /// The client shows those whose <c>action.web.enable</c> is true on the web (BannerController.ts isEnabledForPlatform :74-79) and runs
    /// <c>action.web.gameid</c> on a touch (BannerActionHandler.ts handleBannerAction): the three it shows on the web lead where no game of
    /// ours is — 1.1.1.1's site, Sportsbook (<c>sbt_1004</c>) twice — so theirs is <c>"none"</c>, the client's own case that does nothing
    /// (:101-102). The passcode's is as the sites send it: off on the web, a setting on a phone.
    /// </summary>
    private static readonly (string Name, string Image, JsonObject Web, JsonObject Mobile)[] Banners =
    [
        ("support247", "banner_install_1111.png", Nothing(), Nothing()),
        ("banner_carlos_0406", "banner_daisuthuonghieu.png", Nothing(), Nothing()),
        (
            "banner_passcode_2705",
            "banner_passcode_2705.png",
            new JsonObject { ["enable"] = false, ["gameid"] = "openPopupSetting" },
            new JsonObject { ["enable"] = true, ["gameid"] = "openPopupSetting", ["settingKey"] = "passcode" }),
        ("banner_eventjp", "banner_eventjp.jpg", Nothing(), Nothing()),
    ];

    private static readonly FrozenDictionary<string, string> ContentTypes =
        new Dictionary<string, string>(StringComparer.Ordinal) { [".png"] = "image/png", [".jpg"] = "image/jpeg" }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The embedded images by resource name less the prefix (<c>go88.banner_install_1111.png</c>, <c>c5_longbao.png</c>): served name and bytes.</summary>
    private static readonly FrozenDictionary<string, (string Served, byte[] Bytes, string ContentType)> Embedded = Load();

    /// <summary>Every embedded image by its served name, <c>&lt;image&gt;-&lt;sha8&gt;.&lt;png|jpg&gt;</c>.</summary>
    public static FrozenDictionary<string, (byte[] Bytes, string ContentType)> Images { get; } =
        Embedded.Values.ToFrozenDictionary(image => image.Served, image => (image.Bytes, image.ContentType), StringComparer.Ordinal);

    /// <summary>
    /// The path the <paramref name="client"/> (<c>go88</c>, <c>hitclub</c>) loads <paramref name="image"/> at: its own copy when it has one,
    /// else the one both share. An image not embedded throws: the api does not start with a profile that points at a 404.
    /// </summary>
    public static string PathOf(string client, string image) =>
        SimmsJsonRest.BannerPath + (Embedded.TryGetValue($"{client}.{image}", out var own) ? own.Served
            : Embedded.TryGetValue(image, out var shared) ? shared.Served
            : throw new InvalidOperationException($"No banner image {image} is embedded for {client}."));

    /// <summary>
    /// The <paramref name="client"/>'s <c>bannerInfo</c>: both keys sent, or the client falls back to its packed banner, which has no action and
    /// so is never shown (BannerController.ts resolveData :64-73, initData :80-91).
    /// </summary>
    public static JsonObject InfoOf(string client)
    {
        var banners = new JsonArray();
        foreach (var (name, image, web, mobile) in Banners)
        {
            banners.Add(new JsonObject
            {
                ["action"] = new JsonObject { ["mobile"] = mobile.DeepClone(), ["web"] = web.DeepClone() },
                ["namebanner"] = name,
                ["urlBannerRemote"] = PathOf(client, image),
            });
        }

        return new JsonObject
        {
            ["config"] = new JsonObject { ["defineMoneyOfUserVip"] = VipMoney },
            ["configBanner"] = banners,
        };
    }

    private static JsonObject Nothing() => new() { ["enable"] = true, ["gameid"] = "none" };

    private static FrozenDictionary<string, (string Served, byte[] Bytes, string ContentType)> Load()
    {
        var assembly = typeof(SimmsJsonBanner).Assembly;
        var images = new Dictionary<string, (string, byte[], string)>(StringComparer.Ordinal);
        foreach (var resource in assembly.GetManifestResourceNames().Where(r => r.StartsWith(ResourcePrefix, StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            var bytes = copy.ToArray();
            var file = resource[ResourcePrefix.Length..];
            var extension = Path.GetExtension(file);
            var contentType = ContentTypes.GetValueOrDefault(extension) ?? throw new InvalidOperationException($"The banner image {file} is neither a PNG nor a JPEG.");
            // A client's own copy is named for it ("go88.", "hitclub."): served under the image's name alone, its client's prefix dropped.
            var image = Path.GetFileNameWithoutExtension(file);
            image = image[(image.LastIndexOf('.') + 1)..];
            images.Add(file, ($"{image}-{Convert.ToHexStringLower(SHA256.HashData(bytes))[..8]}{extension}", bytes, contentType));
        }

        return images.Count > 0 ? images.ToFrozenDictionary(StringComparer.Ordinal) : throw new InvalidOperationException("No banner image is embedded.");
    }
}
