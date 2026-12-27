using System.Collections.Frozen;
using System.Security.Cryptography;
using Microsoft.Net.Http.Headers;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The small web pages the api serves from inside itself: the C5 tables' video page (<see cref="SimmsJsonC5Player"/>) and the two Live
/// tables' TV (<see cref="SimmsJsonLiveTv"/>). A page is its files, each by its own name; any other name is a 404.
/// </summary>
internal static class SimmsJsonPages
{
    /// <summary>The files of one page, embedded under <paramref name="prefix"/>.</summary>
    public static FrozenDictionary<string, PageFile> Read(string prefix, params IEnumerable<string> names) =>
        names.ToFrozenDictionary(name => name, name => Load(prefix + name), StringComparer.Ordinal);

    public static IResult Serve(HttpContext http, FrozenDictionary<string, PageFile> files, string name)
    {
        if (!files.TryGetValue(name, out var file))
        {
            return Results.NotFound();
        }

        // Asked again each time, answered 304 while it is the same: a release's new page is the next table's.
        http.Response.Headers.CacheControl = "no-cache";
        return Results.Bytes(file.Bytes, file.ContentType, entityTag: file.Tag);
    }

    private static PageFile Load(string resource)
    {
        using var stream = typeof(SimmsJsonPages).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"The page file {resource} is not embedded.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        var bytes = copy.ToArray();
        return new PageFile(bytes, TypeOf(resource), new EntityTagHeaderValue($"\"{Convert.ToHexStringLower(SHA256.HashData(bytes))[..16]}\""));
    }

    private static string TypeOf(string resource) => Path.GetExtension(resource) switch
    {
        ".html" => "text/html; charset=utf-8",
        ".js" => "text/javascript; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".png" => "image/png",
        _ => throw new InvalidOperationException($"No content type for the page file {resource}."),
    };

    internal sealed record PageFile(byte[] Bytes, string ContentType, EntityTagHeaderValue Tag);
}
