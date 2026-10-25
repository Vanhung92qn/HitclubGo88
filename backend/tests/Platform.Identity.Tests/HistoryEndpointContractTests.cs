using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using TaiXiuDice = Games.TaiXiu.Dice;
using TaiXiuSide = Games.TaiXiu.Side;

namespace Platform.Identity.Tests;

/// <summary>
/// The profile popup's game history through the real API (docs/HOP-DONG-TAI-KHOAN-SANH.md §2): the page of rounds
/// GameHistoryPopup.ts reads — the rounds alone, never the safe nor the sign-up grant (the owner: "lịch sử chơi = lịch sử
/// cược") — the keep time PrivacySettings.ts reads and sets, and the cleanup whose answer the client reads at the TOP level;
/// each for the player of the access token only. The rounds are Tài Xỉu's, played through the real store on the API's database.
/// </summary>
public sealed class HistoryEndpointContractTests(PostgresFixture fixture)
{
    private const string ConfigPath = "/api100/gameapi/public/history/config";
    private const string CleanupPath = "/api100/gameapi/public/history/cleanup";
    private const string Json = "application/json; charset=utf-8";
    private const string Empty = """{"status":0,"data":{"items":[]}}""";
    private const string KeepsFifteen = """{"status":0,"data":{"timeCountDown":15}}""";

    /// <summary>Tài: 2 + 5 + 6 = 13.</summary>
    private static readonly TaiXiuDice Thirteen = new(2, 5, 6);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_page_answers_the_rounds_the_client_reads_newest_first_with_their_time_in_seconds()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var before = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var access = await SignUpAsync(client, "hist00001");
        var other = await SignUpAsync(client, "hist00002");
        var (tai, xiu) = (await PlayerAsync(api, "hist00001"), await PlayerAsync(api, "hist00002"));
        var world = new TaiXiuWorld(api.Db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var first = await PlayAsync(world, lease, tai, xiu);
        var second = await PlayAsync(world, lease, tai, xiu);
        var third = await PlayAsync(world, lease, tai, xiu);
        // Into the safe and back out: no bets, no lines.
        await GetAsync(client, "/gw/paygate/?command=cattienvaoket&money=1000", access);
        await GetAsync(client, "/gw/paygate/?command=withdraw&money=400", access);
        var after = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        using var page = JsonDocument.Parse(await GetAsync(client, Page(5, 0), access));

        Assert.Equal(0, page.RootElement.GetProperty("status").GetInt32());
        Assert.Equal([Won(third, 10_008_820), Won(second, 10_005_880), Won(first, 10_002_940)], Items(page));
        Assert.All(page.RootElement.GetProperty("data").GetProperty("items").EnumerateArray(), item =>
        {
            Assert.Equal(["createdTime", "serviceName", "description", "exchangeValue", "closingValue"], item.EnumerateObject().Select(field => field.Name));
            // SECONDS: the client multiplies by 1000 (GameHistoryPopup.ts:149-150).
            Assert.InRange(item.GetProperty("createdTime").GetInt64(), before - 1, after + 1);
        });

        // The client's skip is (page − 1) × limit (GameHistoryPopup.ts:133); a page past the last is empty.
        using var last = JsonDocument.Parse(await GetAsync(client, Page(2, 2), access));
        Assert.Equal([Won(first, 10_002_940)], Items(last));
        Assert.Equal(Empty, await GetAsync(client, Page(5, 5), access));

        // The other player's page is its own.
        using var others = JsonDocument.Parse(await GetAsync(client, Page(5, 0), other));
        Assert.Equal([Lost(third, 9_991_000), Lost(second, 9_994_000), Lost(first, 9_997_000)], Items(others));
    }

    /// <summary>The client asks for limit 5 and a skip of a multiple of 5: anything else is no request of its own.</summary>
    [Theory]
    [InlineData("&limit=0&skip=0&assetName=gold")]
    [InlineData("&limit=51&skip=0&assetName=gold")]
    [InlineData("&limit=9999999999&skip=0&assetName=gold")]
    [InlineData("&limit=&skip=0&assetName=gold")]
    [InlineData("&skip=0&assetName=gold")]
    [InlineData("&limit=5&assetName=gold")]
    [InlineData("&limit=5&skip=-1&assetName=gold")]
    [InlineData("&limit=5&skip=1.0&assetName=gold")]
    [InlineData("&limit=%2B5&skip=0&assetName=gold")]
    [InlineData("&limit=5&limit=5&skip=0&assetName=gold")]
    [InlineData("&limit=5&skip=100001&assetName=gold")]
    public async Task A_page_the_client_never_asks_for_is_refused(string query)
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "hist00003");

        Assert.Equal(Refused(IdentityMessages.Unsupported), await GetAsync(client, "/gw/sa/?command=fetch-user-transaction3" + query, access));
    }

    [Theory]
    [InlineData("&limit=1&skip=0&assetName=gold", 1)]
    [InlineData("&limit=50&skip=0&assetName=gold", 2)]
    [InlineData("&limit=50&skip=100000&assetName=gold", 0)]
    public async Task The_smallest_and_largest_page_are_answered(string query, int lines)
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "hist00004");
        await SignUpAsync(client, "hist00005");
        var world = new TaiXiuWorld(api.Db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var (tai, xiu) = (await PlayerAsync(api, "hist00004"), await PlayerAsync(api, "hist00005"));
        await PlayAsync(world, lease, tai, xiu);
        await PlayAsync(world, lease, tai, xiu);

        using var page = JsonDocument.Parse(await GetAsync(client, "/gw/sa/?command=fetch-user-transaction3" + query, access));

        Assert.Equal(0, page.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(lines, Items(page).Length);
    }

    /// <summary>The coins are "gold" (GameHistoryPopup.ts:133): no other asset has a history.</summary>
    [Theory]
    [InlineData("&limit=5&skip=0&assetName=xu")]
    [InlineData("&limit=5&skip=0&assetName=GOLD")]
    [InlineData("&limit=5&skip=0")]
    public async Task Another_asset_has_no_lines(string query)
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "hist00006");

        Assert.Equal(Empty, await GetAsync(client, "/gw/sa/?command=fetch-user-transaction3" + query, access));
    }

    /// <summary>PrivacySettings.ts:116-153: GET data.timeCountDown; POST {timeCountDown} as JSON — 15 until the player picks.</summary>
    [Fact]
    public async Task The_keep_time_reads_15_until_the_privacy_setting_sets_another_and_the_page_follows_it()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "hist00010");
        var other = await SignUpAsync(client, "hist00011");

        Assert.Equal(KeepsFifteen, await GetAsync(client, ConfigPath, access));
        Assert.Equal("""{"status":0,"data":{"timeCountDown":60}}""", await PostSettingAsync(client, access, Json, """{"timeCountDown":60}"""));
        Assert.Equal("""{"status":0,"data":{"timeCountDown":60}}""", await GetAsync(client, ConfigPath, access));
        Assert.Equal(KeepsFifteen, await GetAsync(client, ConfigPath, other));

        // 0 keeps nothing in view: the round of a moment ago is off the page — and back on it with 2.
        var world = new TaiXiuWorld(api.Db);
        var round = await PlayAsync(world, await world.LeaseAsync(cancellationToken: Ct), await PlayerAsync(api, "hist00010"), await PlayerAsync(api, "hist00011"));
        Assert.Equal("""{"status":0,"data":{"timeCountDown":0}}""", await PostSettingAsync(client, access, Json, """{"timeCountDown":0}"""));
        Assert.Equal(Empty, await GetAsync(client, Page(5, 0), access));
        Assert.Equal("""{"status":0,"data":{"timeCountDown":2}}""", await PostSettingAsync(client, access, Json, """{"timeCountDown":2}"""));
        using var page = JsonDocument.Parse(await GetAsync(client, Page(5, 0), access));
        Assert.Equal([Won(round, 10_002_940)], Items(page));
    }

    /// <summary>Only a JSON body of one of the four times: a page of another site can post text or a form without a preflight.</summary>
    [Theory]
    [InlineData(Json, """{"timeCountDown":5}""")]
    [InlineData(Json, """{"timeCountDown":"15"}""")]
    [InlineData(Json, """{"timeCountDown":15.5}""")]
    [InlineData(Json, """{"timeCountDown":null}""")]
    [InlineData(Json, """{"timeCountDown":-15}""")]
    [InlineData(Json, """[2]""")]
    [InlineData(Json, """{}""")]
    [InlineData(Json, "")]
    [InlineData(Json, "{")]
    [InlineData("text/plain; charset=utf-8", """{"timeCountDown":2}""")]
    [InlineData("application/x-www-form-urlencoded", "timeCountDown=2")]
    public async Task A_setting_the_client_never_sends_is_refused_and_changes_nothing(string contentType, string body)
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "hist00012");

        Assert.Equal(Refused(IdentityMessages.Unsupported), await PostSettingAsync(client, access, contentType, body));
        Assert.Equal(KeepsFifteen, await GetAsync(client, ConfigPath, access));
    }

    [Fact]
    public async Task A_setting_body_past_a_kilobyte_is_refused()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "hist00013");

        Assert.Equal(
            Refused(IdentityMessages.Unsupported),
            await PostSettingAsync(client, access, Json, "{\"timeCountDown\":2,\"pad\":\"" + new string('x', 1_024) + "\"}"));
        Assert.Equal(KeepsFifteen, await GetAsync(client, ConfigPath, access));
    }

    /// <summary>
    /// GameHistoryPopup.ts:100-117 reads code, status and message at the TOP level, and needs code 0 and status 0 to say
    /// "Xoá thành công lịch sử cược". Every round before it is gone from the page; one that ends after it shows.
    /// </summary>
    [Fact]
    public async Task The_cleanup_answers_code_status_and_message_at_the_top_and_hides_every_round_before_it()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "hist00020");
        var other = await SignUpAsync(client, "hist00021");
        var world = new TaiXiuWorld(api.Db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var (tai, xiu) = (await PlayerAsync(api, "hist00020"), await PlayerAsync(api, "hist00021"));
        var first = await PlayAsync(world, lease, tai, xiu);

        Assert.Equal(
            "{\"code\":0,\"status\":0,\"message\":" + JsonSerializer.Serialize("Xoá thành công lịch sử cược") + "}",
            await GetAsync(client, CleanupPath, access));

        Assert.Equal(Empty, await GetAsync(client, Page(5, 0), access));
        // The other player's history is untouched.
        using var others = JsonDocument.Parse(await GetAsync(client, Page(5, 0), other));
        Assert.Equal([Lost(first, 9_997_000)], Items(others));

        var second = await PlayAsync(world, lease, tai, xiu);
        using var page = JsonDocument.Parse(await GetAsync(client, Page(5, 0), access));
        Assert.Equal([Won(second, 10_005_880)], Items(page));
    }

    /// <summary>
    /// An unknown token: status 500 on every history call — the client refreshes its token and sends again
    /// (GameHTTPNetwork.ts:122-127) — before anything is read, set or cleared.
    /// </summary>
    [Fact]
    public async Task An_unknown_token_gets_status_500_on_every_history_call_and_nothing_is_set_or_cleared()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "hist00030");
        await SignUpAsync(client, "hist00031");
        var world = new TaiXiuWorld(api.Db);
        var round = await PlayAsync(world, await world.LeaseAsync(cancellationToken: Ct), await PlayerAsync(api, "hist00030"), await PlayerAsync(api, "hist00031"));
        var garbage = "at_" + new string('A', 43);

        Assert.StartsWith("""{"status":500,""", await GetAsync(client, Page(5, 0), garbage), StringComparison.Ordinal);
        Assert.StartsWith("""{"status":500,""", await GetAsync(client, ConfigPath, garbage), StringComparison.Ordinal);
        Assert.StartsWith("""{"status":500,""", await PostSettingAsync(client, garbage, Json, """{"timeCountDown":0}"""), StringComparison.Ordinal);
        Assert.StartsWith("""{"status":500,""", await PostSettingAsync(client, null, Json, """{"timeCountDown":0}"""), StringComparison.Ordinal);
        Assert.StartsWith("""{"status":500,""", await GetAsync(client, CleanupPath, garbage), StringComparison.Ordinal);
        Assert.StartsWith("""{"status":500,""", await GetAsync(client, CleanupPath, null), StringComparison.Ordinal);

        Assert.Equal(0L, await api.Db.ScalarAsync<long>("SELECT count(*) FROM lobby.player_setting"));
        Assert.Equal(KeepsFifteen, await GetAsync(client, ConfigPath, access));
        using var page = JsonDocument.Parse(await GetAsync(client, Page(5, 0), access));
        Assert.Equal([Won(round, 10_002_940)], Items(page));
    }

    /// <summary>GameConfigManager.ts:608: the client's own URL, with its page filled in.</summary>
    private static string Page(int limit, int skip) => $"/gw/sa/?command=fetch-user-transaction3&limit={limit}&skip={skip}&assetName=gold";

    /// <summary>Tài 6,000 against Xỉu 3,000, 13: 3,000 balanced back, 5,940 paid.</summary>
    private static (string Service, string Description, long Change, long Balance) Won(RoundRecord round, long balance) =>
        ("Tài Xỉu", $"#TX{round.Sid} - Đặt Tài(6,000), Hoàn 3,000, Kết quả : 2-5-6(Tài), Thắng 2,940", 2_940L, balance);

    private static (string Service, string Description, long Change, long Balance) Lost(RoundRecord round, long balance) =>
        ("Tài Xỉu", $"#TX{round.Sid} - Đặt Xỉu(3,000), Kết quả : 2-5-6(Tài), Thua 3,000", -3_000L, balance);

    private static (string Service, string Description, long Change, long Balance)[] Items(JsonDocument page) =>
        [.. page.RootElement.GetProperty("data").GetProperty("items").EnumerateArray().Select(item => (
            item.GetProperty("serviceName").GetString()!,
            item.GetProperty("description").GetString()!,
            item.GetProperty("exchangeValue").GetInt64(),
            item.GetProperty("closingValue").GetInt64()))];

    /// <summary>A signed-up player as the Tài Xỉu world bets for it: its id, the live login of its access token, its main account.</summary>
    private static async Task<TestPlayer> PlayerAsync(ApiOverDatabase api, string username)
    {
        var id = await api.Db.ScalarAsync<long>($"SELECT id FROM identity.player WHERE username = '{username}'");
        return new TestPlayer(
            id,
            await api.Db.ScalarAsync<long>($"SELECT max(id) FROM identity.login WHERE player_id = {id}"),
            new AccountId(await api.Db.ScalarAsync<long>($"SELECT id FROM ledger.account WHERE kind = {(short)AccountKind.PlayerMain} AND owner_id = {id}")));
    }

    /// <summary>One Tài Xỉu round, settled now: Tài 6,000 against Xỉu 3,000 and 13 — Tài nets +2,940, Xỉu −3,000.</summary>
    private static async Task<RoundRecord> PlayAsync(TaiXiuWorld world, TaiXiuLease lease, TestPlayer tai, TestPlayer xiu)
    {
        var round = await world.OpenAsync(lease, Ct);
        var bets = await world.Store.PostBetBatchAsync(
            TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(tai, TaiXiuSide.Tai, 6_000), TaiXiuWorld.Bet(xiu, TaiXiuSide.Xiu, 3_000)), Ct);
        Assert.Equal(2, bets.Taken.Count);
        await world.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        return round;
    }

    private static string Refused(string message) => "{\"status\":1,\"data\":{\"message\":" + JsonSerializer.Serialize(message) + "}}";

    private static async Task<string> SignUpAsync(HttpClient client, string username)
    {
        using var response = await client.PostAsJsonAsync("/id", new { command = "register", username, password = "secret123", displayName = username + "x" }, Ct);
        using var reply = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return reply.RootElement.GetProperty("data").GetProperty("accessToken").GetString()!;
    }

    private static Task<string> GetAsync(HttpClient client, string path, string? accessToken) =>
        SendAsync(client, new HttpRequestMessage(HttpMethod.Get, path), accessToken);

    /// <summary>As PrivacySettings.ts:141-153 sends it, through GameHTTPNetwork.sendPOST (:260-263) — with any body and type.</summary>
    private static Task<string> PostSettingAsync(HttpClient client, string? accessToken, string contentType, string body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, ConfigPath) { Content = new StringContent(body) };
        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        return SendAsync(client, request, accessToken);
    }

    private static async Task<string> SendAsync(HttpClient client, HttpRequestMessage request, string? accessToken)
    {
        using (request)
        {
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
}
