using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.C5;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The live games' video tickets through the real API (docs/THIET-KE-LIVE.md §6.3, C3a.2): auth-stream for Tài Xỉu and Xóc Đĩa with the
/// lobby's access token, stream-token for the C5 tables with none, every name as the client reads it; a ticket only for an open game and
/// only while it still opens a connection; the page is the operator's, absolute; and no ticket is ever written to the log.
/// </summary>
public sealed class LiveVideoEndpointTests(PostgresFixture fixture)
{
    private const string AuthStream = "/api100/gameapi/public/livestream/auth-stream";
    private const string StreamToken = "/gw/live/c5/stream-token";
    private const string Page = "https://web.operator.test/internal/livestream_page/taixiulive_withautoplay_213_017d.html";
    private const string PageNoSound = "https://web.operator.test/internal/livestream_page/taixiulive_nosound_213_017d.html";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Auth_stream_hands_Tai_Xiu_its_ticket_and_operator_pages_only_signed_in_for_an_open_game_and_a_ticket_that_still_opens()
    {
        var logs = new CapturedLogs();
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), logs);
        var client = api.CreateClient();
        var (access, _) = await SignUpAsync(client, "livevid1");
        var vault = new LiveTokenVault(api.Db.App);
        var now = TimeProvider.System.GetUtcNow();
        const string ticket = "eyJhbGciOiJIUzI1NiJ9.eyJleHAiOjF9.ticket-of-305";
        await vault.WriteVideoTokenAsync(
            new LiveVideoToken(305, "Nanocosmos", "XpjSI-tx", ticket, now, now.AddMinutes(20), now.AddMinutes(30), Page, PageNoSound), Ct);
        // 306's ticket opens a connection 20 s more: less than a page needs to load and connect.
        await vault.WriteVideoTokenAsync(
            new LiveVideoToken(306, "Nanocosmos", "XpjSI-xd", "ticket-of-306", now.AddMinutes(-29), now.AddSeconds(10), now.AddSeconds(20), Page, null), Ct);

        // Brought in closed (V356): no video.
        Assert.Equal(1, (await PostAsync(client, AuthStream, """{"gameId":305,"platformId":5}""", access)).Status);

        var switches = new GameSwitchStore(api.Db.App);
        Assert.NotNull(await switches.SetAsync(305, open: true, "the tests", "open", Ct));
        Assert.NotNull(await switches.SetAsync(306, open: true, "the tests", "open", Ct));
        var (status, data, cacheControl) = await PostAsync(client, AuthStream, """{"gameId":305,"platformId":5}""", access);
        Assert.Equal(0, status);
        // Exactly the names the client reads (TaiXiuLiveStreamController.ts:1006-1010) and the two pages the patched client plays on.
        Assert.Equal("provider streamName token url urlNoSound", string.Join(" ", data!.Value.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)));
        Assert.Equal(
            ("XpjSI-tx", ticket, "Nanocosmos", Page, PageNoSound),
            (Text(data, "streamName"), Text(data, "token"), Text(data, "provider"), Text(data, "url"), Text(data, "urlNoSound")));
        Assert.Equal("no-store", cacheControl);

        // Too close to its expiry, another game, a game id the client does not send this way, a body that is no request: no video.
        Assert.Equal(1, (await PostAsync(client, AuthStream, """{"gameId":306,"platformId":5}""", access)).Status);
        Assert.Equal(1, (await PostAsync(client, AuthStream, """{"gameId":323,"platformId":5}""", access)).Status);
        Assert.Equal(1, (await PostAsync(client, AuthStream, """{"gameId":"305"}""", access)).Status);
        Assert.Equal(1, (await PostAsync(client, AuthStream, """[305]""", access)).Status);
        Assert.Equal(1, (await PostAsync(client, AuthStream, "{", access)).Status);
        Assert.Equal(1, (await PostAsync(client, AuthStream, "{\"gameId\":305,\"pad\":\"" + new string('x', 3000) + "\"}", access)).Status);

        // No access token, or one that is none: an ended session (status 500), never a ticket.
        Assert.Equal(500, (await PostAsync(client, AuthStream, """{"gameId":305}""", null)).Status);
        Assert.Equal(500, (await PostAsync(client, AuthStream, """{"gameId":305}""", "not-a-token")).Status);

        // The game closed again: no video.
        Assert.NotNull(await switches.SetAsync(305, open: false, "the tests", "closed", Ct));
        Assert.Equal(1, (await PostAsync(client, AuthStream, """{"gameId":305}""", access)).Status);

        // The ticket rides in the page's query string: no log line of the whole run carries it.
        Assert.NotEmpty(logs.Messages);
        Assert.DoesNotContain(logs.Messages, m => m.Contains(ticket, StringComparison.Ordinal) || m.Contains("ticket-of-306", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Stream_token_hands_a_C5_table_its_ticket_and_page_by_its_group_and_stream_whatever_the_site_and_asks_no_token()
    {
        var logs = new CapturedLogs();
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), logs);
        var client = api.CreateClient();
        var vault = new LiveTokenVault(api.Db.App);
        var now = TimeProvider.System.GetUtcNow();
        var bauCua = C5GameOptions.All.Single(g => g.GameId == 323);
        var xocDia = C5GameOptions.All.Single(g => g.GameId == 321);
        var page = $"https://web.operator.test/{bauCua.VideoPage}";
        await vault.WriteVideoTokenAsync(
            new LiveVideoToken(323, "Nanocosmos", bauCua.StreamName, "c5-ticket-323", now, now.AddSeconds(200), now.AddMinutes(5), page, null), Ct);
        await vault.WriteVideoTokenAsync(
            new LiveVideoToken(321, "Nanocosmos", xocDia.StreamName, "c5-ticket-321", now, now.AddSeconds(200), now.AddMinutes(5), page, null), Ct);
        var bauCuaAsks = JsonSerializer.Serialize(new { groupId = bauCua.GroupId, streamId = bauCua.StreamName, site = "lab.example" });

        // Closed: success 0 and nothing else (the page then shows no video, C5BCLCallAPI.ts:88).
        Assert.Equal("""{"success":0}""", (await RawPostAsync(client, StreamToken, bauCuaAsks, null)).Body);

        Assert.NotNull(await new GameSwitchStore(api.Db.App).SetAsync(323, open: true, "the tests", "open", Ct));
        // With no token at all, or with the refresh token the page sends there (C5BCLHttpNetworkHandler.ts:101): the same answer.
        foreach (var authorization in new[] { null, "some-refresh-token" })
        {
            var (code, body, cacheControl) = await RawPostAsync(client, StreamToken, bauCuaAsks, authorization);
            Assert.Equal(HttpStatusCode.OK, code);
            Assert.Equal("no-store", cacheControl);
            Assert.Equal($$$"""{"success":1,"data":{"token":"c5-ticket-323","url":"{{{page}}}"}}""", body);
        }

        // The site the page sends is our own host — the upstream mint refuses it; it is not read: whatever it says, the same ticket.
        var otherSite = JsonSerializer.Serialize(new { groupId = bauCua.GroupId, streamId = bauCua.StreamName, site = "anything.test" });
        Assert.Contains("c5-ticket-323", (await RawPostAsync(client, StreamToken, otherSite, null)).Body, StringComparison.Ordinal);

        // A table is its group AND its stream: one of each from two tables is none; a closed table (321) is none.
        var mixed = JsonSerializer.Serialize(new { groupId = bauCua.GroupId, streamId = xocDia.StreamName, site = "lab.example" });
        Assert.Equal("""{"success":0}""", (await RawPostAsync(client, StreamToken, mixed, null)).Body);
        var closed = JsonSerializer.Serialize(new { groupId = xocDia.GroupId, streamId = xocDia.StreamName, site = "lab.example" });
        Assert.Equal("""{"success":0}""", (await RawPostAsync(client, StreamToken, closed, null)).Body);
        Assert.Equal("""{"success":0}""", (await RawPostAsync(client, StreamToken, """{"groupId":1,"streamId":2}""", null)).Body);
        Assert.Equal("""{"success":0}""", (await RawPostAsync(client, StreamToken, "not json", null)).Body);

        // Spent: none.
        await vault.WriteVideoTokenAsync(
            new LiveVideoToken(323, "Nanocosmos", bauCua.StreamName, "c5-ticket-323", now.AddMinutes(-5), now.AddSeconds(-1), now.AddSeconds(5), page, null), Ct);
        Assert.Equal("""{"success":0}""", (await RawPostAsync(client, StreamToken, bauCuaAsks, null)).Body);

        Assert.DoesNotContain(logs.Messages, m => m.Contains("c5-ticket-", StringComparison.Ordinal));
    }

    private static async Task<(string Access, string Refresh)> SignUpAsync(HttpClient client, string username)
    {
        using var response = await client.PostAsJsonAsync("/id", new { command = "register", username, password = "secret123", displayName = username + "x" }, Ct);
        using var reply = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var data = reply.RootElement.GetProperty("data");
        return (data.GetProperty("accessToken").GetString()!, data.GetProperty("refreshToken").GetString()!);
    }

    /// <summary>A POST as GameHTTPNetwork sends it (the access token raw, no "Bearer"), its HTTP 200 body's status and data.</summary>
    private static async Task<(int Status, JsonElement? Data, string? CacheControl)> PostAsync(
        HttpClient client, string path, string body, string? authorization)
    {
        var (code, text, cacheControl) = await RawPostAsync(client, path, body, authorization);
        Assert.Equal(HttpStatusCode.OK, code);
        using var reply = JsonDocument.Parse(text);
        var root = reply.RootElement.Clone();
        return (root.GetProperty("status").GetInt32(), root.TryGetProperty("data", out var data) ? data : null, cacheControl);
    }

    private static async Task<(HttpStatusCode Code, string Body, string? CacheControl)> RawPostAsync(
        HttpClient client, string path, string body, string? authorization)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        if (authorization is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        }

        using var response = await client.SendAsync(request, Ct);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(Ct), response.Headers.CacheControl?.ToString());
    }

    private static string? Text(JsonElement? data, string name) => data!.Value.GetProperty(name).GetString();
}
