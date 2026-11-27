using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Giftcodes;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The giftcode tab of the client's top-up popup through the real API (docs/THIET-KE-GIFTCODE.md §3): <c>POST /gw/paygate/</c> with the
/// JSON body GiftCodeView.ts:114-133 sends (web and native names), answered status 0 with the popup's words when taken, status 1 with a
/// toast's words when not — HTTP 200 and never status 500 (which the client reads as "refresh the token" and sends again). A body that is
/// not JSON is refused before anything is read; the coins are the access token's player's.
/// </summary>
public sealed class GiftcodeEndpointContractTests(PostgresFixture fixture)
{
    private const string Unsupported = "Chức năng này chưa được hỗ trợ.";

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("preUseGiftCodeWeb")]
    [InlineData("preUseGiftCode")]
    public async Task A_code_is_taken_with_the_popups_words_then_told_as_taken(string command)
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "gift00001");
        await CampaignAsync(api.Db, "TET2027", 50_000);

        Assert.Equal(
            "{\"status\":0,\"data\":{\"message\":" + JsonSerializer.Serialize("Nhận giftcode thành công! Bạn được cộng 50.000đ vào tài khoản.") + "}}",
            await PostAsync(client, JsonBody(command, "tet2027"), access));
        Assert.Equal(10_050_000L, await GoldAsync(api, "gift00001"));

        var at = await api.Db.ScalarAsync<DateTime>("SELECT redeemed_at FROM game.giftcode_redemption");
        var when = TimeZoneInfo.ConvertTime(new DateTimeOffset(at, TimeSpan.Zero), Calendar.TimeZone).ToString("HH:mm dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(Refused($"Bạn đã nhận giftcode này rồi: +50.000đ lúc {when}."), await PostAsync(client, JsonBody(command, "TET2027"), access));
        Assert.Equal(10_050_000L, await GoldAsync(api, "gift00001"));
        Assert.Equal(1L, await api.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.Giftcode}"));
    }

    [Fact]
    public async Task A_code_that_is_not_one_is_a_toast_and_moves_nothing()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "gift00002");

        Assert.Equal(Refused("Mã giftcode không đúng. Vui lòng kiểm tra lại."), await PostAsync(client, JsonBody("preUseGiftCodeWeb", "NOPE2027"), access));
        Assert.Equal(10_000_000L, await GoldAsync(api, "gift00002"));
        Assert.Equal(1L, await api.Db.ScalarAsync<long>("SELECT count(*) FROM game.giftcode_miss"));
    }

    /// <summary>
    /// Not JSON (a page of another site posts text/plain without a preflight), not an object, another command: "not supported", and the
    /// code is never looked up — not even a miss is written.
    /// </summary>
    [Theory]
    [InlineData("text/plain", "{\"command\":\"preUseGiftCodeWeb\",\"code\":\"TET2027\"}")]
    [InlineData("application/x-www-form-urlencoded", "command=preUseGiftCodeWeb&code=TET2027")]
    [InlineData("application/json", "[\"preUseGiftCodeWeb\",\"TET2027\"]")]
    [InlineData("application/json", "{\"command\":\"useGiftCode\",\"code\":\"TET2027\"}")]
    [InlineData("application/json", "{\"command\":\"preUseGiftCodeWeb\",")]
    public async Task A_body_the_client_never_sends_is_not_supported_and_reads_no_code(string contentType, string body)
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "gift00003");
        await CampaignAsync(api.Db, "TET2027", 50_000);

        Assert.Equal(Refused(Unsupported), await PostAsync(client, new StringContent(body, Encoding.UTF8, contentType), access));
        Assert.Equal(10_000_000L, await GoldAsync(api, "gift00003"));
        Assert.Equal(0L, await api.Db.ScalarAsync<long>("SELECT count(*) FROM game.giftcode_miss"));
    }

    /// <summary>An unknown token: status 500 (the client refreshes it and sends again) before anything is read or moved.</summary>
    [Fact]
    public async Task An_unknown_token_gets_status_500_and_moves_nothing()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        await SignUpAsync(client, "gift00004");
        await CampaignAsync(api.Db, "TET2027", 50_000);

        Assert.StartsWith("""{"status":500,""", await PostAsync(client, JsonBody("preUseGiftCodeWeb", "TET2027"), "at_" + new string('A', 43)), StringComparison.Ordinal);
        Assert.Equal(0L, await api.Db.ScalarAsync<long>("SELECT count(*) FROM game.giftcode_redemption"));
    }

    private static StringContent JsonBody(string command, string code) =>
        new(JsonSerializer.Serialize(new { command, code, hash = "d41d8cd98f00b204e9800998ecf8427e" }), Encoding.UTF8, "application/json");

    private static string Refused(string message) => "{\"status\":1,\"data\":{\"message\":" + JsonSerializer.Serialize(message) + "}}";

    private static async Task CampaignAsync(TestDatabase db, string code, long amount)
    {
        var now = new DateTimeOffset(await db.ScalarAsync<DateTime>("SELECT clock_timestamp()"), TimeSpan.Zero);
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var actor = await db.ScalarAsync<long>(
            """
            INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret)
            VALUES ('owner', 'Owner', repeat('h', 20), decode(repeat('00', 40), 'hex'))
            RETURNING id
            """);
        var rules = new GiftcodeCampaignRules(amount, amount, now.AddHours(-1), now.AddDays(1), null, null, null, null, 1, null, null, false, null, null);
        var made = await new GiftcodeAdmin(backoffice, Calendar, TimeProvider.System).CreateAsync(
            Guid.NewGuid(),
            new GiftcodeCampaignInput("Lì xì Tết", null, GiftcodeKind.Shared, rules, true, new GiftcodeCodesInput(code, 1, 10, null, 100, null)),
            actor,
            "owner",
            null,
            Ct);
        Assert.Equal(GiftcodeAdminResult.Done, made.Result);
    }

    private static async Task<long> GoldAsync(ApiOverDatabase api, string username)
    {
        var playerId = await api.Db.ScalarAsync<long>($"SELECT id FROM identity.player WHERE username = '{username}'");
        return Assert.Single(await api.Db.Ledger.ReadPlayerBalancesAsync([playerId], Ct)).Gold;
    }

    private static async Task<string> SignUpAsync(HttpClient client, string username)
    {
        using var response = await client.PostAsJsonAsync("/id", new { command = "register", username, password = "secret123", displayName = username + "x" }, Ct);
        using var reply = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return reply.RootElement.GetProperty("data").GetProperty("accessToken").GetString()!;
    }

    private static async Task<string> PostAsync(HttpClient client, HttpContent content, string accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/gw/paygate/") { Content = content };
        // Raw, no "Bearer": GameHTTPNetwork.ts:261.
        request.Headers.TryAddWithoutValidation("Authorization", accessToken);
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(Ct);
    }
}
