using System.Collections.Frozen;
using System.Security.Cryptography;
using Microsoft.Net.Http.Headers;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The C5 tables' video page (docs/cong/THIET-KE-C5-DOI-B.md §2.14), on the portal's own origin: what the eight bundles load in their
/// iframe (C5LiveStream._loadIframe, XD:5417-5455) from <c>c5Config</c>'s <c>urlLive + urlLivePath</c>. It asks the table's ticket
/// (<see cref="Live.LiveEndpoints.StreamTokenPath"/>) and frames the operator's player page. The player's token rides in its query: nothing
/// here reads it, and no request's query is logged (PlatformHostingExtensions).
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>The page's folder: the page, its script, its style and its one image, by their own names; any other is a 404.</summary>
    public const string C5PlayerPath = "/live/c5/";

    private static IResult C5PlayerFile(HttpContext http, string name)
    {
        if (!SimmsJsonC5Player.Files.TryGetValue(name, out var file))
        {
            return Results.NotFound();
        }

        // Asked again each time, answered 304 while it is the same: a release's new page is the next table's.
        http.Response.Headers.CacheControl = "no-cache";
        return Results.Bytes(file.Bytes, file.ContentType, entityTag: file.Tag);
    }
}

/// <summary>The video page's files, embedded (C5Player/player.*).</summary>
internal static class SimmsJsonC5Player
{
    /// <summary>The page itself, under <see cref="SimmsJsonRest.C5PlayerPath"/>.</summary>
    public const string Page = "player.html";

    private const string ResourcePrefix = "SimmsJsonC5Player.";

    public static FrozenDictionary<string, (byte[] Bytes, string ContentType, EntityTagHeaderValue Tag)> Files { get; } =
        new[] { (Page, "text/html; charset=utf-8"), ("player.js", "text/javascript; charset=utf-8"), ("player.css", "text/css; charset=utf-8"), ("player.png", "image/png") }
            .ToFrozenDictionary(file => file.Item1, file => Load(file.Item1, file.Item2), StringComparer.Ordinal);

    private static (byte[] Bytes, string ContentType, EntityTagHeaderValue Tag) Load(string name, string contentType)
    {
        using var stream = typeof(SimmsJsonC5Player).Assembly.GetManifestResourceStream(ResourcePrefix + name)
            ?? throw new InvalidOperationException($"The C5 video page's {name} is not embedded.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        var bytes = copy.ToArray();
        return (bytes, contentType, new EntityTagHeaderValue($"\"{Convert.ToHexStringLower(SHA256.HashData(bytes))[..16]}\""));
    }
}
