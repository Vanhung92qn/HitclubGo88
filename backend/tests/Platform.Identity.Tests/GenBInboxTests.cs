using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The generation-B inbox (ticket C, C1; docs/cong/go88/HOP-DONG-DANG-NHAP.md §4.7) through the real API of a hitclub portal, on a real
/// database, each call as T621/PopupMail.ts and GamePlayManager.getInbox send it: a POST with the session in <c>X-TOKEN</c> and a JSON
/// Content-Type, the list's <c>{"from":0,"size":1000}</c>, a read's or a delete's <c>{"id": n}</c>, the count's empty body. Every key as
/// ItemMail reads it, every mail against its row in <c>lobby.mail</c>, the session holder's mail alone, and no data for a session the server
/// does not know.
/// </summary>
public sealed class GenBInboxTests(PostgresFixture fixture)
{
    private const string Password = "secret123";

    private const string ListBody = """{"from":0,"size":1000}""";

    private static readonly string[] MailKeys = ["id", "type", "title", "description", "content", "status", "created_time"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/ahit")]
    [InlineData("/8go88")]
    public async Task The_profile_names_the_inbox_s_five_calls_on_the_portal_s_own_origin(string configName)
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "inboxprof01", "inboxshowpf1");

        using var profile = JsonDocument.Parse(await client.GetStringAsync(new Uri(configName + "?key=1", UriKind.Relative), Ct));
        var inbox = profile.RootElement.GetProperty("inbox");
        AssertKeys(inbox, "list", "system", "read", "delete", "count");
        Assert.Equal("https://lab.example/api/inbox/user", inbox.GetProperty("list").GetString());
        Assert.Equal("https://lab.example/api/inbox/system", inbox.GetProperty("system").GetString());
        Assert.Equal("https://lab.example/api/inbox/read", inbox.GetProperty("read").GetString());
        Assert.Equal("https://lab.example/api/inbox/delete", inbox.GetProperty("delete").GetString());
        Assert.Equal("https://lab.example/api/inbox/count", inbox.GetProperty("count").GetString());

        // Each answers at the path the profile names, as the session holder's call.
        foreach (var key in new[] { "list", "system" })
        {
            using var reply = await PostAsync(client, new Uri(inbox.GetProperty(key).GetString()!).AbsolutePath, me.Session, ListBody);
            Assert.Empty(AssertMails(reply));
        }

        using var count = await PostAsync(client, new Uri(inbox.GetProperty("count").GetString()!).AbsolutePath, me.Session, "");
        Assert.Equal((0, 0), AssertCount(count));
    }

    /// <summary>
    /// The list: the session holder's mails not deleted, newest first, each a USER mail with its status, its title as its heading and
    /// its time in Vietnam's — another player's never. The system list is empty, but there: the client shows the list only once it answers.
    /// </summary>
    [Fact]
    public async Task The_list_is_the_session_holders_mails_newest_first_each_as_the_item_reads_it_and_the_system_list_is_empty()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "inboxlist01", "inboxshowls1");
        var other = await SignUpAsync(api, "inboxlist02", "inboxshowls2");
        var mailbox = api.Services.GetRequiredService<LobbyMailbox>();
        var first = await SendAsync(mailbox, "inboxlist01", "Chào mừng", "Chúc bạn chơi vui.\n[link=lab.example]Trang chủ[/link]");
        var second = await SendAsync(mailbox, "inboxlist01", "Nổ hũ", "Bạn nhận <gc>CODE1</gc>.");
        var theirs = await SendAsync(mailbox, "inboxlist02", "Thư của người khác", "Không phải của bạn.");
        var deleted = await SendAsync(mailbox, "inboxlist01", "Đã xoá", "Không còn hiện.");
        Assert.True(await mailbox.MarkReadAsync(me.PlayerId, first, Ct));
        Assert.True(await mailbox.DeleteAsync(me.PlayerId, deleted, Ct));

        using var list = await PostAsync(client, "/api/inbox/user", me.Session, ListBody);

        var mails = AssertMails(list);
        Assert.Equal([second, first], mails.Select(mail => mail.GetProperty("id").GetInt64()));
        await AssertMailAsync(api.Db, mails[0], second, "Nổ hũ", "Bạn nhận <gc>CODE1</gc>.", "UNREAD");
        await AssertMailAsync(api.Db, mails[1], first, "Chào mừng", "Chúc bạn chơi vui.\n[link=lab.example]Trang chủ[/link]", "READ");

        using var system = await PostAsync(client, "/api/inbox/system", me.Session, ListBody);
        Assert.Empty(AssertMails(system));

        // The other player's list is its own.
        using var theirList = await PostAsync(client, "/api/inbox/user", other.Session, ListBody);
        Assert.Equal([theirs], AssertMails(theirList).Select(mail => mail.GetProperty("id").GetInt64()));
    }

    /// <summary>
    /// A read and a delete change the session holder's mail alone: another player's id, or a body without one, is a 404 that changes no
    /// row. The count is the unread mails not deleted, read with the client's empty body.
    /// </summary>
    [Fact]
    public async Task Read_and_delete_change_the_session_holders_mail_alone_and_the_count_follows_them()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "inboxrw01", "inboxshowrw1");
        var other = await SignUpAsync(api, "inboxrw02", "inboxshowrw2");
        var mailbox = api.Services.GetRequiredService<LobbyMailbox>();
        var older = await SendAsync(mailbox, "inboxrw01", "Một", "Thư một.");
        var newer = await SendAsync(mailbox, "inboxrw01", "Hai", "Thư hai.");
        var theirs = await SendAsync(mailbox, "inboxrw02", "Của người khác", "Không phải của bạn.");

        using (var count = await PostAsync(client, "/api/inbox/count", me.Session, ""))
        {
            Assert.Equal((2, 0), AssertCount(count));
        }

        using (var read = await PostAsync(client, "/api/inbox/read", me.Session, $$"""{"id":{{newer}}}"""))
        {
            AssertDone(read);
        }

        Assert.Equal(1, await api.Db.ScalarAsync<long>($"SELECT count(*) FROM lobby.mail WHERE id = {newer} AND read_at IS NOT NULL"));
        using (var count = await PostAsync(client, "/api/inbox/count", me.Session, ""))
        {
            Assert.Equal((1, 0), AssertCount(count));
        }

        // Read again: no failure, the first time kept.
        using (var again = await PostAsync(client, "/api/inbox/read", me.Session, $$"""{"id":{{newer}}}"""))
        {
            AssertDone(again);
        }

        // Another player's mail, by its id, with this session: refused, and its row as it was.
        foreach (var path in new[] { "/api/inbox/read", "/api/inbox/delete" })
        {
            using var refused = await PostAsync(client, path, me.Session, $$"""{"id":{{theirs}}}""");
            AssertNoSuchMail(refused);
        }

        Assert.Equal(1, await api.Db.ScalarAsync<long>($"SELECT count(*) FROM lobby.mail WHERE id = {theirs} AND read_at IS NULL AND deleted_at IS NULL"));

        // A body that names no mail.
        foreach (var body in new[] { "", "{}", """{"id":"x"}""", "[1]" })
        {
            using var refused = await PostAsync(client, "/api/inbox/read", me.Session, body);
            AssertNoSuchMail(refused);
        }

        using (var delete = await PostAsync(client, "/api/inbox/delete", me.Session, $$"""{"id":{{older}}}"""))
        {
            AssertDone(delete);
        }

        Assert.Equal(1, await api.Db.ScalarAsync<long>($"SELECT count(*) FROM lobby.mail WHERE id = {older} AND deleted_at IS NOT NULL"));
        using (var list = await PostAsync(client, "/api/inbox/user", me.Session, ListBody))
        {
            Assert.Equal([newer], AssertMails(list).Select(mail => mail.GetProperty("id").GetInt64()));
        }

        using (var count = await PostAsync(client, "/api/inbox/count", me.Session, ""))
        {
            Assert.Equal((0, 0), AssertCount(count));
        }

        // The other player's own: still one unread.
        using var theirCount = await PostAsync(client, "/api/inbox/count", other.Session, "");
        Assert.Equal((1, 0), AssertCount(theirCount));
    }

    /// <summary>Every call asks a session as every signed-in call does: none, or one the server does not know, is a 401 without <c>data</c>.</summary>
    [Fact]
    public async Task No_session_is_a_401_without_data_on_every_inbox_call_and_a_foreign_page_is_refused()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "inboxnone01", "inboxshownn1");
        var mail = await SendAsync(api.Services.GetRequiredService<LobbyMailbox>(), "inboxnone01", "Một", "Thư một.");

        foreach (var path in new[] { "/api/inbox/user", "/api/inbox/system", "/api/inbox/read", "/api/inbox/delete", "/api/inbox/count" })
        {
            foreach (var session in new[] { null, "", "rt_not-a-session" })
            {
                using var refused = await PostAsync(client, path, session, $$"""{"id":{{mail}}}""");
                var root = refused.RootElement;
                AssertKeys(root, "status", "code", "message");
                Assert.Equal("FAIL", root.GetProperty("status").GetString());
                Assert.Equal(401, root.GetProperty("code").GetInt32());
                Assert.Equal(IdentityMessages.SessionEnded, root.GetProperty("message").GetString());
            }

            // A page of another site, carrying a session it should not have: refused before anything runs.
            using var foreign = await PostAsync(client, path, me.Session, $$"""{"id":{{mail}}}""", origin: "https://elsewhere.example");
            Assert.Equal(403, foreign.RootElement.GetProperty("code").GetInt32());
        }

        Assert.Equal(1, await api.Db.ScalarAsync<long>($"SELECT count(*) FROM lobby.mail WHERE id = {mail} AND read_at IS NULL AND deleted_at IS NULL"));
    }

    /// <summary>A mail against its row: the client's seven keys, its id, title as heading too, content, status and time in Vietnam's.</summary>
    private static async Task AssertMailAsync(TestDatabase db, JsonElement mail, long id, string title, string content, string status)
    {
        AssertKeys(mail, MailKeys);
        Assert.Equal(id, mail.GetProperty("id").GetInt64());
        Assert.Equal("USER", mail.GetProperty("type").GetString());
        Assert.Equal(title, mail.GetProperty("title").GetString());
        Assert.Equal(title, mail.GetProperty("description").GetString());
        Assert.Equal(content, mail.GetProperty("content").GetString());
        Assert.Equal(status, mail.GetProperty("status").GetString());
        // The database's own reading of the row's instant in Vietnam's zone: an instant written in UTC, or in the server's zone, fails here.
        Assert.Equal(
            await db.ScalarAsync<string>($"SELECT to_char(sent_at AT TIME ZONE 'Asia/Ho_Chi_Minh', 'DD/MM/YYYY HH24:MI:SS') FROM lobby.mail WHERE id = {id}"),
            mail.GetProperty("created_time").GetString());
    }

    /// <summary>A list's reply: <c>data</c> an array, besides the status every reply has.</summary>
    private static List<JsonElement> AssertMails(JsonDocument reply)
    {
        var root = reply.RootElement;
        AssertKeys(root, "status", "code", "message", "data");
        Assert.Equal("OK", root.GetProperty("status").GetString());
        Assert.Equal(200, root.GetProperty("code").GetInt32());
        return [.. root.GetProperty("data").EnumerateArray()];
    }

    private static (int User, int System) AssertCount(JsonDocument reply)
    {
        var root = reply.RootElement;
        AssertKeys(root, "status", "code", "message", "data");
        Assert.Equal("OK", root.GetProperty("status").GetString());
        var count = Assert.Single(root.GetProperty("data").EnumerateArray());
        AssertKeys(count, "inbox_user", "inbox_system");
        return (count.GetProperty("inbox_user").GetInt32(), count.GetProperty("inbox_system").GetInt32());
    }

    /// <summary>A read's or a delete's success: a <c>message</c> (PopupMail.ts:150 reads it), no <c>data</c>.</summary>
    private static void AssertDone(JsonDocument reply)
    {
        var root = reply.RootElement;
        AssertKeys(root, "status", "code", "message");
        Assert.Equal("OK", root.GetProperty("status").GetString());
        Assert.Equal(200, root.GetProperty("code").GetInt32());
        Assert.Equal("", root.GetProperty("message").GetString());
    }

    private static void AssertNoSuchMail(JsonDocument reply)
    {
        var root = reply.RootElement;
        AssertKeys(root, "status", "code", "message");
        Assert.Equal("FAIL", root.GetProperty("status").GetString());
        Assert.Equal(404, root.GetProperty("code").GetInt32());
        Assert.Equal("Thư không tồn tại", root.GetProperty("message").GetString());
    }

    private static async Task<long> SendAsync(LobbyMailbox mailbox, string username, string title, string content) =>
        Assert.IsType<MailSending.Sent>(await mailbox.SendAsync(username, title, content, "the tests", Ct)).MailId;

    /// <summary>As GameHTTPManager.sendPostHttpRequest sends it (T606/GameHTTPManager.ts:181-241): the body, a JSON Content-Type, X-TOKEN.</summary>
    private static async Task<JsonDocument> PostAsync(HttpClient client, string path, string? session, string body, string? origin = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative))
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        if (session is not null)
        {
            request.Headers.TryAddWithoutValidation("X-TOKEN", session);
        }

        if (origin is not null)
        {
            request.Headers.TryAddWithoutValidation("Origin", origin);
        }

        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType?.ToString());
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>Exactly these keys, spelled exactly so: a renamed or extra key fails here, not in the client.</summary>
    private static void AssertKeys(JsonElement element, params string[] keys) =>
        Assert.Equal(keys.Order(StringComparer.Ordinal), element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));

    private async Task<ApiOverDatabase> ApiAsync() =>
        new(
            await fixture.CreateDatabaseAsync(),
            null,
            new Dictionary<string, string?> { [Portal.ConfigurationKey] = "hitclub", ["Identity:RegistrationOpen"] = "false" },
            s => s.AddSingleton<IPortalStampReader>(new HitclubStamp()));

    /// <summary>A player and its session: what login hands the client as <c>session_id</c>, the login's refresh token.</summary>
    private static async Task<(long PlayerId, string Session)> SignUpAsync(ApiOverDatabase api, string username, string displayName)
    {
        var signedUp = await api.Services.GetRequiredService<IIdentityService>()
            .SignUpAsync(new SignupRequest(username, Password, displayName, null, new ClientInfo(null, null, null, null)), Ct);
        var signedIn = signedUp.Value ?? throw new InvalidOperationException(signedUp.Error!.Message);
        return (signedIn.PlayerId, signedIn.Tokens.RefreshToken);
    }

    private sealed class HitclubStamp : IPortalStampReader
    {
        public Task<string?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<string?>("hitclub");
    }
}
