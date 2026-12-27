using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The generation-B "Kích hoạt SĐT" popup through the real API against a real database (chat 03 of the fourth round, package 3b;
/// docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.12). The sandbox's whole point is proved here: the code is never sent anywhere — it is in
/// the player's own inbox, written by the transaction that drew it — and a number activated this way comes back on the next login and
/// session check, which is what the account popup reads after a reload.
/// </summary>
public sealed class GenBPhoneTests(PostgresFixture fixture)
{
    private const string Fingerprint = "0123456789abcdef0123456789abcdef";
    private const string Password = "secret123";
    private const string Number = "0912345678";
    private const string Stored = "84912345678";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_code_is_in_the_players_inbox_and_the_number_it_opens_comes_back_on_the_login()
    {
        var api = await ApiAsync();
        await using var _ = api;
        var client = api.CreateClient();
        await SignUpAsync(api, "phoneuser001", "phoneshower001");
        var session = await SignInAsync(api, client, "phoneuser001");
        var playerId = await PlayerIdAsync(api, "phoneuser001");

        // Before anything: no number, so the session check says nothing about one.
        using (var quiet = await ReadAsync(client.GetAsync($"/api/user/verify?token={session}&fg={Fingerprint}", Ct)))
        {
            AssertKeys(quiet.RootElement.GetProperty("data")[0], "session_id", "token", "token2", "username", "fullname");
        }

        using (var sent = await PostAsync(client, SimmsPhonePaths.SendOtp, session, Body(Number)))
        {
            AssertKeys(sent.RootElement, "success", "msg");
            Assert.True(sent.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal("Mã xác thực đã gửi vào Hộp thư của bạn.", sent.RootElement.GetProperty("msg").GetString());
        }

        // The row: a code of six digits for that number, no number activated yet, and one code counted in the window.
        var code = await api.Db.ScalarAsync<string>($"SELECT code FROM identity.player_phone WHERE player_id = {playerId}");
        Assert.Matches("^[0-9]{6}$", code);
        Assert.Equal(1L, await api.Db.ScalarAsync<long>(
            $"""
             SELECT count(*) FROM identity.player_phone
              WHERE player_id = {playerId} AND phone IS NULL AND activated_at IS NULL AND code_phone = '{Stored}'
                AND code_until - code_at = interval '5 minutes' AND wrong_tries = 0 AND window_codes = 1
             """));

        // 🔴 The sandbox: the same transaction put the code in the player's own inbox, in words that name the number.
        var mail = await api.Db.ScalarAsync<string>(
            $"SELECT content FROM lobby.mail WHERE player_id = {playerId} ORDER BY id DESC LIMIT 1");
        Assert.Contains(code, mail, StringComparison.Ordinal);
        Assert.Contains(Number, mail, StringComparison.Ordinal);
        Assert.Equal(("Mã kích hoạt số điện thoại", "Hệ thống", "phone-activation"), (
            await api.Db.ScalarAsync<string>($"SELECT title FROM lobby.mail WHERE player_id = {playerId} ORDER BY id DESC LIMIT 1"),
            await api.Db.ScalarAsync<string>($"SELECT sender FROM lobby.mail WHERE player_id = {playerId} ORDER BY id DESC LIMIT 1"),
            await api.Db.ScalarAsync<string>($"SELECT sent_by FROM lobby.mail WHERE player_id = {playerId} ORDER BY id DESC LIMIT 1")));

        // A wrong code is refused in words, and it costs a try — the open code stands.
        using (var wrong = await PostAsync(client, SimmsPhonePaths.VerifyOtp, session, Body(Number, Wrong(code))))
        {
            AssertKeys(wrong.RootElement, "success", "msg");
            Assert.False(wrong.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal("Mã xác thực không đúng hoặc đã hết hạn.", wrong.RootElement.GetProperty("msg").GetString());
        }

        Assert.Equal(1L, await api.Db.ScalarAsync<long>(
            $"SELECT count(*) FROM identity.player_phone WHERE player_id = {playerId} AND code = '{code}' AND wrong_tries = 1"));

        using (var done = await PostAsync(client, SimmsPhonePaths.VerifyOtp, session, Body(Number, code)))
        {
            Assert.True(done.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal("Kích hoạt số điện thoại thành công.", done.RootElement.GetProperty("msg").GetString());
        }

        // The number is stored as 84 and the nine digits, the code is spent, and the tries are back to none.
        Assert.Equal(1L, await api.Db.ScalarAsync<long>(
            $"""
             SELECT count(*) FROM identity.player_phone
              WHERE player_id = {playerId} AND phone = '{Stored}' AND activated_at IS NOT NULL
                AND code IS NULL AND code_phone IS NULL AND code_at IS NULL AND code_until IS NULL AND wrong_tries = 0
             """));

        // What makes the account popup survive a reload: the session check carries the number, in the local form the popup stars.
        using (var verified = await ReadAsync(client.GetAsync($"/api/user/verify?token={session}&fg={Fingerprint}", Ct)))
        {
            var data = verified.RootElement.GetProperty("data")[0];
            AssertKeys(data, "session_id", "token", "token2", "username", "fullname", "phone");
            Assert.Equal(Number, data.GetProperty("phone").GetString());
        }

        // The same code cannot activate a second time, and the popup is told the account has a number.
        using (var again = await PostAsync(client, SimmsPhonePaths.VerifyOtp, session, Body(Number, code)))
        {
            Assert.False(again.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal("Tài khoản đã kích hoạt SĐT.", again.RootElement.GetProperty("msg").GetString());
        }

        // A password sign-in ends the session above (one live login per player, V005), so this is the LAST call of the test.
        using var relogin = await LoginAsync(client, "phoneuser001", Password, await CaptchaAsync(api, client));
        Assert.Equal(Number, relogin.RootElement.GetProperty("data")[0].GetProperty("phone").GetString());
    }

    [Fact]
    public async Task A_number_that_is_not_a_vietnamese_mobile_is_refused_and_nothing_is_written()
    {
        var api = await ApiAsync();
        await using var _ = api;
        var client = api.CreateClient();
        await SignUpAsync(api, "phoneuser002", "phoneshower002");
        var session = await SignInAsync(api, client, "phoneuser002");

        foreach (var typed in new[] { "0212345678", "091234567", "+14155552671", "abcdefghij", "" })
        {
            using var refused = await PostAsync(client, SimmsPhonePaths.SendOtp, session, Body(typed));
            Assert.False(refused.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal("Số điện thoại không hợp lệ. Chỉ nhận số di động Việt Nam.", refused.RootElement.GetProperty("msg").GetString());
        }

        var playerId = await PlayerIdAsync(api, "phoneuser002");
        Assert.Equal(0L, await api.Db.ScalarAsync<long>($"SELECT count(*) FROM identity.player_phone WHERE player_id = {playerId}"));
        Assert.Equal(0L, await api.Db.ScalarAsync<long>($"SELECT count(*) FROM lobby.mail WHERE player_id = {playerId}"));
    }

    [Fact]
    public async Task A_number_another_account_activated_is_refused_and_a_race_over_it_is_decided_by_the_index()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = new PlayerPhoneStore(h.Db.App, h.Clock);
        var first = (await h.SignUpAsync("phoneuser003", "phoneshower003")).PlayerId;
        var second = (await h.SignUpAsync("phoneuser004", "phoneshower004")).PlayerId;

        // Both hold a code for the one number: it is free when they ask, and the index has the last word.
        Assert.Equal(PhoneCodeFate.Sent, (await store.SendCodeAsync(first, Number, Ct)).Fate);
        Assert.Equal(PhoneCodeFate.Sent, (await store.SendCodeAsync(second, Number, Ct)).Fate);
        var firstCode = await CodeOfAsync(h, first);
        var secondCode = await CodeOfAsync(h, second);

        Assert.Equal(PhoneActivationFate.Activated, (await store.ActivateAsync(first, Number, firstCode, Ct)).Fate);
        Assert.Equal(PhoneActivationFate.NumberTaken, (await store.ActivateAsync(second, Number, secondCode, Ct)).Fate);
        Assert.Equal(1L, await h.CountAsync($"SELECT count(*) FROM identity.player_phone WHERE phone = '{Stored}'"));
        Assert.Equal(1L, await h.CountAsync($"SELECT count(*) FROM identity.player_phone WHERE player_id = {first} AND phone = '{Stored}'"));

        // And from now on the second account is told before any code is drawn — and gets no mail about it.
        var mails = await h.CountAsync($"SELECT count(*) FROM lobby.mail WHERE player_id = {second}");
        h.Clock.Advance(PhoneActivationPolicy.LeastBetweenCodes);
        Assert.Equal(PhoneCodeFate.NumberTaken, (await store.SendCodeAsync(second, Number, Ct)).Fate);
        Assert.Equal(mails, await h.CountAsync($"SELECT count(*) FROM lobby.mail WHERE player_id = {second}"));
    }

    [Fact]
    public async Task A_code_dies_at_its_fifth_wrong_try_and_the_window_holds_five_codes_an_hour()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = new PlayerPhoneStore(h.Db.App, h.Clock);
        var playerId = (await h.SignUpAsync("phoneuser005", "phoneshower005")).PlayerId;

        Assert.Equal(PhoneCodeFate.Sent, (await store.SendCodeAsync(playerId, Number, Ct)).Fate);
        var code = await CodeOfAsync(h, playerId);

        for (var i = 1; i < PhoneActivationPolicy.WrongTriesPerCode; i++)
        {
            Assert.Equal(PhoneActivationFate.WrongCode, (await store.ActivateAsync(playerId, Number, Wrong(code), Ct)).Fate);
        }

        Assert.Equal(PhoneActivationFate.Locked, (await store.ActivateAsync(playerId, Number, Wrong(code), Ct)).Fate);
        // The code is gone, so even the right one no longer opens the number: the player draws a new one.
        Assert.Equal(PhoneActivationFate.NoCode, (await store.ActivateAsync(playerId, Number, code, Ct)).Fate);
        Assert.Equal(0L, await h.CountAsync(
            $"SELECT count(*) FROM identity.player_phone WHERE player_id = {playerId} AND code IS NOT NULL"));

        // A code that died of wrong tries is no reason to wait: the window is what limits a player, and it counts in the row.
        for (var drawn = 2; drawn <= PhoneActivationPolicy.CodesPerWindow; drawn++)
        {
            Assert.Equal(PhoneCodeFate.Sent, (await store.SendCodeAsync(playerId, Number, Ct)).Fate);
            // Two taps in a row keep the code just drawn.
            Assert.Equal(PhoneCodeFate.TooSoon, (await store.SendCodeAsync(playerId, Number, Ct)).Fate);
            h.Clock.Advance(PhoneActivationPolicy.LeastBetweenCodes);
        }

        Assert.Equal(PhoneCodeFate.TooManyCodes, (await store.SendCodeAsync(playerId, Number, Ct)).Fate);
        Assert.Equal((long)PhoneActivationPolicy.CodesPerWindow, await h.CountAsync(
            $"SELECT window_codes::bigint FROM identity.player_phone WHERE player_id = {playerId}"));
        // The mails are one per code and no more: nothing was written for the refusals.
        Assert.Equal((long)PhoneActivationPolicy.CodesPerWindow, await h.CountAsync(
            $"SELECT count(*) FROM lobby.mail WHERE player_id = {playerId}"));

        // An hour after the window opened, the next code opens a new one.
        h.Clock.Advance(PhoneActivationPolicy.CodeWindow);
        Assert.Equal(PhoneCodeFate.Sent, (await store.SendCodeAsync(playerId, Number, Ct)).Fate);
        Assert.Equal(1L, await h.CountAsync($"SELECT window_codes::bigint FROM identity.player_phone WHERE player_id = {playerId}"));
    }

    [Fact]
    public async Task A_code_that_died_of_age_opens_nothing()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = new PlayerPhoneStore(h.Db.App, h.Clock);
        var playerId = (await h.SignUpAsync("phoneuser006", "phoneshower006")).PlayerId;

        Assert.Equal(PhoneCodeFate.Sent, (await store.SendCodeAsync(playerId, Number, Ct)).Fate);
        var code = await CodeOfAsync(h, playerId);
        h.Clock.Advance(PhoneActivationPolicy.CodeLife + TimeSpan.FromSeconds(1));

        Assert.Equal(PhoneActivationFate.NoCode, (await store.ActivateAsync(playerId, Number, code, Ct)).Fate);
        Assert.Equal(0L, await h.CountAsync(
            $"SELECT count(*) FROM identity.player_phone WHERE player_id = {playerId} AND phone IS NOT NULL"));
    }

    [Fact]
    public async Task The_code_of_one_number_does_not_open_another()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var store = new PlayerPhoneStore(h.Db.App, h.Clock);
        var playerId = (await h.SignUpAsync("phoneuser007", "phoneshower007")).PlayerId;

        Assert.Equal(PhoneCodeFate.Sent, (await store.SendCodeAsync(playerId, Number, Ct)).Fate);
        var code = await CodeOfAsync(h, playerId);

        Assert.Equal(PhoneActivationFate.WrongCode, (await store.ActivateAsync(playerId, "0987654321", code, Ct)).Fate);
        Assert.Equal(0L, await h.CountAsync(
            $"SELECT count(*) FROM identity.player_phone WHERE player_id = {playerId} AND phone IS NOT NULL"));
    }

    [Fact]
    public async Task Neither_command_is_served_without_a_live_session()
    {
        var api = await ApiAsync();
        await using var _ = api;
        var client = api.CreateClient();

        foreach (var path in new[] { SimmsPhonePaths.SendOtp, SimmsPhonePaths.VerifyOtp })
        {
            using var refused = await PostAsync(client, path, "cp_not_a_session", Body(Number, "123456"));
            AssertKeys(refused.RootElement, "success", "msg");
            Assert.False(refused.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal(IdentityMessages.SessionEnded, refused.RootElement.GetProperty("msg").GetString());
        }

        Assert.Equal(0L, await api.Db.ScalarAsync<long>("SELECT count(*) FROM identity.player_phone"));
    }

    /// <summary>
    /// The admin's player page (V540's function, replaced by V823) reads the number and the code open for it — the sandbox sends no
    /// SMS, so this is where an admin reads a code out. A plain admin reads the number starred and no code at all.
    /// </summary>
    [Fact]
    public async Task The_admin_page_shows_the_number_and_the_code_that_is_open()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(h.Db.AppConnectionString));
        var admin = new PlayerDetailAdmin(backoffice, BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId), h.Clock);
        var store = new PlayerPhoneStore(h.Db.App, h.Clock);
        var playerId = (await h.SignUpAsync("phoneuser008", "phoneshower008")).PlayerId;
        Assert.Equal(PhoneCodeFate.Sent, (await store.SendCodeAsync(playerId, Number, Ct)).Fate);
        var code = await CodeOfAsync(h, playerId);

        var full = (await admin.DetailAsync(playerId, superadmin: true, Ct))!["profile"]!["phoneGenB"]!;
        Assert.Equal((null, code, Number), (
            full["phone"]?.GetValue<string>(), full["code"]!.GetValue<string>(), full["codePhone"]!.GetValue<string>()));

        // Activated: the number itself, in full for a superadmin and starred for anyone else, and no code left open.
        Assert.Equal(PhoneActivationFate.Activated, (await store.ActivateAsync(playerId, Number, code, Ct)).Fate);
        var activated = (await admin.DetailAsync(playerId, superadmin: true, Ct))!["profile"]!["phoneGenB"]!;
        Assert.Equal((Number, null), (activated["phone"]!.GetValue<string>(), activated["code"]?.GetValue<string>()));
        var plain = (await admin.DetailAsync(playerId, superadmin: false, Ct))!["profile"]!["phoneGenB"]!;
        Assert.Equal(("*****45678", null), (plain["phone"]!.GetValue<string>(), plain["code"]?.GetValue<string>()));
    }

    private static string Body(string phone, string? code = null) =>
        code is null
            ? $$"""{"phone":"{{phone}}","app_id":"hitclub","fg_id":"{{Fingerprint}}"}"""
            : $$"""{"phone":"{{phone}}","code":"{{code}}","app_id":"hitclub","fg_id":"{{Fingerprint}}"}""";

    /// <summary>The code open for that player, read as the inbox and the admin page read it: in the clear.</summary>
    private static Task<string> CodeOfAsync(IdentityHarness h, long playerId) =>
        h.Db.ScalarAsync<string>($"SELECT code FROM identity.player_phone WHERE player_id = {playerId}");

    /// <summary>Six digits that are not <paramref name="code"/>.</summary>
    private static string Wrong(string code) => code[0] == '0' ? $"1{code[1..]}" : $"0{code[1..]}";

    private async Task<ApiOverDatabase> ApiAsync() =>
        new(
            await fixture.CreateDatabaseAsync(),
            null,
            new Dictionary<string, string?> { [Portal.ConfigurationKey] = "hitclub" },
            s => s.AddSingleton<IPortalStampReader>(new HitclubStampForPhone()));

    private static async Task SignUpAsync(ApiOverDatabase api, string username, string displayName)
    {
        var signedUp = await api.Services.GetRequiredService<IIdentityService>()
            .SignUpAsync(new SignupRequest(username, Password, displayName, null, new ClientInfo(null, null, null, null)), Ct);
        if (!signedUp.Succeeded)
        {
            throw new InvalidOperationException(signedUp.Error!.Message);
        }
    }

    private static Task<long> PlayerIdAsync(ApiOverDatabase api, string username) =>
        api.Db.ScalarAsync<long>($"SELECT id FROM identity.player WHERE username = '{username}'");

    private static async Task<string> SignInAsync(ApiOverDatabase api, HttpClient client, string username)
    {
        using var reply = await LoginAsync(client, username, Password, await CaptchaAsync(api, client));
        Assert.Equal("OK", reply.RootElement.GetProperty("status").GetString());
        return reply.RootElement.GetProperty("data")[0].GetProperty("session_id").GetString()!;
    }

    private static async Task<(string Token, string Answer)> CaptchaAsync(ApiOverDatabase api, HttpClient client)
    {
        using var reply = await ReadAsync(client.PostAsync(
            "/api/user/auth", new ByteArrayContent(Encoding.UTF8.GetBytes($$"""{"fg_id":"{{Fingerprint}}"}""")), Ct));
        var token = reply.RootElement.GetProperty("c").GetProperty("token").GetString()!;
        return (token, await api.Db.ScalarAsync<string>(
            $"SELECT answer FROM identity.captcha WHERE token_hash = decode('{Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token)))}', 'hex')"));
    }

    private static Task<JsonDocument> LoginAsync(HttpClient client, string username, string password, (string Token, string Answer) captcha)
    {
        var body = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["username"] = username,
            ["password"] = password,
            ["token"] = captcha.Token,
            ["captcha"] = captcha.Answer,
            ["fg"] = Fingerprint,
        });
        return ReadAsync(client.PostAsync("/api/user/login", new StringContent(body, Encoding.UTF8, "application/json"), Ct));
    }

    private static async Task<JsonDocument> PostAsync(HttpClient client, string path, string session, string body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.TryAddWithoutValidation("X-TOKEN", session);
        return await ReadAsync(client.SendAsync(request, Ct));
    }

    /// <summary>Exactly these keys, spelled exactly so: a renamed or extra key fails here, not in the client.</summary>
    private static void AssertKeys(JsonElement element, params string[] keys) =>
        Assert.Equal(keys.Order(StringComparer.Ordinal), element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));

    private static async Task<JsonDocument> ReadAsync(Task<HttpResponseMessage> pending)
    {
        using var response = await pending;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
    }

    private sealed class HitclubStampForPhone : IPortalStampReader
    {
        public Task<string?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<string?>("hitclub");
    }
}

/// <summary>The paths of the phone popup's commands, as the profile names them (SimmsJsonRest.Phone.cs is internal to the API).</summary>
internal static class SimmsPhonePaths
{
    public const string SendOtp = "/api/pay/phone/send-otp";
    public const string VerifyOtp = "/api/pay/phone/verify-otp";
}
