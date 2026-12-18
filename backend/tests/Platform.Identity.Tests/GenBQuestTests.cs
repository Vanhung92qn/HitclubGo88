using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The generation-B quests (ticket C, C3a; docs/cong/go88/HOP-DONG-DANG-NHAP.md §4.8) through the real API of a hitclub portal, on a real
/// database, each call as the client sends it: the list's <c>"{}"</c> (T586/EventController.ts:151), the count's empty body
/// (T606/GamePlayManager.getCountEvents), a reward's <c>{code, type}</c> (T587/ItemData.ts:153-159). No quest yet: both groups there, empty,
/// every key the popup and the lobby's badge read without a guard; a reward refused, nothing paid.
/// </summary>
public sealed class GenBQuestTests(PostgresFixture fixture)
{
    private const string Password = "secret123";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/ahit")]
    [InlineData("/8go88")]
    public async Task The_profile_names_the_quests_three_calls_on_the_portal_s_own_origin_and_no_event(string configName)
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "questprof01", "questshowpf1");

        using var profile = JsonDocument.Parse(await client.GetStringAsync(new Uri(configName + "?key=1", UriKind.Relative), Ct));
        var quest = profile.RootElement.GetProperty("quest");
        AssertKeys(quest, "list", "reward", "count");
        Assert.Equal("https://lab.example/api/quest/list", quest.GetProperty("list").GetString());
        Assert.Equal("https://lab.example/api/quest/reward", quest.GetProperty("reward").GetString());
        Assert.Equal("https://lab.example/api/quest/count", quest.GetProperty("count").GetString());

        // The popup's "Sự kiện" tab reads lsEvents.length unguarded (T587/TabEventController.ts:42-52): there, an empty list.
        Assert.Equal("""{"lsEvents":[]}""", profile.RootElement.GetProperty("popupEventConfig").GetRawText());

        // Each answers at the path the profile names, as the session holder's call.
        using (var list = await PostAsync(client, new Uri(quest.GetProperty("list").GetString()!).AbsolutePath, me.Session, "{}"))
        {
            AssertNoQuest(list);
        }

        using (var count = await PostAsync(client, new Uri(quest.GetProperty("count").GetString()!).AbsolutePath, me.Session, ""))
        {
            AssertNoQuest(count);
        }

        using var reward = await PostAsync(client, new Uri(quest.GetProperty("reward").GetString()!).AbsolutePath, me.Session, """{"code":"q1","type":"DAILY"}""");
        AssertNoSuchQuest(reward);
    }

    /// <summary>
    /// The list and the count answer alike, whatever their body: <c>data[0]</c> with <c>daily</c> and <c>normal</c>, each
    /// <c>{total_start, total_finished, data}</c> at zero and an empty array — the popup reads <c>t.data[0].daily</c> and each
    /// <c>data.length</c>, the badge adds the totals (EventController.ts:157-173, GamePlayManager.getCountEvents).
    /// </summary>
    [Fact]
    public async Task The_list_and_the_count_are_both_groups_with_no_quest_whatever_the_body()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "questlist01", "questshowls1");

        foreach (var path in new[] { "/api/quest/list", "/api/quest/count" })
        {
            foreach (var body in new[] { "{}", "", "[1]", "not json" })
            {
                using var reply = await PostAsync(client, path, me.Session, body);
                AssertNoQuest(reply);
            }
        }
    }

    /// <summary>A reward asked for any quest is a 404 the client toasts (ItemData.ts:168-169): no quest to claim, nothing paid.</summary>
    [Fact]
    public async Task A_reward_is_refused_as_no_such_quest_and_writes_nothing_to_the_ledger()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "questrwd01", "questshowrw1");
        var transactions = await api.Db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction");
        var entries = await api.Db.ScalarAsync<long>("SELECT count(*) FROM ledger.entry");

        foreach (var body in new[] { """{"code":"q1","type":"DAILY"}""", """{"code":"q1","type":"NORMAL"}""", "{}", "" })
        {
            using var refused = await PostAsync(client, "/api/quest/reward", me.Session, body);
            AssertNoSuchQuest(refused);
        }

        Assert.Equal(transactions, await api.Db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction"));
        Assert.Equal(entries, await api.Db.ScalarAsync<long>("SELECT count(*) FROM ledger.entry"));
    }

    /// <summary>Every call asks a session as every signed-in call does: none, or one the server does not know, is a 401 without <c>data</c>.</summary>
    [Fact]
    public async Task No_session_is_a_401_without_data_on_every_quest_call_and_a_foreign_page_is_refused()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "questnone01", "questshownn1");

        foreach (var path in new[] { "/api/quest/list", "/api/quest/count", "/api/quest/reward" })
        {
            foreach (var session in new[] { null, "", "rt_not-a-session" })
            {
                using var refused = await PostAsync(client, path, session, "{}");
                var root = refused.RootElement;
                AssertKeys(root, "status", "code", "message");
                Assert.Equal("FAIL", root.GetProperty("status").GetString());
                Assert.Equal(401, root.GetProperty("code").GetInt32());
                Assert.Equal(IdentityMessages.SessionEnded, root.GetProperty("message").GetString());
            }

            // A page of another site, carrying a session it should not have: refused before anything runs.
            using var foreign = await PostAsync(client, path, me.Session, "{}", origin: "https://elsewhere.example");
            Assert.Equal(403, foreign.RootElement.GetProperty("code").GetInt32());
        }
    }

    /// <summary>The list's or the count's reply: one board, its two groups empty and every key there.</summary>
    private static void AssertNoQuest(JsonDocument reply)
    {
        var root = reply.RootElement;
        AssertKeys(root, "status", "code", "message", "data");
        Assert.Equal("OK", root.GetProperty("status").GetString());
        Assert.Equal(200, root.GetProperty("code").GetInt32());
        var board = Assert.Single(root.GetProperty("data").EnumerateArray());
        AssertKeys(board, "daily", "normal");
        foreach (var name in new[] { "daily", "normal" })
        {
            var group = board.GetProperty(name);
            AssertKeys(group, "total_start", "total_finished", "data");
            Assert.Equal(0, group.GetProperty("total_start").GetInt32());
            Assert.Equal(0, group.GetProperty("total_finished").GetInt32());
            Assert.Equal(JsonValueKind.Array, group.GetProperty("data").ValueKind);
            Assert.Equal(0, group.GetProperty("data").GetArrayLength());
        }
    }

    private static void AssertNoSuchQuest(JsonDocument reply)
    {
        var root = reply.RootElement;
        AssertKeys(root, "status", "code", "message");
        Assert.Equal("FAIL", root.GetProperty("status").GetString());
        Assert.Equal(404, root.GetProperty("code").GetInt32());
        Assert.Equal("Nhiệm vụ không tồn tại", root.GetProperty("message").GetString());
    }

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
