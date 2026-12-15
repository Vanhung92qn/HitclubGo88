using System.Collections.Frozen;
using System.Security.Cryptography;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The remote FAQ's images (Tài Xỉu MD5 step M6; docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §11 item 3). The client's PopupFAQRemote loads
/// <c>popupFAQRemoteConfig.url + URLs[i]</c> as an image (T616/PopupFAQRemote.ts fetchImg: Go88 :142-153, Hitclub :151-162).
/// <list type="bullet">
/// <item>Served: <c>GET /faq/&lt;image&gt;-&lt;sha8&gt;.png</c>, the image one of those tools/faq-images draws (Faq/*.png, embedded),
/// <c>sha8</c> the first 8 hex digits of the sha256 of its own bytes. A changed image is a new name, so each is cached for good.</item>
/// <item>Those names only: any other path under <c>/faq/</c> is a 404, and nothing lists them. GET only.</item>
/// <item>On this wire alone (<see cref="RestDialects"/>): Sunwin's api has no such path.</item>
/// </list>
/// Nothing asks for them yet. <c>popupFAQRemoteConfig</c> stays <c>{}</c> until the owner releases both clients with the patch FAQ-1:
/// fetchImg reads <c>getContent</c> off what <c>cc.loader.load</c> gives, which Cocos 2.4.15 never has, so today any image it loads ends
/// in a TypeError and an empty popup (the lead, 15/12).
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>The images' folder; an image's whole path is this, then its served name.</summary>
    public const string FaqPath = "/faq/";

    /// <summary>An image's bytes never change under its name.</summary>
    private const string FaqCacheControl = "public, max-age=31536000, immutable";

    private static IResult FaqImage(HttpContext http, string name)
    {
        if (!SimmsJsonFaq.Images.TryGetValue(name, out var image))
        {
            return Results.NotFound();
        }

        http.Response.Headers.CacheControl = FaqCacheControl;
        return Results.Bytes(image, "image/png");
    }
}

/// <summary>The remote FAQ's images, embedded, by their served name (<see cref="SimmsJsonRest.FaqPath"/>).</summary>
internal static class SimmsJsonFaq
{
    private const string ResourcePrefix = "SimmsJsonFaq.";

    /// <summary>Every embedded image by its served name, <c>&lt;image&gt;-&lt;sha8&gt;.png</c>.</summary>
    public static FrozenDictionary<string, byte[]> Images { get; } = Load();

    private static FrozenDictionary<string, byte[]> Load()
    {
        var assembly = typeof(SimmsJsonFaq).Assembly;
        var images = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var resource in assembly.GetManifestResourceNames().Where(r => r.StartsWith(ResourcePrefix, StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            var bytes = copy.ToArray();
            var image = resource[ResourcePrefix.Length..^".png".Length];
            images.Add($"{image}-{Convert.ToHexStringLower(SHA256.HashData(bytes))[..8]}.png", bytes);
        }

        return images.Count > 0 ? images.ToFrozenDictionary(StringComparer.Ordinal) : throw new InvalidOperationException("No FAQ image is embedded.");
    }
}
