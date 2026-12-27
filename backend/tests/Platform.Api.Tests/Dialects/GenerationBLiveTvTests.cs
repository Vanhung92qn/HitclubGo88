using System.Net;
using System.Text.Json;

namespace Platform.Api.Tests.Dialects;

/// <summary>
/// The TV of Live Tài Xỉu 2305 and Live Xóc Đĩa 2306 (docs/cong/go88/HOP-DONG-LIVE.md §6): the profile hands both clients a page of ours for
/// each table, under the gid the client asks by (vgmn_110, vgmn_109), and the api serves that page with what it draws with.
/// </summary>
public sealed class GenerationBLiveTvTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("hitclub", "/ahit")]
    [InlineData("go88", "/8go88")]
    public async Task Each_table_gets_a_tv_the_api_serves_and_the_page_knows(string portal, string path)
    {
        await using var api = ApiHost.Create(portal: portal);
        using var client = api.CreateClient();
        using var profile = JsonDocument.Parse(await client.GetByteArrayAsync(new Uri(path, UriKind.Relative), Ct));
        var games = profile.RootElement.GetProperty("configLivestream").GetProperty("livestreamGames");
        Assert.Equal(["vgmn_110", "vgmn_109"], games.EnumerateObject().Select(game => game.Name));
        var script = await client.GetStringAsync(new Uri("/live/tv/tv.js", UriKind.Relative), Ct);
        foreach (var (gid, table, stream) in new[] { ("vgmn_110", "2305", "txhit"), ("vgmn_109", "2306", "xdhit") })
        {
            var game = games.GetProperty(gid);
            // Read whenever the entry is there (WSLiveGamesHandle.ts:50-61): a missing key would be written "undefined" in the address.
            Assert.Equal("", game.GetProperty("siteKey").GetString());
            Assert.Equal("", game.GetProperty("urlApiAuthLive").GetString());
            // The client writes the rest of the query after "&", the address having a "?" (getLiveUrl): the login's token among it.
            var address = game.GetProperty("urlHtml").GetString() + "&token=sg_x&enableSound=true&zoneName=MiniGame2&jwt=j";
            using var page = await client.GetAsync(new Uri(address, UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            Assert.DoesNotContain("sg_x", await page.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
            Assert.EndsWith("?game=" + table, game.GetProperty("urlHtml").GetString(), StringComparison.Ordinal);
            Assert.Contains($"{table}: \"{stream}\"", script, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The TV's seven files at the names its pages ask them by, each with its own type (the door sends nosniff) and a tag it is answered 304
    /// by; nothing else is under the path, the note on the picture's source least of all.
    /// </summary>
    [Fact]
    public async Task The_tv_is_served_with_its_files_and_nothing_else()
    {
        await using var api = ApiHost.Create(portal: "go88");
        using var client = api.CreateClient();
        foreach (var (name, type) in new[]
                 {
                     ("tv.html", "text/html"), ("tv.js", "text/javascript"), ("tv.css", "text/css"), ("gifts.png", "image/png"),
                     ("picture.html", "text/html"), ("picture.js", "text/javascript"), ("picture.css", "text/css"),
                 })
        {
            using var response = await client.GetAsync(new Uri("/live/tv/" + name, UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(type, response.Content.Headers.ContentType?.MediaType);
            Assert.True(response.Headers.CacheControl?.NoCache);
            Assert.NotEmpty(await response.Content.ReadAsByteArrayAsync(Ct));

            using var again = new HttpRequestMessage(HttpMethod.Get, "/live/tv/" + name);
            again.Headers.IfNoneMatch.Add(response.Headers.ETag!);
            using var unchanged = await client.SendAsync(again, Ct);
            Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
        }

        foreach (var other in new[] { "", "SOURCES.md", "tv", "..%2Ftv.js" })
        {
            using var missing = await client.GetAsync(new Uri("/live/tv/" + other, UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }
    }
}
