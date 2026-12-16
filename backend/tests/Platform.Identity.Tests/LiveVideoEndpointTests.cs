using System.Net;
using System.Text;
using System.Text.Json;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.C5;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The live games' video tickets through the real API (docs/THIET-KE-LIVE.md §6.3, C3a.2): stream-token for the C5 tables with no token,
/// every name as the client reads it; a ticket only for an open game and only while it still opens a connection; the page is the
/// operator's, absolute; and no ticket is ever written to the log.
/// </summary>
public sealed class LiveVideoEndpointTests(PostgresFixture fixture)
{
    private const string StreamToken = "/gw/live/c5/stream-token";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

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
        const string page = "https://web.operator.test/internal/livestream_page/c5_baucualive_withautoplay.html";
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
}
