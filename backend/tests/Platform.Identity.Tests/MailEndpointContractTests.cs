using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Platform.Core.Identity;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The mail popup through the real API (docs/HOP-DONG-TAI-KHOAN-SANH.md §3): fetchInbox, readMessage, deleteMessage and
/// getTopNews answer exactly what MessagePopup.ts and MessageItemView.ts read — times in MILLISECONDS — for the player of the
/// access token only. Mail and news are written through the services the worker's commands use.
/// </summary>
public sealed class MailEndpointContractTests(PostgresFixture fixture)
{
    private const string NoSuchMail = "Không tìm thấy thư.";
    private const string EmptyInbox = """{"status":0,"data":{"items":[],"unread":0}}""";
    private const string Succeeded = """{"status":0,"data":{}}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_inbox_answers_the_mails_newest_first_and_the_unread_count_the_bell_reads()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "mail00001");
        var other = await SignUpAsync(client, "mail00002");
        var mailbox = new LobbyMailbox(api.Db.App);
        var before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var first = await SendAsync(mailbox, "mail00001", "Chào bạn");
        var second = await SendAsync(mailbox, "mail00001", "Quà tặng");
        var after = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        using var inbox = JsonDocument.Parse(await GetAsync(client, "/gw/sa/?command=fetchInbox", access));

        Assert.Equal(0, inbox.RootElement.GetProperty("status").GetInt32());
        var data = inbox.RootElement.GetProperty("data");
        Assert.Equal(2, data.GetProperty("unread").GetInt32());
        var items = data.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal([second, first], items.Select(item => item.GetProperty("id").GetInt64()));
        Assert.All(items, item =>
        {
            Assert.Equal(["sendTime", "title", "content", "sender", "id", "read"], item.EnumerateObject().Select(field => field.Name));
            Assert.Equal("Hệ thống", item.GetProperty("sender").GetString());
            Assert.False(item.GetProperty("read").GetBoolean());
            // MILLISECONDS: new Date(sendTime) (MessagePopup.ts:169).
            Assert.InRange(item.GetProperty("sendTime").GetInt64(), before - 1_000, after + 1_000);
        });
        Assert.Equal(("Quà tặng", "Nội dung thư"), (items[0].GetProperty("title").GetString(), items[0].GetProperty("content").GetString()));

        // The other player's inbox is its own: empty.
        Assert.Equal(EmptyInbox, await GetAsync(client, "/gw/sa/?command=fetchInbox", other));
    }

    [Fact]
    public async Task A_mail_is_read_and_deleted_for_its_player_alone_with_the_answers_the_client_reads()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "mail00010");
        var other = await SignUpAsync(client, "mail00011");
        var mailbox = new LobbyMailbox(api.Db.App);
        var first = await SendAsync(mailbox, "mail00010", "một");
        var second = await SendAsync(mailbox, "mail00010", "hai");

        // Another player: not found, nothing changes.
        Assert.Equal(Refused(NoSuchMail), await GetAsync(client, $"/gw/sa/?command=readMessage&id={first}", other));
        Assert.Equal(Refused(NoSuchMail), await GetAsync(client, $"/gw/sa/?command=deleteMessage&id={second}", other));

        Assert.Equal(Succeeded, await GetAsync(client, $"/gw/sa/?command=readMessage&id={first}", access));
        Assert.Equal(Succeeded, await GetAsync(client, $"/gw/sa/?command=deleteMessage&id={second}", access));
        // Sent again (another tab, a lost answer): the same success.
        Assert.Equal(Succeeded, await GetAsync(client, $"/gw/sa/?command=readMessage&id={first}", access));
        Assert.Equal(Succeeded, await GetAsync(client, $"/gw/sa/?command=deleteMessage&id={second}", access));
        // A deleted mail is no longer the player's to read.
        Assert.Equal(Refused(NoSuchMail), await GetAsync(client, $"/gw/sa/?command=readMessage&id={second}", access));

        using var inbox = JsonDocument.Parse(await GetAsync(client, "/gw/sa/?command=fetchInbox", access));
        var data = inbox.RootElement.GetProperty("data");
        Assert.Equal(0, data.GetProperty("unread").GetInt32());
        var item = Assert.Single(data.GetProperty("items").EnumerateArray());
        Assert.Equal((first, true), (item.GetProperty("id").GetInt64(), item.GetProperty("read").GetBoolean()));
    }

    /// <summary>The client sends the id it was given (MessageItemView.ts: "%messageID%"): anything else is no request of its own.</summary>
    [Theory]
    [InlineData("readMessage", "")]
    [InlineData("readMessage", "&id=")]
    [InlineData("readMessage", "&id=abc")]
    [InlineData("readMessage", "&id=0")]
    [InlineData("readMessage", "&id=-1")]
    [InlineData("readMessage", "&id=%2B1")]
    [InlineData("readMessage", "&id=1&id=2")]
    [InlineData("readMessage", "&id=1234567890123456789")]
    [InlineData("deleteMessage", "")]
    [InlineData("deleteMessage", "&id=1.0")]
    [InlineData("deleteMessage", "&id=%201")]
    public async Task An_id_the_client_never_sends_is_refused(string command, string query)
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "mail00020");

        Assert.Equal(Refused(IdentityMessages.Unsupported), await GetAsync(client, $"/gw/sa/?command={command}{query}", access));
    }

    [Fact]
    public async Task The_news_answers_the_twenty_newest_in_milliseconds_and_marks_them_seen()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "mail00030");
        var news = new LobbyNews(api.Db.App);
        var before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        for (var i = 1; i <= 21; i++)
        {
            await news.PublishAsync($"tin {i}", $"nội dung {i}", i == 21 ? "https://varder4.online/khai-truong" : null, "hung", Ct);
        }

        var after = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var player = await api.Db.ScalarAsync<long>("SELECT id FROM identity.player WHERE username = 'mail00030'");

        // Another list than the client's own: empty, and nothing is marked.
        Assert.Equal("""{"status":0,"data":{"items":[]}}""", await GetAsync(client, "/gw/sa/?command=getTopNews&type=1", access));
        Assert.Equal(0L, await api.Db.ScalarAsync<long>($"SELECT count(*) FROM lobby.player_setting WHERE player_id = {player}"));

        using var list = JsonDocument.Parse(await GetAsync(client, "/gw/sa/?command=getTopNews&type=2", access));

        Assert.Equal(0, list.RootElement.GetProperty("status").GetInt32());
        var items = list.RootElement.GetProperty("data").GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(Enumerable.Range(2, 20).Reverse().Select(i => $"tin {i}"), items.Select(item => item.GetProperty("title").GetString()));
        Assert.All(items, item =>
        {
            Assert.Equal(["title", "content", "url", "createdTime"], item.EnumerateObject().Select(field => field.Name));
            // MILLISECONDS: new Date(createdTime) (MessagePopup.ts:129).
            Assert.InRange(item.GetProperty("createdTime").GetInt64(), before - 1_000, after + 1_000);
        });
        Assert.Equal(("https://varder4.online/khai-truong", ""), (items[0].GetProperty("url").GetString(), items[1].GetProperty("url").GetString()));
        Assert.Equal(1L, await api.Db.ScalarAsync<long>($"SELECT count(*) FROM lobby.player_setting WHERE player_id = {player} AND news_seen_at IS NOT NULL"));
    }

    /// <summary>An unknown token: status 500 on every mail call — the client refreshes and sends again — before anything is read or written.</summary>
    [Fact]
    public async Task An_unknown_token_gets_status_500_on_every_mail_call_and_nothing_changes()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "mail00040");
        var mail = await SendAsync(new LobbyMailbox(api.Db.App), "mail00040", "một");
        await new LobbyNews(api.Db.App).PublishAsync("tin", "nội dung", null, "hung", Ct);
        var garbage = "at_" + new string('A', 43);

        foreach (var path in new[] { "fetchInbox", $"readMessage&id={mail}", $"deleteMessage&id={mail}", "getTopNews&type=2" })
        {
            Assert.StartsWith("""{"status":500,""", await GetAsync(client, "/gw/sa/?command=" + path, garbage), StringComparison.Ordinal);
            Assert.StartsWith("""{"status":500,""", await GetAsync(client, "/gw/sa/?command=" + path, null), StringComparison.Ordinal);
        }

        Assert.Equal(0L, await api.Db.ScalarAsync<long>("SELECT count(*) FROM lobby.player_setting"));
        using var inbox = JsonDocument.Parse(await GetAsync(client, "/gw/sa/?command=fetchInbox", access));
        Assert.Equal(1, inbox.RootElement.GetProperty("data").GetProperty("unread").GetInt32());
    }

    private static async Task<long> SendAsync(LobbyMailbox mailbox, string username, string title) =>
        Assert.IsType<MailSending.Sent>(await mailbox.SendAsync(username, title, "Nội dung thư", "hung", Ct)).MailId;

    private static string Refused(string message) => "{\"status\":1,\"data\":{\"message\":" + JsonSerializer.Serialize(message) + "}}";

    private static async Task<string> SignUpAsync(HttpClient client, string username)
    {
        using var response = await client.PostAsJsonAsync("/id", new { command = "register", username, password = "secret123", displayName = username + "x" }, Ct);
        using var reply = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return reply.RootElement.GetProperty("data").GetProperty("accessToken").GetString()!;
    }

    private static async Task<string> GetAsync(HttpClient client, string path, string? accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (accessToken is not null)
        {
            // Raw, no "Bearer": GameHTTPNetwork.ts:154.
            request.Headers.TryAddWithoutValidation("Authorization", accessToken);
        }

        using var response = await client.SendAsync(request, Ct);
        // HTTP 200 whatever the outcome: on any other code the client shows a generic error, or nothing.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(Ct);
    }
}
