using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The generation-B safe over the real API against a real database (chat 03 of the fourth round, docs/cong/go88/HOP-DONG-DANG-NHAP.md
/// §2.9): the popup's two moves on the SAME <see cref="Platform.Infrastructure.Lobby.PlayerSafe"/> as Sunwin's paygate, whose own races,
/// repeats under one key and unknown outcomes are pinned by PlayerSafeTests. What is tested here is the door: the keys the popup reads,
/// the refusals it toasts, and that no refusal moves a coin.
/// </summary>
public sealed class GenBSafeTests(PostgresFixture fixture)
{
    private const string Fingerprint = "0123456789abcdef0123456789abcdef";
    private const string Password = "secret123";

    /// <summary>What sign-up grants (ApiOverDatabase's Identity:SignupGrant): the main balance every test here starts from.</summary>
    private const long Grant = 10_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_deposit_and_a_withdrawal_move_the_coins_and_answer_both_balances()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var playerId = await SignUpAsync(api, "genbsafe11", "genbsafeshow1");
        var session = await SignInAsync(api, client, "genbsafe11");

        using (var deposited = await TransferAsync(client, session, """{"amount":1000000,"type":"DEPOSIT","otp_code":"","isverifydevicewithdraw":-1,"os":"Windows","device":"Computer","fg":"x","browser":"chrome"}"""))
        {
            AssertBalances(deposited, Grant - 1_000_000, 1_000_000);
        }

        using (var withdrawn = await TransferAsync(client, session, """{"amount":400000,"type":"WITHDRAW","otp_code":"","isverifydevicewithdraw":-1}"""))
        {
            AssertBalances(withdrawn, Grant - 600_000, 600_000);
        }

        Assert.Equal((Grant - 600_000, 600_000L), await BalancesAsync(api, playerId));

        // Two transfers of the safe, each referenced as one (docs/HOP-DONG-TAI-KHOAN-SANH.md §1), and nothing else posted.
        Assert.Equal(2L, await api.Db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {(short)LedgerReferenceKind.SafeTransfer} AND reference_id = {playerId}"));

        // And the popup's own load now says the same two numbers.
        using var loaded = await PostAsync(client, session, "/api/pay/safe-load", "");
        AssertBalances(loaded, Grant - 600_000, 600_000);
    }

    [Fact]
    public async Task A_move_the_account_cannot_cover_is_refused_in_its_own_words_and_moves_nothing()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var playerId = await SignUpAsync(api, "genbsafe12", "genbsafeshow2");
        var session = await SignInAsync(api, client, "genbsafe12");

        using (var tooMuch = await TransferAsync(client, session, $$"""{"amount":{{Grant + 1}},"type":"DEPOSIT"}"""))
        {
            AssertRefused(tooMuch, "Vượt quá số tiền bạn có.");
        }

        using (var empty = await TransferAsync(client, session, """{"amount":1,"type":"WITHDRAW"}"""))
        {
            AssertRefused(empty, "Vượt quá số tiền bạn có trong két.");
        }

        Assert.Equal((Grant, 0L), await BalancesAsync(api, playerId));
        Assert.Equal(0L, await api.Db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {(short)LedgerReferenceKind.SafeTransfer}"));
    }

    [Theory]
    [InlineData("""{"amount":0,"type":"DEPOSIT"}""")]
    [InlineData("""{"amount":-5,"type":"DEPOSIT"}""")]
    [InlineData("""{"amount":1.5,"type":"DEPOSIT"}""")]
    [InlineData("""{"amount":9007199254740992,"type":"DEPOSIT"}""")]
    [InlineData("""{"type":"DEPOSIT"}""")]
    [InlineData("""{"amount":"1000","type":"DEPOSIT"}""")]
    public async Task An_amount_the_wire_cannot_carry_is_refused_before_the_ledger_is_asked(string body)
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var playerId = await SignUpAsync(api, "genbsafe13", "genbsafeshow3");
        var session = await SignInAsync(api, client, "genbsafe13");

        using var refused = await TransferAsync(client, session, body);

        AssertRefused(refused, "Vui lòng nhập số tiền hợp lệ.");
        Assert.Equal((Grant, 0L), await BalancesAsync(api, playerId));
        Assert.Equal(0L, await api.Db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {(short)LedgerReferenceKind.SafeTransfer}"));
    }

    [Fact]
    public async Task A_way_the_popup_never_sends_is_refused_and_so_is_a_call_without_a_live_session()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        await SignUpAsync(api, "genbsafe14", "genbsafeshow4");
        var session = await SignInAsync(api, client, "genbsafe14");

        using (var unknown = await TransferAsync(client, session, """{"amount":1000,"type":"TRANSFER"}"""))
        {
            AssertRefused(unknown, "Chức năng này chưa được hỗ trợ.");
        }

        using (var stale = await TransferAsync(client, "rt_not-a-session", """{"amount":1000,"type":"DEPOSIT"}"""))
        {
            AssertRefused(stale, "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.", 401);
        }

        // The check a withdrawal makes first: a live session is told the device is known (code 1, no OTP), an ended one gets words.
        using (var known = await PostAsync(client, session, "/api/pay/verify-device-withdraw", $$"""{"fg":"{{Fingerprint}}"}"""))
        {
            var root = known.RootElement;
            AssertKeys(root, "status", "code", "message");
            Assert.Equal(("OK", 1, ""), (root.GetProperty("status").GetString(), root.GetProperty("code").GetInt32(), root.GetProperty("message").GetString()));
        }

        using (var stale = await PostAsync(client, "rt_not-a-session", "/api/pay/verify-device-withdraw", """{"fg":"x"}"""))
        {
            AssertRefused(stale, "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.", 401);
        }
    }

    [Fact]
    public async Task Two_withdrawals_of_the_same_coins_let_exactly_one_through_and_never_overdraw()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var playerId = await SignUpAsync(api, "genbsafe15", "genbsafeshow5");
        var session = await SignInAsync(api, client, "genbsafe15");
        using (var deposited = await TransferAsync(client, session, """{"amount":1000000,"type":"DEPOSIT"}"""))
        {
            AssertBalances(deposited, Grant - 1_000_000, 1_000_000);
        }

        // Both ask for everything in the safe, at once: the ledger's non-negative rule decides, not a balance read before the move.
        var both = await Task.WhenAll(
            TransferAsync(client, session, """{"amount":1000000,"type":"WITHDRAW"}"""),
            TransferAsync(client, session, """{"amount":1000000,"type":"WITHDRAW"}"""));

        var passed = both.Count(reply => reply.RootElement.GetProperty("status").GetString() == "OK");
        foreach (var reply in both)
        {
            reply.Dispose();
        }

        Assert.Equal(1, passed);
        Assert.Equal((Grant, 0L), await BalancesAsync(api, playerId));
    }

    private static void AssertBalances(JsonDocument reply, long main, long safe)
    {
        var root = reply.RootElement;
        AssertKeys(root, "status", "code", "message", "data");
        Assert.Equal(("OK", 200, ""), (root.GetProperty("status").GetString(), root.GetProperty("code").GetInt32(), root.GetProperty("message").GetString()));
        var row = Assert.Single(root.GetProperty("data").EnumerateArray());
        AssertKeys(row, "main_balance", "extra_balance");
        Assert.Equal((main, safe), (row.GetProperty("main_balance").GetInt64(), row.GetProperty("extra_balance").GetInt64()));
    }

    /// <summary>A refusal the popup toasts: <c>message</c> there, and NO <c>data</c> — any <c>data</c> would read as a move.</summary>
    private static void AssertRefused(JsonDocument reply, string message, int code = 1)
    {
        var root = reply.RootElement;
        AssertKeys(root, "status", "code", "message");
        Assert.Equal("FAIL", root.GetProperty("status").GetString());
        Assert.Equal(code, root.GetProperty("code").GetInt32());
        Assert.Equal(message, root.GetProperty("message").GetString());
    }

    private static async Task<(long Main, long Safe)> BalancesAsync(ApiOverDatabase api, long playerId) =>
        (await api.Db.ScalarAsync<long>($"SELECT balance FROM ledger.account WHERE kind = {(short)AccountKind.PlayerMain} AND owner_id = {playerId}"),
         await api.Db.ScalarAsync<long>($"SELECT balance FROM ledger.account WHERE kind = {(short)AccountKind.PlayerSafe} AND owner_id = {playerId}"));

    private async Task<ApiOverDatabase> ApiAsync() =>
        new(
            await fixture.CreateDatabaseAsync(),
            null,
            new Dictionary<string, string?> { [Portal.ConfigurationKey] = "hitclub" },
            s => s.AddSingleton<IPortalStampReader>(new HitclubStampForSafe()));

    private static async Task<long> SignUpAsync(ApiOverDatabase api, string username, string displayName)
    {
        var signedUp = await api.Services.GetRequiredService<IIdentityService>()
            .SignUpAsync(new SignupRequest(username, Password, displayName, null, new ClientInfo(null, null, null, null)), Ct);
        return signedUp.Succeeded ? signedUp.Value!.PlayerId : throw new InvalidOperationException(signedUp.Error!.Message);
    }

    private static async Task<string> SignInAsync(ApiOverDatabase api, HttpClient client, string username)
    {
        using var issued = await ReadAsync(await client.PostAsync("/api/user/auth", new ByteArrayContent(Encoding.UTF8.GetBytes($$"""{"fg_id":"{{Fingerprint}}"}""")), Ct));
        var token = issued.RootElement.GetProperty("c").GetProperty("token").GetString()!;
        var answer = await api.Db.ScalarAsync<string>(
            $"SELECT answer FROM identity.captcha WHERE token_hash = decode('{Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token)))}', 'hex')");
        var body = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["username"] = username,
            ["password"] = Password,
            ["token"] = token,
            ["captcha"] = answer,
        });
        using var reply = await ReadAsync(await client.PostAsync("/api/user/login", new StringContent(body, Encoding.UTF8, "application/json"), Ct));
        Assert.Equal("OK", reply.RootElement.GetProperty("status").GetString());
        return reply.RootElement.GetProperty("data")[0].GetProperty("session_id").GetString()!;
    }

    private static Task<JsonDocument> TransferAsync(HttpClient client, string session, string body) =>
        PostAsync(client, session, "/api/pay/safe-transfer", body);

    private static async Task<JsonDocument> PostAsync(HttpClient client, string session, string path, string body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.TryAddWithoutValidation("X-TOKEN", session);
        return await ReadAsync(await client.SendAsync(request, Ct));
    }

    /// <summary>Exactly these keys, spelled exactly so: a renamed or extra key fails here, not in the client.</summary>
    private static void AssertKeys(JsonElement element, params string[] keys) =>
        Assert.Equal(keys.Order(StringComparer.Ordinal), element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));

    private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        }
    }

    private sealed class HitclubStampForSafe : IPortalStampReader
    {
        public Task<string?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<string?>("hitclub");
    }
}
