using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The generation-B quests (ticket C — C3a the calls, C3b the quests with a reward; docs/cong/go88/HOP-DONG-DANG-NHAP.md §4.8) through the real
/// API of a hitclub portal, on a real database, each call as the client sends it: the list's <c>"{}"</c> (T586/EventController.ts:151), the
/// count's empty body (T606/GamePlayManager.getCountEvents), a reward's <c>{code, type}</c> (T587/ItemData.ts:153-159). The catalog's eight
/// quests in their two groups, each with every key the popup and the lobby's badge read without a guard (ItemData.ts:53-127); a quest done is
/// paid once out of the promotion budget; a refusal says why, nothing paid.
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
            AssertNothingDone(list);
        }

        using (var count = await PostAsync(client, new Uri(quest.GetProperty("count").GetString()!).AbsolutePath, me.Session, ""))
        {
            AssertNothingDone(count);
        }

        using var reward = await PostAsync(client, new Uri(quest.GetProperty("reward").GetString()!).AbsolutePath, me.Session, """{"code":"q1","type":"DAILY"}""");
        AssertNoSuchQuest(reward);
    }

    /// <summary>
    /// The list and the count answer alike, whatever their body: <c>data[0]</c> with <c>daily</c> and <c>normal</c>, each
    /// <c>{total_start, total_finished, data}</c> — the popup reads <c>t.data[0].daily</c> and each <c>data.length</c>, the badge adds the
    /// totals (EventController.ts:157-173, GamePlayManager.getCountEvents). Each quest as initItem reads it (ItemData.ts:53-127): its code and
    /// group (sent back to claim it), title, content, reward, status, progress and target — <c>rolling</c> for the day's, <c>value</c> for a
    /// standing one —, and <c>game_id</c> only where a "Đi tới" button opens a tile (the client tests it for null and undefined, :96).
    /// </summary>
    [Fact]
    public async Task The_list_and_the_count_are_both_groups_with_every_quest_as_the_popup_reads_it_whatever_the_body()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "questlist01", "questshowls1");

        foreach (var path in new[] { "/api/quest/list", "/api/quest/count" })
        {
            foreach (var body in new[] { "{}", "", "[1]", "not json" })
            {
                using var reply = await PostAsync(client, path, me.Session, body);
                AssertNothingDone(reply);
            }
        }

        using var board = await PostAsync(client, "/api/quest/list", me.Session, "{}");
        var groups = board.RootElement.GetProperty("data")[0];
        var first = groups.GetProperty("daily").GetProperty("data")[0];
        AssertKeys(first, "code", "type", "title", "content", "amount", "status", "number", "rolling", "game_id");
        Assert.Equal(
            ("D1", "daily", "Tài Xỉu mỗi ngày", "Chơi 20 phiên Tài Xỉu", 20_000L, "START", 0L, 20L, "vgmn_100"),
            (first.GetProperty("code").GetString(), first.GetProperty("type").GetString(), first.GetProperty("title").GetString(),
             first.GetProperty("content").GetString(), first.GetProperty("amount").GetInt64(), first.GetProperty("status").GetString(),
             first.GetProperty("number").GetInt64(), first.GetProperty("rolling").GetInt64(), first.GetProperty("game_id").GetString()));
        var standing = groups.GetProperty("normal").GetProperty("data");
        AssertKeys(standing[0], "code", "type", "title", "content", "amount", "status", "number", "value", "game_id");
        var big = standing[1];
        AssertKeys(big, "code", "type", "title", "content", "amount", "status", "number", "value");
        Assert.Equal(
            ("N2", "normal", 200_000L, "START", 0L, 100_000_000L),
            (big.GetProperty("code").GetString(), big.GetProperty("type").GetString(), big.GetProperty("amount").GetInt64(), big.GetProperty("status").GetString(),
             big.GetProperty("number").GetInt64(), big.GetProperty("value").GetInt64()));
        // No content draws the top-up button in place of the quest's (ItemData.ts:46, :107-122).
        foreach (var item in groups.GetProperty("daily").GetProperty("data").EnumerateArray().Concat(standing.EnumerateArray()))
        {
            var content = item.GetProperty("content").GetString()!.ToLowerInvariant();
            Assert.DoesNotContain(TopUpWords, word => content.Contains(word, StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// D1 done — twenty Tài Xỉu rounds counted — is FINISHED (the badge's <c>total_finished</c>); its reward claimed as the popup sends it is
    /// "OK", the client's own words then (ItemData.ts:167): its 20.000 out of the promotion budget into the main account, the quest RECEIVED.
    /// Claimed again (an answer that never came): "OK", nothing paid twice.
    /// </summary>
    [Fact]
    public async Task A_quest_done_is_claimed_once_through_the_api_out_of_the_budget_and_shown_received()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "questpaid01", "questshowpd1");
        await FundAsync(api, 1_000_000);
        await TwentyTaiXiuRoundsAsync(api, me.PlayerId);
        var main = await api.Db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, me.PlayerId, Ct);
        var before = await api.Db.Ledger.GetBalanceAsync(main, Ct);

        using (var done = await PostAsync(client, "/api/quest/count", me.Session, ""))
        {
            AssertTotals(done, (4, 1), (3, 0));
            Assert.Equal(("FINISHED", 20L), StatusOf(done, "daily", "D1"));
        }

        using (var paid = await PostAsync(client, "/api/quest/reward", me.Session, """{"code":"D1","type":"daily"}"""))
        {
            AssertOk(paid);
        }

        Assert.Equal(before + 20_000, await api.Db.Ledger.GetBalanceAsync(main, Ct));
        Assert.Equal(980_000L, await BudgetAsync(api));
        using (var received = await PostAsync(client, "/api/quest/list", me.Session, "{}"))
        {
            AssertTotals(received, (4, 0), (3, 0));
            Assert.Equal(("RECEIVED", 20L), StatusOf(received, "daily", "D1"));
        }

        using (var again = await PostAsync(client, "/api/quest/reward", me.Session, """{"code":"D1","type":"daily"}"""))
        {
            AssertOk(again);
        }

        Assert.Equal(before + 20_000, await api.Db.Ledger.GetBalanceAsync(main, Ct));
        Assert.Equal(1L, await api.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.QuestReward}"));
    }

    /// <summary>
    /// A refusal is a FAIL whose message the client toasts (ItemData.ts:168-169), nothing paid: no such quest (an unknown code, a group the list
    /// never sends) 404; not done 409; the budget short 503, the quest still FINISHED; a claim whose outcome is not known — its key paid once for
    /// another reward — 500.
    /// </summary>
    [Fact]
    public async Task A_reward_refused_says_why_and_writes_nothing_to_the_ledger()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "questrwd01", "questshowrw1");
        var transactions = await api.Db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction");
        var entries = await api.Db.ScalarAsync<long>("SELECT count(*) FROM ledger.entry");

        foreach (var body in new[] { """{"code":"q1","type":"DAILY"}""", """{"code":"D1","type":"DAILY"}""", """{"code":"D1","type":"normal"}""", "{}", "", "not json" })
        {
            using var refused = await PostAsync(client, "/api/quest/reward", me.Session, body);
            AssertFail(refused, 404, "Nhiệm vụ không tồn tại");
        }

        using (var notDone = await PostAsync(client, "/api/quest/reward", me.Session, """{"code":"D1","type":"daily"}"""))
        {
            AssertFail(notDone, 409, "Nhiệm vụ chưa hoàn thành");
        }

        await TwentyTaiXiuRoundsAsync(api, me.PlayerId);
        using (var empty = await PostAsync(client, "/api/quest/reward", me.Session, """{"code":"D1","type":"daily"}"""))
        {
            AssertFail(empty, 503, "Quỹ nhiệm vụ tạm hết, vui lòng quay lại sau");
        }

        using (var still = await PostAsync(client, "/api/quest/list", me.Session, "{}"))
        {
            Assert.Equal(("FINISHED", 20L), StatusOf(still, "daily", "D1"));
        }

        Assert.Equal(transactions, await api.Db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction"));
        Assert.Equal(entries, await api.Db.ScalarAsync<long>("SELECT count(*) FROM ledger.entry"));

        // Paid once, then its reward changed by the owner: the key's other intent is refused by the ledger — unknown, never paid twice.
        await FundAsync(api, 100_000);
        using (var paid = await PostAsync(client, "/api/quest/reward", me.Session, """{"code":"D1","type":"daily"}"""))
        {
            AssertOk(paid);
        }

        await using (var change = api.Db.Admin.CreateCommand("UPDATE lobby.quest SET reward = 25000 WHERE code = 'D1'"))
        {
            await change.ExecuteNonQueryAsync(Ct);
        }

        using (var unknown = await PostAsync(client, "/api/quest/reward", me.Session, """{"code":"D1","type":"daily"}"""))
        {
            AssertFail(unknown, 500, "Có lỗi, vui lòng thử lại");
        }

        Assert.Equal(1L, await api.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.QuestReward}"));
        Assert.Equal(80_000L, await BudgetAsync(api));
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

    /// <summary>The words that turn a quest's button into the top-up popup's when it opens no tile (ItemData.ts:46).</summary>
    private static readonly string[] TopUpWords = ["ngân hàng", "1 pay", "cào thẻ", "thẻ cào", "momo", "codepay", "code pay", "tổng nạp"];

    /// <summary>
    /// The list's or the count's reply for a player who has played nothing: one board, the day's five quests then the three standing ones, each
    /// START at 0, every key there.
    /// </summary>
    private static void AssertNothingDone(JsonDocument reply)
    {
        AssertTotals(reply, (5, 0), (3, 0));
        var board = reply.RootElement.GetProperty("data")[0];
        foreach (var (name, codes) in new[] { ("daily", new[] { "D1", "D2", "D3", "D4", "D5" }), ("normal", ["N1", "N2", "N3"]) })
        {
            var items = board.GetProperty(name).GetProperty("data");
            Assert.Equal(codes, items.EnumerateArray().Select(item => item.GetProperty("code").GetString()));
            Assert.All(items.EnumerateArray(), item =>
            {
                Assert.Equal(name, item.GetProperty("type").GetString());
                Assert.Equal("START", item.GetProperty("status").GetString());
                Assert.Equal(0, item.GetProperty("number").GetInt64());
            });
        }
    }

    /// <summary>An OK board: one, its two groups with every key, the quests START and FINISHED of each counted as the badge counts them.</summary>
    private static void AssertTotals(JsonDocument reply, (int Start, int Finished) daily, (int Start, int Finished) standing)
    {
        var root = reply.RootElement;
        AssertKeys(root, "status", "code", "message", "data");
        Assert.Equal("OK", root.GetProperty("status").GetString());
        Assert.Equal(200, root.GetProperty("code").GetInt32());
        var board = Assert.Single(root.GetProperty("data").EnumerateArray());
        AssertKeys(board, "daily", "normal");
        foreach (var (name, totals) in new[] { ("daily", daily), ("normal", standing) })
        {
            var group = board.GetProperty(name);
            AssertKeys(group, "total_start", "total_finished", "data");
            Assert.Equal(JsonValueKind.Array, group.GetProperty("data").ValueKind);
            var statuses = group.GetProperty("data").EnumerateArray().Select(item => item.GetProperty("status").GetString()).ToList();
            Assert.Equal(totals, (group.GetProperty("total_start").GetInt32(), group.GetProperty("total_finished").GetInt32()));
            Assert.Equal(totals, (statuses.Count(status => status == "START"), statuses.Count(status => status == "FINISHED")));
        }
    }

    private static (string? Status, long Number) StatusOf(JsonDocument reply, string group, string code)
    {
        var item = Assert.Single(
            reply.RootElement.GetProperty("data")[0].GetProperty(group).GetProperty("data").EnumerateArray(),
            item => item.GetProperty("code").GetString() == code);
        return (item.GetProperty("status").GetString(), item.GetProperty("number").GetInt64());
    }

    private static void AssertOk(JsonDocument reply)
    {
        var root = reply.RootElement;
        AssertKeys(root, "status", "code", "message");
        Assert.Equal(("OK", 200, ""), (root.GetProperty("status").GetString(), root.GetProperty("code").GetInt32(), root.GetProperty("message").GetString()));
    }

    private static void AssertNoSuchQuest(JsonDocument reply) => AssertFail(reply, 404, "Nhiệm vụ không tồn tại");

    private static void AssertFail(JsonDocument reply, int code, string message)
    {
        var root = reply.RootElement;
        AssertKeys(root, "status", "code", "message");
        Assert.Equal(("FAIL", code, message), (root.GetProperty("status").GetString(), root.GetProperty("code").GetInt32(), root.GetProperty("message").GetString()));
    }

    /// <summary>The promotion budget filled as the operator's command fills it.</summary>
    private static async Task FundAsync(ApiOverDatabase api, long amount) =>
        Assert.IsType<PromoBudgetOutcome.Done>(
            await new PromoBudgetStore(api.Db.App, api.Db.Ledger, NullLogger<PromoBudgetStore>.Instance)
                .MoveAsync($"test-{Guid.NewGuid():N}", amount, "worker:tester", "the tests", Ct));

    private static async Task<long> BudgetAsync(ApiOverDatabase api) =>
        await api.Db.Ledger.GetBalanceAsync(await api.Db.Ledger.EnsureAccountAsync(AccountKind.PromoBudget, null, Ct), Ct);

    /// <summary>D1 done: twenty Tài Xỉu rounds (gid 100) of the player's counted today, as the store counts them.</summary>
    private static async Task TwentyTaiXiuRoundsAsync(ApiOverDatabase api, long playerId)
    {
        await using var insert = api.Db.Admin.CreateCommand(
            $"""
            INSERT INTO lobby.quest_round (player_id, reference_kind, round_id, game_id, ended_at, stake, net)
            SELECT {playerId}, {LedgerReferenceKind.GameRound}, 900000 + i, 100, now(), 1000, 0 FROM generate_series(1, 20) AS i
            """);
        Assert.Equal(20, await insert.ExecuteNonQueryAsync(Ct));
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
