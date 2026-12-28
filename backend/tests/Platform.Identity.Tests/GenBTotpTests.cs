using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Core.Identity;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The generation-B security tab's authenticator through the real API against a real database (chat 03 of the fourth round, package 1b;
/// docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.10): the QR, the code that registers it, the code that takes it away, and the three switches.
/// The codes are made the way an authenticator app makes them — from the secret the server sealed, opened with the key this test gave the
/// host — so the whole round trip is exercised, sealing included.
/// </summary>
public sealed class GenBTotpTests(PostgresFixture fixture)
{
    private const string Fingerprint = "0123456789abcdef0123456789abcdef";
    private const string Password = "secret123";

    /// <summary>A test key, as <c>BackofficeAuthTests</c> uses one: the host's own comes from its environment, never from a repository.</summary>
    private static readonly byte[] TestKey = [.. Enumerable.Range(0, 32).Select(i => (byte)i)];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_scanned_authenticator_is_registered_and_the_login_and_the_session_check_say_so()
    {
        var (api, clock) = await ApiAsync();
        await using var _ = api;
        var client = api.CreateClient();
        await SignUpAsync(api, "totpuser001", "totpshower001");
        var session = await SignInAsync(api, client, "totpuser001");

        // Before anything: no authenticator, so the login reply said nothing about one.
        using (var quiet = await ReadAsync(await client.GetAsync($"/api/user/verify?token={session}&fg={Fingerprint}", Ct)))
        {
            AssertKeys(quiet.RootElement.GetProperty("data")[0], "session_id", "token", "token2", "username", "fullname", "avatar");
        }

        // The QR: one string, the data URI the client hands to an Image, and real PNG bytes behind it.
        using (var qr = await GetAsync(client, SimmsJsonPaths.TotpQr, session))
        {
            var root = qr.RootElement;
            AssertKeys(root, "status", "code", "message", "data");
            Assert.Equal(("OK", 200, ""), (root.GetProperty("status").GetString(), root.GetProperty("code").GetInt32(), root.GetProperty("message").GetString()));
            var image = Assert.Single(root.GetProperty("data").EnumerateArray()).GetString()!;
            Assert.StartsWith("data:image/png;base64,", image, StringComparison.Ordinal);
            Assert.True(Convert.FromBase64String(image["data:image/png;base64,".Length..]) is [0x89, (byte)'P', (byte)'N', (byte)'G', ..]);
        }

        // A pending row, and nothing the login tells yet: an unconfirmed secret is no authenticator.
        var playerId = await PlayerIdAsync(api, "totpuser001");
        Assert.Equal(1L, await api.Db.ScalarAsync<long>(
            $"SELECT count(*) FROM identity.player_totp WHERE player_id = {playerId} AND confirmed_at IS NULL AND last_step IS NULL"));

        var secret = await SecretAsync(api, playerId);
        using (var registered = await PostAsync(client, SimmsJsonPaths.TotpRegister, session, $$"""
            {"type":"TOTP","otp_code":"{{CodeNow(secret, clock)}}","fg_id":"{{Fingerprint}}"}
            """))
        {
            var root = registered.RootElement;
            AssertKeys(root, "status", "code", "message", "data");
            Assert.Equal(("OK", 200), (root.GetProperty("status").GetString(), root.GetProperty("code").GetInt32()));
            Assert.Equal("Kích hoạt Authenticator OTP thành công.", root.GetProperty("message").GetString());
            // Every switch starts off: the tab shows them and the player turns on what it wants.
            AssertSwitches(Assert.Single(root.GetProperty("data").EnumerateArray()), false, false, false, false);
        }

        Assert.Equal(1L, await api.Db.ScalarAsync<long>(
            $"SELECT count(*) FROM identity.player_totp WHERE player_id = {playerId} AND confirmed_at IS NOT NULL AND last_step IS NOT NULL"));

        // What makes the tab survive a reload: the session check and the next login both carry otps and the four switches.
        using (var verified = await ReadAsync(await client.GetAsync($"/api/user/verify?token={session}&fg={Fingerprint}", Ct)))
        {
            AssertRegisteredSession(verified.RootElement.GetProperty("data")[0]);
        }

        // A second QR while one is registered is refused: an authenticator is never replaced without the code of the one in place.
        using (var replaced = await GetAsync(client, SimmsJsonPaths.TotpQr, session))
        {
            AssertRefused(replaced, "Bạn đã kích hoạt Authenticator OTP.");
        }

        // A password sign-in ends the session above (one live login per player, V005), so this is the LAST call of the test.
        var captcha = await CaptchaAsync(api, client);
        using var again = await LoginAsync(client, "totpuser001", Password, captcha.Token, captcha.Answer);
        AssertRegisteredSession(again.RootElement.GetProperty("data")[0]);
    }

    /// <summary>
    /// The replay guard, the one calculation here that is easy to get wrong: the step a code matched is written by the very statement
    /// that does the work, and only ever forward — so one code works once, and two requests carrying it leave one change.
    /// </summary>
    [Fact]
    public async Task A_code_works_once_and_two_requests_carrying_it_leave_one_change()
    {
        var (api, clock) = await ApiAsync();
        await using var _ = api;
        var client = api.CreateClient();
        await SignUpAsync(api, "totpuser002", "totpshower002");
        var session = await SignInAsync(api, client, "totpuser002");
        var playerId = await PlayerIdAsync(api, "totpuser002");
        var secret = await RegisteredAsync(api, client, session, playerId, clock);

        // The code that registered it is spent: the unbind it is offered to is refused, and the authenticator stays.
        using (var replayed = await PostAsync(client, SimmsJsonPaths.TotpUnbind, session, $$"""{"otp_code":"{{CodeNow(secret, clock)}}"}"""))
        {
            AssertRefused(replayed, "Mã OTP không đúng.");
        }

        using (var wrong = await PostAsync(client, SimmsJsonPaths.TotpUnbind, session, """{"otp_code":"000000"}"""))
        {
            AssertRefused(wrong, "Mã OTP không đúng.");
        }

        Assert.Equal(1L, await api.Db.ScalarAsync<long>($"SELECT count(*) FROM identity.player_totp WHERE player_id = {playerId}"));

        // Two settings calls at once with ONE later code: exactly one is taken, and the other is told the code is not good.
        var later = NextCode(secret, clock);
        var both = await Task.WhenAll(
            PostAsync(client, SimmsJsonPaths.OtpSetting, session, SettingBody("ALLOW_LOGIN", later, withdraw: true, withdrawSafe: false)),
            PostAsync(client, SimmsJsonPaths.OtpSetting, session, SettingBody("ALLOW_LOGIN", later, withdraw: true, withdrawSafe: false)));
        try
        {
            Assert.Equal(1, both.Count(reply => reply.RootElement.GetProperty("code").GetInt32() == 200));
            Assert.Equal(1, both.Count(reply => reply.RootElement.GetProperty("message").GetString() == "Mã OTP không đúng."));
        }
        finally
        {
            foreach (var reply in both)
            {
                reply.Dispose();
            }
        }

        // And a code later still takes the authenticator away; the session check then says nothing about one again.
        using (var unbound = await PostAsync(client, SimmsJsonPaths.TotpUnbind, session, $$"""{"otp_code":"{{NextCode(secret, clock)}}"}"""))
        {
            var root = unbound.RootElement;
            AssertKeys(root, "status", "code", "message", "data");
            Assert.Equal(("OK", 200), (root.GetProperty("status").GetString(), root.GetProperty("code").GetInt32()));
            Assert.Equal("Đã hủy Authenticator OTP.", root.GetProperty("message").GetString());
            Assert.Empty(root.GetProperty("data").EnumerateArray());
        }

        Assert.Equal(0L, await api.Db.ScalarAsync<long>($"SELECT count(*) FROM identity.player_totp WHERE player_id = {playerId}"));
        using var gone = await ReadAsync(await client.GetAsync($"/api/user/verify?token={session}&fg={Fingerprint}", Ct));
        AssertKeys(gone.RootElement.GetProperty("data")[0], "session_id", "token", "token2", "username", "fullname", "avatar");

        // With none registered, a code has nothing to check against.
        using var orphan = await PostAsync(client, SimmsJsonPaths.OtpSetting, session, SettingBody("ALLOW_LOGIN", "123456", true, true));
        AssertRefused(orphan, "Bạn chưa kích hoạt Authenticator OTP.");
    }

    [Fact]
    public async Task The_three_radio_buttons_and_two_switches_the_tab_sends_are_stored_and_come_back()
    {
        var (api, clock) = await ApiAsync();
        await using var _ = api;
        var client = api.CreateClient();
        await SignUpAsync(api, "totpuser003", "totpshower003");
        var session = await SignInAsync(api, client, "totpuser003");
        var playerId = await PlayerIdAsync(api, "totpuser003");
        var secret = await RegisteredAsync(api, client, session, playerId, clock);

        // One radio button at a time, spelled as two booleans on the wire; a code one step later each round, since each is spent.
        foreach (var (action, allowLogin, otherDevice, withdraw, withdrawSafe) in new[]
        {
            ("ALLOW_LOGIN", true, false, true, false),
            ("ALLOW_LOGIN_OTHER_DEVICE", false, true, false, true),
            ("DISABLE_LOGIN_OTP", false, false, true, true),
        })
        {
            using var saved = await PostAsync(
                client, SimmsJsonPaths.OtpSetting, session, SettingBody(action, NextCode(secret, clock), withdraw, withdrawSafe));
            var root = saved.RootElement;
            Assert.Equal(("OK", 200), (root.GetProperty("status").GetString(), root.GetProperty("code").GetInt32()));
            Assert.Equal("Đã lưu thiết lập bảo mật.", root.GetProperty("message").GetString());
            AssertSwitches(Assert.Single(root.GetProperty("data").EnumerateArray()), allowLogin, otherDevice, withdraw, withdrawSafe);

            // And a page that comes back reads the same switches from the session check, not from the tab's memory.
            using var verified = await ReadAsync(await client.GetAsync($"/api/user/verify?token={session}&fg={Fingerprint}", Ct));
            var data = verified.RootElement.GetProperty("data")[0];
            Assert.Equal(
                (allowLogin, otherDevice, withdraw, withdrawSafe),
                (data.GetProperty("allow_login").GetBoolean(), data.GetProperty("allow_login_other_device").GetBoolean(),
                 data.GetProperty("allow_withdraw").GetBoolean(), data.GetProperty("allow_withdraw_safe").GetBoolean()));
        }

        // A word this server does not know changes nothing — and neither does a kind of authenticator it does not serve.
        var spare = NextCode(secret, clock);
        using (var unknown = await PostAsync(client, SimmsJsonPaths.OtpSetting, session, SettingBody("ALLOW_EVERYTHING", spare, true, true)))
        {
            AssertRefused(unknown, IdentityMessages.Unsupported);
        }

        using (var telegram = await PostAsync(client, SimmsJsonPaths.TotpRegister, session, $$"""{"type":"TELEGRAM","otp_code":"{{spare}}"}"""))
        {
            AssertRefused(telegram, IdentityMessages.Unsupported);
        }

        Assert.Equal((short)0, await api.Db.ScalarAsync<short>($"SELECT login_action FROM identity.player_totp WHERE player_id = {playerId}"));

        // A session that is not live reaches none of it.
        foreach (var (path, body) in new (string, string?)[]
        {
            (SimmsJsonPaths.TotpQr, null),
            (SimmsJsonPaths.TotpRegister, """{"type":"TOTP","otp_code":"123456"}"""),
            (SimmsJsonPaths.TotpUnbind, """{"otp_code":"123456"}"""),
            (SimmsJsonPaths.OtpSetting, SettingBody("ALLOW_LOGIN", "123456", true, true)),
        })
        {
            using var dead = body is null
                ? await GetAsync(client, path, "rt_nobody")
                : await PostAsync(client, path, "rt_nobody", body);
            AssertRefused(dead, IdentityMessages.SessionEnded);
        }
    }

    /// <summary>
    /// Opening the tab again draws a NEW secret over the pending one, and the QR before it stops counting: a code from the old picture
    /// registers nothing. Inside the store the confirming statement also carries the sealed bytes it checked the code against, so the
    /// same thing holds when the second QR lands between that read and the write (lead, 27/12) — an interleaving no call from outside
    /// can force, proven by reading.
    /// </summary>
    [Fact]
    public async Task A_code_from_a_replaced_qr_registers_nothing()
    {
        var (api, clock) = await ApiAsync();
        await using var _ = api;
        var client = api.CreateClient();
        await SignUpAsync(api, "totpuser005", "totpshower005");
        var session = await SignInAsync(api, client, "totpuser005");
        var playerId = await PlayerIdAsync(api, "totpuser005");

        using (var first = await GetAsync(client, SimmsJsonPaths.TotpQr, session))
        {
            Assert.Equal(200, first.RootElement.GetProperty("code").GetInt32());
        }

        var abandoned = CodeNow(await SecretAsync(api, playerId), clock);

        // The tab opened again: another secret, over the pending row.
        using (var second = await GetAsync(client, SimmsJsonPaths.TotpQr, session))
        {
            Assert.Equal(200, second.RootElement.GetProperty("code").GetInt32());
        }

        var standing = await SecretAsync(api, playerId);
        using (var stale = await PostAsync(client, SimmsJsonPaths.TotpRegister, session, $$"""{"type":"TOTP","otp_code":"{{abandoned}}"}"""))
        {
            AssertRefused(stale, "Mã OTP không đúng.");
        }

        Assert.Equal(1L, await api.Db.ScalarAsync<long>(
            $"SELECT count(*) FROM identity.player_totp WHERE player_id = {playerId} AND confirmed_at IS NULL"));

        // The picture on screen still works: the player that rescanned is not locked out by its own second look.
        using var registered = await PostAsync(client, SimmsJsonPaths.TotpRegister, session, $$"""{"type":"TOTP","otp_code":"{{CodeNow(standing, clock)}}"}""");
        Assert.Equal(200, registered.RootElement.GetProperty("code").GetInt32());
    }

    /// <summary>
    /// The second factor of the login (§2.11): the password alone answers 271, the client sends the WHOLE login again with six digits and
    /// the SAME image, and only then does a login open. Nothing is opened while the code is owed — the session the player already holds
    /// elsewhere is still live after the 271.
    /// </summary>
    [Fact]
    public async Task A_login_of_an_account_that_asks_for_a_code_owes_271_until_the_code_comes()
    {
        var (api, clock) = await ApiAsync();
        await using var _ = api;
        var client = api.CreateClient();
        await SignUpAsync(api, "totpuser006", "totpshower006");
        var session = await SignInAsync(api, client, "totpuser006");
        var playerId = await PlayerIdAsync(api, "totpuser006");
        var secret = await RegisteredAsync(api, client, session, playerId, clock);

        using (var saved = await PostAsync(
            client, SimmsJsonPaths.OtpSetting, session, SettingBody("ALLOW_LOGIN", NextCode(secret, clock), withdraw: false, withdrawSafe: false)))
        {
            Assert.Equal(200, saved.RootElement.GetProperty("code").GetInt32());
        }

        // A password sign-in from another page: right password, no code.
        var captcha = await CaptchaAsync(api, client);
        using (var asked = await LoginAsync(client, "totpuser006", Password, captcha.Token, captcha.Answer))
        {
            var root = asked.RootElement;
            AssertKeys(root, "status", "code", "message", "type");
            Assert.Equal(("FAIL", 271, "TOTP"), (root.GetProperty("status").GetString(), root.GetProperty("code").GetInt32(), root.GetProperty("type").GetString()));
            Assert.Equal("Vui lòng nhập mã Authenticator OTP.", root.GetProperty("message").GetString());
        }

        // No login opened, so none replaced: the page that is already signed in plays on while the player fetches six digits.
        using (var alive = await ReadAsync(await client.GetAsync($"/api/user/verify?token={session}&fg={Fingerprint}", Ct)))
        {
            Assert.Equal("OK", alive.RootElement.GetProperty("status").GetString());
        }

        // 🔴 What the client sends next, read from its own code: on 271 it throws the image away, fetches another and CLEARS the answer
        // the player typed (PopupDangNhap:516-523), so every retry carries a fresh image with an EMPTY answer. No captcha check could
        // pass that; the challenge is what lets it through. A wrong code asks again.
        var second = await CaptchaAsync(api, client);
        using (var wrong = await LoginAsync(client, "totpuser006", Password, second.Token, "", "000000"))
        {
            var root = wrong.RootElement;
            Assert.Equal(("FAIL", 271, "TOTP"), (root.GetProperty("status").GetString(), root.GetProperty("code").GetInt32(), root.GetProperty("type").GetString()));
            Assert.Equal("Mã OTP không đúng.", root.GetProperty("message").GetString());
        }

        var third = await CaptchaAsync(api, client);
        using (var signedIn = await LoginAsync(client, "totpuser006", Password, third.Token, "", NextCode(secret, clock)))
        {
            Assert.Equal("OK", signedIn.RootElement.GetProperty("status").GetString());
            var data = signedIn.RootElement.GetProperty("data")[0];
            AssertRegisteredSession(data);
            Assert.True(data.GetProperty("allow_login").GetBoolean());
        }

        // That login replaced the one above (one live login per player), and the account owes nothing any more: the next call carrying a
        // code answers for its image like any other, and an empty answer is refused.
        using (var replaced = await ReadAsync(await client.GetAsync($"/api/user/verify?token={session}&fg={Fingerprint}", Ct)))
        {
            Assert.Equal(401, replaced.RootElement.GetProperty("code").GetInt32());
        }

        var fourth = await CaptchaAsync(api, client);
        using (var finished = await LoginAsync(client, "totpuser006", Password, fourth.Token, "", NextCode(secret, clock)))
        {
            // 400 with auth = 1: "answer an image first", which is what the popup puts its captcha box back for (PopupDangNhap:528-531).
            Assert.Equal(400, finished.RootElement.GetProperty("code").GetInt32());
            Assert.Equal(1, finished.RootElement.GetProperty("auth").GetInt32());
        }

        // And a wrong password on the retry ends the challenge: one password guess per image, challenged or not.
        var fifth = await CaptchaAsync(api, client);
        using (var owed = await LoginAsync(client, "totpuser006", Password, fifth.Token, fifth.Answer))
        {
            Assert.Equal(271, owed.RootElement.GetProperty("code").GetInt32());
        }

        var sixth = await CaptchaAsync(api, client);
        using (var guessed = await LoginAsync(client, "totpuser006", "not-the-password", sixth.Token, "", NextCode(secret, clock)))
        {
            Assert.Equal(1, guessed.RootElement.GetProperty("code").GetInt32());
        }

        var seventh = await CaptchaAsync(api, client);
        using var shut = await LoginAsync(client, "totpuser006", Password, seventh.Token, "", NextCode(secret, clock));
        Assert.Equal(400, shut.RootElement.GetProperty("code").GetInt32());
    }

    /// <summary>
    /// What a portal without <c>IDENTITY_TOTP_KEY</c> does: it starts, it serves everything else, and the tab is told the feature is not
    /// open — no secret is made, so no player is left holding a QR no code could confirm.
    /// </summary>
    [Fact]
    public async Task A_portal_with_no_sealing_key_runs_and_says_the_feature_is_not_open()
    {
        var (api, _) = await ApiAsync(withKey: false);
        await using var closedApi = api;
        var client = api.CreateClient();
        await SignUpAsync(api, "totpuser004", "totpshower004");
        var session = await SignInAsync(api, client, "totpuser004");

        foreach (var (path, body) in new (string, string?)[]
        {
            (SimmsJsonPaths.TotpQr, null),
            (SimmsJsonPaths.TotpRegister, """{"type":"TOTP","otp_code":"123456"}"""),
            (SimmsJsonPaths.TotpUnbind, """{"otp_code":"123456"}"""),
            (SimmsJsonPaths.OtpSetting, SettingBody("ALLOW_LOGIN", "123456", true, true)),
        })
        {
            using var closed = body is null ? await GetAsync(client, path, session) : await PostAsync(client, path, session, body);
            AssertRefused(closed, "Tính năng Authenticator chưa được mở.");
        }

        Assert.Equal(0L, await api.Db.ScalarAsync<long>("SELECT count(*) FROM identity.player_totp"));
        Assert.False(api.Services.GetRequiredService<PlayerTotpStore>().IsOpen);
    }

    /// <summary>Registers an authenticator and gives back its secret, as an app that scanned the QR would hold it.</summary>
    private static async Task<byte[]> RegisteredAsync(ApiOverDatabase api, HttpClient client, string session, long playerId, ManualClock clock)
    {
        using (var qr = await GetAsync(client, SimmsJsonPaths.TotpQr, session))
        {
            Assert.Equal(200, qr.RootElement.GetProperty("code").GetInt32());
        }

        var secret = await SecretAsync(api, playerId);
        using var registered = await PostAsync(client, SimmsJsonPaths.TotpRegister, session, $$"""{"type":"TOTP","otp_code":"{{CodeNow(secret, clock)}}"}""");
        Assert.Equal(200, registered.RootElement.GetProperty("code").GetInt32());
        return secret;
    }

    /// <summary>The secret the server sealed, opened with the key this test gave the host — what the authenticator app holds.</summary>
    private static async Task<byte[]> SecretAsync(ApiOverDatabase api, long playerId) =>
        new TotpSecretProtector(TestKey).Open(Convert.FromHexString(
            await api.Db.ScalarAsync<string>($"SELECT encode(secret, 'hex') FROM identity.player_totp WHERE player_id = {playerId}")));

    /// <summary>The code an app would show now, for the clock the server's authenticator reads.</summary>
    private static string CodeNow(byte[] secret, ManualClock clock) =>
        Totp.Code(secret, (long)Math.Floor((clock.GetUtcNow() - DateTimeOffset.UnixEpoch) / TimeSpan.FromSeconds(30)));

    /// <summary>
    /// The code of the NEXT step: a spent code never works again, so every further call needs the minute to have moved on. The clock is
    /// moved instead of waited out — thirty real seconds a call would make this class take minutes.
    /// </summary>
    private static string NextCode(byte[] secret, ManualClock clock)
    {
        clock.Advance(TimeSpan.FromSeconds(30));
        return CodeNow(secret, clock);
    }

    private static string SettingBody(string loginAction, string code, bool withdraw, bool withdrawSafe) => $$"""
        {"login_action":"{{loginAction}}","otp_type":"TOTP","otp_code":"{{code}}",
         "withdraw_actions":[{"type":99,"is_enable":{{(withdraw ? "true" : "false")}}},{"type":101,"is_enable":{{(withdrawSafe ? "true" : "false")}}}],
         "fg_id":"{{Fingerprint}}","browser":"chrome"}
        """;

    private static void AssertRegisteredSession(JsonElement data)
    {
        AssertKeys(data, "session_id", "token", "token2", "username", "fullname", "avatar", "otps", "allow_login", "allow_login_other_device", "allow_withdraw", "allow_withdraw_safe");
        var otp = Assert.Single(data.GetProperty("otps").EnumerateArray());
        AssertKeys(otp, "type", "enable");
        Assert.Equal(("TOTP", true), (otp.GetProperty("type").GetString(), otp.GetProperty("enable").GetBoolean()));
    }

    private static void AssertSwitches(JsonElement data, bool allowLogin, bool otherDevice, bool withdraw, bool withdrawSafe)
    {
        AssertKeys(data, "allow_login", "allow_login_other_device", "allow_withdraw", "allow_withdraw_safe");
        Assert.Equal(
            (allowLogin, otherDevice, withdraw, withdrawSafe),
            (data.GetProperty("allow_login").GetBoolean(), data.GetProperty("allow_login_other_device").GetBoolean(),
             data.GetProperty("allow_withdraw").GetBoolean(), data.GetProperty("allow_withdraw_safe").GetBoolean()));
    }

    /// <param name="withKey">False builds a portal without IDENTITY_TOTP_KEY, as every portal runs until the owner adds one.</param>
    private async Task<(ApiOverDatabase Api, ManualClock Clock)> ApiAsync(bool withKey = true)
    {
        var settings = new Dictionary<string, string?> { [Portal.ConfigurationKey] = "hitclub" };
        if (withKey)
        {
            settings[IdentityOptions.TotpKeyConfigKey] = Convert.ToHexString(TestKey);
        }

        // The clock starts at this moment, never at a fixed date: the database stamps its own rows with clock_timestamp().
        var clock = new ManualClock(DateTimeOffset.UtcNow);
        var api = new ApiOverDatabase(
            await fixture.CreateDatabaseAsync(),
            null,
            settings,
            s =>
            {
                s.AddSingleton<IPortalStampReader>(new HitclubStampForTotp());
                // ONLY the authenticator's clock, registered after the API's own so it wins: everything else keeps the real one.
                s.AddSingleton(sp => new PlayerTotpStore(
                    sp.GetRequiredService<NpgsqlDataSource>(), clock, sp.GetRequiredService<IdentityOptions>()));
            });
        return (api, clock);
    }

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
        var captcha = await CaptchaAsync(api, client);
        using var reply = await LoginAsync(client, username, Password, captcha.Token, captcha.Answer);
        Assert.Equal("OK", reply.RootElement.GetProperty("status").GetString());
        return reply.RootElement.GetProperty("data")[0].GetProperty("session_id").GetString()!;
    }

    private static async Task<(string Token, string Answer)> CaptchaAsync(ApiOverDatabase api, HttpClient client)
    {
        using var reply = await ReadAsync(await client.PostAsync("/api/user/auth", new ByteArrayContent(Encoding.UTF8.GetBytes($$"""{"fg_id":"{{Fingerprint}}"}""")), Ct));
        var token = reply.RootElement.GetProperty("c").GetProperty("token").GetString()!;
        return (token, await api.Db.ScalarAsync<string>(
            $"SELECT answer FROM identity.captcha WHERE token_hash = decode('{Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token)))}', 'hex')"));
    }

    private static async Task<JsonDocument> LoginAsync(
        HttpClient client, string username, string password, string token, string captcha, string? otpCode = null)
    {
        var body = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["username"] = username,
            ["password"] = password,
            ["token"] = token,
            ["captcha"] = captcha,
            ["fg"] = Fingerprint,
            ["otp_type"] = otpCode is null ? null : "TOTP",
            ["otp_code"] = otpCode,
        });
        return await ReadAsync(await client.PostAsync("/api/user/login", new StringContent(body, Encoding.UTF8, "application/json"), Ct));
    }

    private static async Task<JsonDocument> GetAsync(HttpClient client, string path, string session)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("X-TOKEN", session);
        return await ReadAsync(await client.SendAsync(request, Ct));
    }

    private static async Task<JsonDocument> PostAsync(HttpClient client, string path, string session, string body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.TryAddWithoutValidation("X-TOKEN", session);
        return await ReadAsync(await client.SendAsync(request, Ct));
    }

    private static void AssertRefused(JsonDocument reply, string message)
    {
        var root = reply.RootElement;
        AssertKeys(root, "status", "code", "message");
        Assert.Equal(("FAIL", 400), (root.GetProperty("status").GetString(), root.GetProperty("code").GetInt32()));
        Assert.Equal(message, root.GetProperty("message").GetString());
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

    private sealed class HitclubStampForTotp : IPortalStampReader
    {
        public Task<string?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<string?>("hitclub");
    }
}

/// <summary>The paths of the security tab's commands, as the profile names them (SimmsJsonRest.Totp.cs is internal to the API).</summary>
internal static class SimmsJsonPaths
{
    public const string TotpQr = "/api/user/totp";
    public const string TotpRegister = "/api/user/totp/register";
    public const string TotpUnbind = "/api/user/totp/unbind";
    public const string OtpSetting = "/api/user/otp/setting";
}
