using System.Net;
using System.Text.Json;

namespace Platform.Api.Tests.Dialects;

/// <summary>
/// The profile's <c>c5Config</c> (step C7a of docs/cong/THIET-KE-C5-DOI-B.md, §2.10): the eight C5 bundles of the generation-B clients
/// each find their entry under the key they read, every field their <c>C5Config</c> takes spelled as it reads it, their sockets on the
/// portal's own origin. The values are the clients' (MessageCardGameHandler.ts, Go88 T642:198-205; each bundle's C5_CONFIGS, XD:15-133),
/// written out here, not read from the code that serves them.
/// </summary>
public sealed class GenerationBC5ConfigTests
{
    /// <summary>The fields <c>C5Config</c>'s constructor takes from an entry (XD:7100-7138, the same class in all eight bundles).</summary>
    private static readonly string[] Fields =
    [
        "gameId", "tableId", "wsGame", "urlSocketChat", "urlLive", "urlLivePath", "urlApiAuthLive", "minBet", "maxBet", "limitSessionIdle",
        "balanceRequiredToChat", "remainTimeLockBet", "groupId", "streamName",
    ];

    /// <summary>
    /// Each bundle's key (XD:10150, TXJ:9789, BC:9071, RH:10147, RLT:12610, SBW:10616, BAC:10591, BAC2:11616), its table's id and number,
    /// its chat room: the prefix its own URL puts before the number (XD:15-133), Rồng Hổ's and Baccarat 2's room named whole; and its Dealer's
    /// stream, as the portals' game.live_video_token held them (measured 26/12).
    /// </summary>
    private static readonly (string Key, string GameId, int TableId, string Room, string Stream)[] Tables =
    [
        ("baccarat", "lctp_baccarat_77779", 77779, "baccarat_77779", "XpjSI-Tct8l"),
        ("bauCua", "lctp_baucua_77784", 77784, "bau_cua_77784", "XpjSI-h4o0U"),
        ("rongHo", "lctp_dragontiger_314", 314, "dragontiger_314", "XpjSI-HKkpS"),
        ("baccarat2", "lctp_baccarat_77778", 77778, "baccarat_77778", "XpjSI-G2lCE"),
        ("sicboBigWin", "lctp_sicbo_77783", 77783, "sicbo_77783", "XpjSI-gzDej"),
        ("xocdialbw", "lctp_xocdia_77786", 77786, "xocdia_77786", "XpjSI-YY2G2"),
        ("rouletteBigWin", "lctp_roulette_77886", 77886, "roulette_77886", "XpjSI-LixfJ"),
        ("taixiujp", "lctp_sicbo_77782", 77782, "sicbo_77782", "XpjSI-yZJhd"),
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("hitclub", "/ahit")]
    [InlineData("go88", "/8go88")]
    public async Task The_profile_gives_the_eight_c5_bundles_every_field_their_config_reads_on_the_portals_origin(string portal, string path)
    {
        await using var api = ApiHost.Create(portal: portal);
        using var client = api.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var profile = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(Ct));
        var config = profile.RootElement.GetProperty("c5Config");
        // The eight keys, each spelled as its bundle reads it: the client takes the object whole (C5GameAdapter.tableSet), so a key left
        // out or misspelt is a table that only ever runs its demo (XD:10305-10335).
        Assert.Equal(Tables.Select(table => table.Key), config.EnumerateObject().Select(entry => entry.Name));
        foreach (var (key, gameId, tableId, room, stream) in Tables)
        {
            var entry = config.GetProperty(key);
            Assert.Equal(Fields, entry.EnumerateObject().Select(field => field.Name));
            Assert.Equal(gameId, entry.GetProperty("gameId").GetString());
            Assert.Equal(JsonValueKind.Number, entry.GetProperty("tableId").ValueKind);
            Assert.Equal(tableId, entry.GetProperty("tableId").GetInt32());

            // The URLs as the bundle makes them (C5WsGame.buildUrl, XD:7251-7261; C5WsChat.buildUrl, XD:1667-1671): the token and the
            // table's number in place of their marks, then the table's id — our two sockets, with what they read (C5LiveHosting).
            var socket = entry.GetProperty("wsGame").GetString()!;
            var chat = entry.GetProperty("urlSocketChat").GetString()!;
            Assert.Equal("wss://lab.example/ws/c5-live?token={{token}}&tableId={{tableId}}", socket);
            Assert.Equal($"wss://lab.example/ws/c5-chat?access_token={{{{token}}}}&room_id={room}", chat);
            Assert.Equal(
                $"wss://lab.example/ws/c5-live?token=sg_x&tableId={tableId}&gameId={gameId}",
                ReplaceFirst(ReplaceFirst(socket, "{{token}}", "sg_x"), "{{tableId}}", tableId.ToString(System.Globalization.CultureInfo.InvariantCulture)) + "&gameId=" + gameId);
            Assert.Equal(
                $"wss://lab.example/ws/c5-chat?access_token=sg_x&room_id={room}",
                ReplaceFirst(ReplaceFirst(chat, "{{token}}", "sg_x"), "{{tableId}}", tableId.ToString(System.Globalization.CultureInfo.InvariantCulture)));

            // The video (§2.14): our own page, the two joined as C5Config.getLiveUrl joins them (XD:7166), and the names it asks its
            // ticket by, a pair stream-token knows.
            Assert.Equal("https://lab.example/live/c5/player.html", entry.GetProperty("urlLive").GetString() + entry.GetProperty("urlLivePath").GetString());
            Assert.Equal("", entry.GetProperty("urlApiAuthLive").GetString());
            Assert.Equal(stream, entry.GetProperty("streamName").GetString());
            Assert.True(Guid.TryParse(entry.GetProperty("groupId").GetString(), out _));
            // The rules' stakes (10 000, every bundle's smallest chip; 500M a gate), the rooms' balance to chat (more than 50 000), the
            // bundle's own defaults of the two left.
            Assert.Equal(10_000, entry.GetProperty("minBet").GetInt64());
            Assert.Equal(500_000_000, entry.GetProperty("maxBet").GetInt64());
            Assert.Equal(50_000, entry.GetProperty("balanceRequiredToChat").GetInt64());
            Assert.Equal(5, entry.GetProperty("limitSessionIdle").GetInt32());
            Assert.Equal(1, entry.GetProperty("remainTimeLockBet").GetInt32());
        }
    }

    /// <summary>
    /// The video page's four files at the names the page asks them by, each with its own type (the door sends nosniff) and a tag it is
    /// answered 304 by; nothing else is under the path.
    /// </summary>
    [Fact]
    public async Task The_video_page_is_served_with_its_files_and_nothing_else()
    {
        await using var api = ApiHost.Create(portal: "hitclub");
        using var client = api.CreateClient();
        foreach (var (name, type) in new[] { ("player.html", "text/html"), ("player.js", "text/javascript"), ("player.css", "text/css"), ("player.png", "image/png") })
        {
            // The page's address as the bundle writes it, the player's token in its query: not read, the same answer.
            using var response = await client.GetAsync(new Uri($"/live/c5/{name}?token=sg_x&groupId=g&streamName=s", UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(type, response.Content.Headers.ContentType?.MediaType);
            Assert.True(response.Headers.CacheControl?.NoCache);
            Assert.NotEmpty(await response.Content.ReadAsByteArrayAsync(Ct));

            using var again = new HttpRequestMessage(HttpMethod.Get, $"/live/c5/{name}");
            again.Headers.IfNoneMatch.Add(response.Headers.ETag!);
            using var unchanged = await client.SendAsync(again, Ct);
            Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
        }

        foreach (var other in new[] { "", "SOURCES.md", "player", "..%2Fplayer.js" })
        {
            using var missing = await client.GetAsync(new Uri("/live/c5/" + other, UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }
    }

    /// <summary>JavaScript's <c>String.prototype.replace</c> with a string pattern: the first occurrence only.</summary>
    private static string ReplaceFirst(string text, string mark, string value)
    {
        var at = text.IndexOf(mark, StringComparison.Ordinal);
        return at < 0 ? text : string.Concat(text.AsSpan(0, at), value, text.AsSpan(at + mark.Length));
    }
}
