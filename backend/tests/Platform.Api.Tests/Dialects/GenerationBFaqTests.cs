using System.Net;
using System.Security.Cryptography;

namespace Platform.Api.Tests.Dialects;

/// <summary>
/// The remote FAQ's images (Tài Xỉu MD5 step M6, part 1; docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §11 item 3): on a generation-B api, each
/// image tools/faq-images drew, under <c>/faq/&lt;image&gt;-&lt;sha8&gt;.png</c> alone, GET alone; on Sunwin's, none. Nothing points the
/// client at them yet: GenerationBRestTests pins popupFAQRemoteConfig to <c>{}</c> on every profile until the clients with FAQ-1 are out.
/// </summary>
public sealed class GenerationBFaqTests
{
    private static readonly string Faq = Path.Combine(RepositoryRoot(), "backend", "src", "Platform.Api", "Dialects", "SimmsJson", "Faq");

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

        // Seen: the four images were there to serve (a folder read wrongly would pass on nothing).
        Assert.Equal(4, images.Count);
        Assert.Contains(images.Keys, name => name.StartsWith("txmd5-rules-landscape-", StringComparison.Ordinal));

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

        Assert.Equal(4, images.Count);
    }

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
