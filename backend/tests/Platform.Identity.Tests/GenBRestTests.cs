using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The generation-B clients' REST (Hitclub, Go88; step 2.1, docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.7) through the real API pipeline of a
/// hitclub portal, against a real database: the exact keys the client reads, the captcha before every password and every sign-up, the
/// session that is never rotated, the safe's balance as the ledger has it, the sign-up switch, the Origin check, the limits that still
/// answer HTTP 200, and no credential in the logs. The captcha's answer is read from the test's own database: production has no other
/// way past it.
/// </summary>
public sealed class GenBRestTests(PostgresFixture fixture)
{
    private const string Origin = "https://lab.example";
    private const string Fingerprint = "0123456789abcdef0123456789abcdef";
    private const string Password = "secret123";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_captcha_is_a_png_of_200_by_50_whatever_the_body_carries_and_a_row_per_image()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();

        // Before login: no Content-Type at all (a "simple" request); with ?register=get-captcha (sign-up); with a session in "token" or in
        // "x-token" (CaptchaManager.requestNewCaptcha), which the server does not read.
        var bodies = new (string Path, string Body)[]
        {
            ("/api/user/auth", $$"""{"fg_id":"{{Fingerprint}}"}"""),
            ("/api/user/auth?register=get-captcha", $$"""{"token":"","fg_id":"{{Fingerprint}}"}"""),
            ("/api/user/auth", $$"""{"token":"rt_not-a-session","fg_id":"{{Fingerprint}}"}"""),
            ("/api/user/auth", $$"""{"x-token":"rt_not-a-session","fg_id":"{{Fingerprint}}"}"""),
            ("/api/user/auth", ""),
        };
        var tokens = new List<string>();
        foreach (var (path, body) in bodies)
        {
            using var reply = await ReadAsync(await client.PostAsync(path, Untyped(body), Ct));
            var root = reply.RootElement;
            AssertKeys(root, "auth", "c");
            Assert.Equal(1, root.GetProperty("auth").GetInt32());
            var c = root.GetProperty("c");
            AssertKeys(c, "color", "token", "b64", "message");
            Assert.Equal(0, c.GetProperty("color").GetInt32());
            // The colour kind is off here (CaptchaKinds.ColourShare = 0), so every image is the plain kind and carries its own label, which
            // the client shows above the image (T024/CaptchaManager.ts:119 keeps c.message, PopupChangePassword.ts:107 puts it in lbMessage).
            Assert.Equal(CaptchaPuzzle.PlainMessage, c.GetProperty("message").GetString());
            var png = Convert.FromBase64String(c.GetProperty("b64").GetString()!);
            Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A], png[..8]);
            Assert.Equal("IHDR", Encoding.ASCII.GetString(png, 12, 4));
            Assert.Equal(200, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)));
            Assert.Equal(50, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
            var token = c.GetProperty("token").GetString()!;
            Assert.StartsWith("cp_", token, StringComparison.Ordinal);
            var answer = await AnswerOfAsync(api, token);
            Assert.Equal(answer, CaptchaAlphabet.Fold(answer));
            tokens.Add(token);
        }

        Assert.Equal(bodies.Length, tokens.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(bodies.Length, await api.Db.ScalarAsync<long>("SELECT count(*) FROM identity.captcha WHERE used_at IS NULL"));
    }

    [Fact]
    public async Task Login_asks_a_captcha_refuses_a_wrong_one_and_spends_it_before_the_password()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        await SignUpAsync(api, "genblogin1", "genbshowl1");

        // (1) No captcha in the body — an automatic login with a saved password: 400 with auth 1, and no data key.
        using var bare = await LoginAsync(client, "genblogin1", Password, token: null, captcha: null);
        AssertCaptchaRequired(bare);

        // (2) A wrong answer: 203, and the image is spent — its right answer no longer passes.
        var first = await CaptchaAsync(api, client);
        using var wrong = await LoginAsync(client, "genblogin1", Password, first.Token, Wrong(first.Answer));
        AssertError(wrong, 203, "Mã xác thực không đúng");
        using var replay = await LoginAsync(client, "genblogin1", Password, first.Token, first.Answer);
        AssertError(replay, 203, "Mã xác thực không đúng");

        // (3) The right answer and a wrong password: code 1 with its words, and the image is spent all the same — one image, one guess.
        var second = await CaptchaAsync(api, client);
        using var badPassword = await LoginAsync(client, "genblogin1", "secret124", second.Token, second.Answer.ToUpperInvariant());
        AssertError(badPassword, 1, IdentityMessages.WrongCredentials);
        using var secondAgain = await LoginAsync(client, "genblogin1", Password, second.Token, second.Answer);
        AssertError(secondAgain, 203, "Mã xác thực không đúng");

        // (4) Not JSON: refused before the captcha is looked at, without data; the image still answers.
        var third = await CaptchaAsync(api, client);
        using var notJson = await ReadAsync(await client.PostAsync(
            "/api/user/login", Untyped(Form("genblogin1", Password, third.Token, third.Answer)), Ct));
        AssertError(notJson, 1, IdentityMessages.Unsupported);

        // (5) Right answer, right password: the session, with the exact keys the client reads.
        using var signedIn = await LoginAsync(client, "genblogin1", Password, third.Token, third.Answer);
        var session = AssertSession(signedIn, "genblogin1", "genbshowl1");
        Assert.Equal(3, await api.Db.ScalarAsync<long>("SELECT count(*) FROM identity.captcha WHERE used_at IS NOT NULL"));

        // The three credentials: the token signs the card socket in, token2 is its handle, session_id is the login's refresh token.
        var identity = api.Services.GetRequiredService<IIdentityService>();
        Assert.NotNull(await identity.AuthenticateSocketAsync(session.Token, Ct));
        Assert.NotNull(await identity.AuthenticateSessionAsync(session.SessionId, Ct));
        Assert.Equal(session.Token2, await api.Db.ScalarAsync<string>(
            "SELECT l.handle FROM identity.login AS l WHERE l.revoked_at IS NULL"));
    }

    [Fact]
    public async Task The_session_check_returns_the_same_session_with_a_new_token_and_an_empty_array_once_it_ended()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        await SignUpAsync(api, "genbverif1", "genbshowv1");
        var session = await SignInAsync(api, client, "genbverif1");

        using var live = await ReadAsync(await client.GetAsync($"/api/user/verify?token={session.SessionId}&fg={Fingerprint}", Ct));
        var verified = AssertSession(live, "genbverif1", "genbshowv1");
        Assert.Equal(session.SessionId, verified.SessionId);
        Assert.Equal(session.Token2, verified.Token2);
        Assert.NotEqual(session.Token, verified.Token);
        Assert.NotNull(await api.Services.GetRequiredService<IIdentityService>().AuthenticateSocketAsync(verified.Token, Ct));

        using var unknown = await ReadAsync(await client.GetAsync("/api/user/verify?token=rt_bogus&fg=x", Ct));
        AssertVerifyRefused(unknown, IdentityMessages.SessionEnded);
        using var none = await ReadAsync(await client.GetAsync("/api/user/verify", Ct));
        AssertVerifyRefused(none, IdentityMessages.SessionEnded);

        await using (var lockIt = api.Db.Admin.CreateCommand("UPDATE identity.player SET status = 2 WHERE username = 'genbverif1'"))
        {
            await lockIt.ExecuteNonQueryAsync(Ct);
        }

        using var locked = await ReadAsync(await client.GetAsync($"/api/user/verify?token={session.SessionId}", Ct));
        AssertVerifyRefused(locked, IdentityMessages.Locked);
    }

    [Fact]
    public async Task Safe_load_reads_the_safe_from_the_ledger_and_logout_ends_the_session()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var playerId = (await SignUpAsync(api, "genbsafe01", "genbshows1")).PlayerId;
        var session = await SignInAsync(api, client, "genbsafe01");
        var safe = new PlayerSafe(
            api.Services.GetRequiredService<NpgsqlDataSource>(), api.Services.GetRequiredService<ILedger>(), TimeProvider.System, NullLogger<PlayerSafe>.Instance);
        Assert.IsType<SafeMoveOutcome.Moved>(await safe.MoveAsync(playerId, SafeMove.Deposit, 1_234_567, Guid.NewGuid(), Ct));
        var entries = await api.Db.ScalarAsync<long>("SELECT count(*) FROM ledger.entry");

        using var loaded = await ReadAsync(await client.SendAsync(WithSession(HttpMethod.Post, "/api/pay/safe-load", session.SessionId, ""), Ct));
        AssertKeys(loaded.RootElement, "status", "code", "message", "data");
        Assert.Equal("OK", loaded.RootElement.GetProperty("status").GetString());
        Assert.Equal(200, loaded.RootElement.GetProperty("code").GetInt32());
        var row = Assert.Single(loaded.RootElement.GetProperty("data").EnumerateArray());
        // Both balances since chat 03 of the fourth round: the profile popup reads main_balance beside it (T627/PopupUserInfo.ts:367-368).
        AssertKeys(row, "main_balance", "extra_balance");
        var inLedger = await api.Db.ScalarAsync<long>(
            $"SELECT balance FROM ledger.account WHERE kind = {(short)AccountKind.PlayerSafe} AND owner_id = {playerId}");
        var mainInLedger = await api.Db.ScalarAsync<long>(
            $"SELECT balance FROM ledger.account WHERE kind = {(short)AccountKind.PlayerMain} AND owner_id = {playerId}");
        Assert.Equal(1_234_567, inLedger);
        Assert.Equal(inLedger, row.GetProperty("extra_balance").GetInt64());
        Assert.Equal(mainInLedger, row.GetProperty("main_balance").GetInt64());
        Assert.Equal(entries, await api.Db.ScalarAsync<long>("SELECT count(*) FROM ledger.entry"));

        using var noSession = await ReadAsync(await client.PostAsync("/api/pay/safe-load", Untyped(""), Ct));
        AssertError(noSession, 401, IdentityMessages.SessionEnded);

        using var loggedOut = await ReadAsync(await client.SendAsync(WithSession(HttpMethod.Post, "/api/user/logout", session.SessionId, ""), Ct));
        AssertKeys(loggedOut.RootElement, "status", "code", "message");
        Assert.Equal("OK", loggedOut.RootElement.GetProperty("status").GetString());
        Assert.Equal(200, loggedOut.RootElement.GetProperty("code").GetInt32());

        using var afterLogout = await ReadAsync(await client.SendAsync(WithSession(HttpMethod.Post, "/api/pay/safe-load", session.SessionId, ""), Ct));
        AssertError(afterLogout, 401, IdentityMessages.SessionEnded);
        using var verifyAfter = await ReadAsync(await client.GetAsync($"/api/user/verify?token={session.SessionId}", Ct));
        AssertVerifyRefused(verifyAfter, IdentityMessages.SessionEnded);
    }

    [Fact]
    public async Task Closed_sign_up_still_spends_the_captcha_and_creates_nothing()
    {
        await using var api = await ApiAsync(registrationOpen: false);
        var client = api.CreateClient();
        var players = await api.Db.ScalarAsync<long>("SELECT count(*) FROM identity.player");

        var right = await CaptchaAsync(api, client);
        using var closed = await RegisterAsync(client, "genbclosed1", right.Token, right.Answer);
        AssertError(closed, 1, IdentityMessages.RegistrationClosed);
        using var again = await RegisterAsync(client, "genbclosed1", right.Token, right.Answer);
        AssertError(again, 203, "Mã xác thực không đúng");

        var wrong = await CaptchaAsync(api, client);
        using var wrongAnswer = await RegisterAsync(client, "genbclosed1", wrong.Token, Wrong(wrong.Answer));
        AssertError(wrongAnswer, 203, "Mã xác thực không đúng");
        using var bare = await RegisterAsync(client, "genbclosed1", null, null);
        AssertCaptchaRequired(bare);

        Assert.Equal(players, await api.Db.ScalarAsync<long>("SELECT count(*) FROM identity.player"));
        Assert.Equal(2, await api.Db.ScalarAsync<long>("SELECT count(*) FROM identity.captcha WHERE used_at IS NOT NULL"));
    }

    [Fact]
    public async Task Open_sign_up_creates_one_player_with_a_display_name_of_the_server_and_signs_it_in()
    {
        await using var api = await ApiAsync(registrationOpen: true);
        var client = api.CreateClient();

        var captcha = await CaptchaAsync(api, client);
        using var signedUp = await RegisterAsync(client, "GenbSignup1", captcha.Token, captcha.Answer);

        var root = signedUp.RootElement;
        AssertKeys(root, "status", "code", "message", "data");
        var data = Assert.Single(root.GetProperty("data").EnumerateArray());
        var displayName = data.GetProperty("fullname").GetString()!;
        Assert.Matches("^player[0-9]{8}$", displayName);
        var session = AssertSession(signedUp, "genbsignup1", displayName);
        Assert.Equal(1, await api.Db.ScalarAsync<long>(
            $"SELECT count(*) FROM identity.player WHERE username = 'genbsignup1' AND display_name = '{displayName}' AND kind = 1"));
        Assert.Equal(2, await api.Db.ScalarAsync<long>(
            $"""
            SELECT count(*) FROM ledger.account AS a JOIN identity.player AS p ON p.id = a.owner_id
             WHERE p.username = 'genbsignup1' AND a.kind IN ({(short)AccountKind.PlayerMain}, {(short)AccountKind.PlayerSafe})
            """));
        Assert.NotNull(await api.Services.GetRequiredService<IIdentityService>().AuthenticateSessionAsync(session.SessionId, Ct));
    }

    [Fact]
    public async Task Two_sign_ups_of_one_name_at_once_make_one_player()
    {
        await using var api = await ApiAsync(registrationOpen: true);
        var client = api.CreateClient();
        var first = await CaptchaAsync(api, client);
        var second = await CaptchaAsync(api, client);

        var replies = await Task.WhenAll(
            RegisterAsync(client, "genbrace01", first.Token, first.Answer),
            RegisterAsync(client, "genbrace01", second.Token, second.Answer));

        Assert.Single(replies, reply => reply.RootElement.GetProperty("status").GetString() == "OK");
        var refused = Assert.Single(replies, reply => reply.RootElement.GetProperty("status").GetString() == "FAIL");
        AssertError(refused, 1, IdentityMessages.UsernameTaken);
        Assert.Equal(1, await api.Db.ScalarAsync<long>("SELECT count(*) FROM identity.player WHERE username = 'genbrace01'"));
        foreach (var reply in replies)
        {
            reply.Dispose();
        }
    }

    [Fact]
    public async Task A_display_name_drawn_taken_is_drawn_again_a_bounded_number_of_times()
    {
        var names = new ScriptedNames("playertaken1", "playertaken1", "playerfree01");
        await using var api = await ApiAsync(registrationOpen: true, services: s => s.AddSingleton<IDisplayNameSource>(names));
        var client = api.CreateClient();
        await SignUpAsync(api, "genbholder1", "playertaken1");

        var captcha = await CaptchaAsync(api, client);
        using var signedUp = await RegisterAsync(client, "genbdrawn01", captcha.Token, captcha.Answer);
        AssertSession(signedUp, "genbdrawn01", "playerfree01");
        Assert.Equal(3, names.Drawn);

        // Every name drawn taken: the sign-up gives up after four, tells the player to try again, and creates nothing.
        names.Script("playertaken1", "playertaken1", "playertaken1", "playertaken1", "playerfree02");
        var next = await CaptchaAsync(api, client);
        using var givenUp = await RegisterAsync(client, "genbdrawn02", next.Token, next.Answer);
        AssertError(givenUp, 1, IdentityMessages.Busy);
        Assert.Equal(4, names.Drawn);
        Assert.Equal(0, await api.Db.ScalarAsync<long>("SELECT count(*) FROM identity.player WHERE username = 'genbdrawn02'"));
    }

    [Fact]
    public void The_server_s_display_names_are_valid_and_never_a_bots()
    {
        var names = new RandomDisplayNames();
        for (var i = 0; i < 2_000; i++)
        {
            var name = names.Draw();
            Assert.True(IdentityRules.IsValidDisplayName(name), name);
            Assert.Matches("^player[0-9]{8}$", name);
        }
    }

    [Fact]
    public async Task A_post_from_another_origin_runs_nothing()
    {
        await using var api = await ApiAsync(registrationOpen: true);
        var client = api.CreateClient();
        await SignUpAsync(api, "genborigin", "genbshowo1");
        var session = await SignInAsync(api, client, "genborigin");
        var captcha = await CaptchaAsync(api, client);
        var captchas = await api.Db.ScalarAsync<long>("SELECT count(*) FROM identity.captcha");

        foreach (var (path, body) in new[]
                 {
                     ("/api/user/auth", $$"""{"fg_id":"{{Fingerprint}}"}"""),
                     ("/api/user/login", Form("genborigin", Password, captcha.Token, captcha.Answer)),
                     ("/api/user/register", Form("genbforeign", Password, captcha.Token, captcha.Answer)),
                     ("/api/user/logout", ""),
                     ("/api/pay/safe-load", ""),
                 })
        {
            using var request = WithSession(HttpMethod.Post, path, session.SessionId, body);
            request.Headers.TryAddWithoutValidation("Origin", "https://evil.example");
            using var refused = await ReadAsync(await client.SendAsync(request, Ct));
            AssertError(refused, 403, IdentityMessages.Unsupported);
        }

        // Nothing ran: no image issued, the captcha unspent, no sign-up, the session alive.
        Assert.Equal(captchas, await api.Db.ScalarAsync<long>("SELECT count(*) FROM identity.captcha"));
        Assert.Equal(0, await api.Db.ScalarAsync<long>("SELECT count(*) FROM identity.player WHERE username = 'genbforeign'"));
        Assert.NotNull(await api.Services.GetRequiredService<IIdentityService>().AuthenticateSessionAsync(session.SessionId, Ct));

        // The portal's own origin, as the browser sends it: the same requests run.
        using var own = new HttpRequestMessage(HttpMethod.Post, "/api/user/login") { Content = Json(Form("genborigin", Password, captcha.Token, captcha.Answer)) };
        own.Headers.TryAddWithoutValidation("Origin", Origin);
        using var signedIn = await ReadAsync(await client.SendAsync(own, Ct));
        AssertSession(signedIn, "genborigin", "genbshowo1");
    }

    [Fact]
    public async Task Past_its_limit_an_address_is_told_so_with_http_200_and_the_session_check_with_a_503()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();

        for (var i = 0; i < 30; i++)
        {
            using var issued = await ReadAsync(await client.PostAsync("/api/user/auth", Untyped(""), Ct));
            Assert.Equal(1, issued.RootElement.GetProperty("auth").GetInt32());
        }

        using var limited = await ReadAsync(await client.PostAsync("/api/user/auth", Untyped(""), Ct));
        AssertError(limited, 429, IdentityMessages.TooManyRequests);
        Assert.Equal(30, await api.Db.ScalarAsync<long>("SELECT count(*) FROM identity.captcha"));

        for (var i = 0; i < 120; i++)
        {
            using var answered = await ReadAsync(await client.GetAsync("/api/user/verify?token=rt_bogus", Ct));
            AssertVerifyRefused(answered, IdentityMessages.SessionEnded);
        }

        // An outcome the server does not know is no answer: the socket's handler would sign the player out on any body without data.
        using var unknown = await client.GetAsync("/api/user/verify?token=rt_bogus", Ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unknown.StatusCode);
        using var unknownBody = JsonDocument.Parse(await unknown.Content.ReadAsStringAsync(Ct));
        AssertError(unknownBody, 429, IdentityMessages.TooManyRequests);
        using var loginLimited = await LoginAsync(client, "anyone001", Password, null, null);
        AssertError(loginLimited, 429, IdentityMessages.TooManyRequests);
    }

    [Fact]
    public async Task No_credential_reaches_the_logs()
    {
        var logs = new CapturedLogs();
        await using var api = await ApiAsync(registrationOpen: true, logs: logs);
        var client = api.CreateClient();

        var signUpCaptcha = await CaptchaAsync(api, client);
        using var signedUp = await RegisterAsync(client, "genblogs01", signUpCaptcha.Token, signUpCaptcha.Answer);
        var first = AssertSession(signedUp, "genblogs01", signedUp.RootElement.GetProperty("data")[0].GetProperty("fullname").GetString()!);
        var session = await SignInAsync(api, client, "genblogs01");
        var withSession = new[]
        {
            $$"""{"token":"{{session.SessionId}}","fg_id":"{{Fingerprint}}"}""",
            $$"""{"x-token":"{{session.SessionId}}","fg_id":"{{Fingerprint}}"}""",
        };
        var captchaTokens = new List<string> { signUpCaptcha.Token };
        foreach (var body in withSession)
        {
            using var issued = await ReadAsync(await client.SendAsync(WithSession(HttpMethod.Post, "/api/user/auth", session.SessionId, body), Ct));
            captchaTokens.Add(issued.RootElement.GetProperty("c").GetProperty("token").GetString()!);
        }

        using var verified = await ReadAsync(await client.GetAsync($"/api/user/verify?token={session.SessionId}&fg={Fingerprint}", Ct));
        var newToken = AssertSession(verified, "genblogs01", first.Fullname).Token;
        using var loaded = await ReadAsync(await client.SendAsync(WithSession(HttpMethod.Post, "/api/pay/safe-load", session.SessionId, ""), Ct));
        using var loggedOut = await ReadAsync(await client.SendAsync(WithSession(HttpMethod.Post, "/api/user/logout", session.SessionId, ""), Ct));

        // The capture saw the requests (a capture that saw nothing would also find no secret).
        Assert.Contains(logs.Messages, m => m.Contains("signed up", StringComparison.Ordinal));
        Assert.Contains(logs.Messages, m => m.Contains("signed in", StringComparison.Ordinal));
        var secrets = new List<string>
        {
            Password, Fingerprint, signUpCaptcha.Answer,
            first.SessionId, first.Token, first.Token2, session.SessionId, session.Token, session.Token2, newToken,
        };
        secrets.AddRange(captchaTokens);
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(logs.Messages, m => m.Contains(secret, StringComparison.Ordinal));
        }
    }

    private async Task<ApiOverDatabase> ApiAsync(bool registrationOpen = false, CapturedLogs? logs = null, Action<IServiceCollection>? services = null) =>
        new(
            await fixture.CreateDatabaseAsync(),
            logs,
            new Dictionary<string, string?>
            {
                [Portal.ConfigurationKey] = "hitclub",
                ["Identity:RegistrationOpen"] = registrationOpen ? "true" : "false",
            },
            s =>
            {
                // The fixture's databases carry Sunwin's stamp: the host is told it runs on a hitclub one.
                s.AddSingleton<IPortalStampReader>(new HitclubStamp());
                services?.Invoke(s);
            });

    private static async Task<SignedIn> SignUpAsync(ApiOverDatabase api, string username, string displayName)
    {
        var signedUp = await api.Services.GetRequiredService<IIdentityService>()
            .SignUpAsync(new SignupRequest(username, Password, displayName, null, new ClientInfo(null, null, null, null)), Ct);
        return signedUp.Value ?? throw new InvalidOperationException(signedUp.Error!.Message);
    }

    private static async Task<GenBSession> SignInAsync(ApiOverDatabase api, HttpClient client, string username)
    {
        var captcha = await CaptchaAsync(api, client);
        using var reply = await LoginAsync(client, username, Password, captcha.Token, captcha.Answer);
        return AssertSession(reply, username, reply.RootElement.GetProperty("data")[0].GetProperty("fullname").GetString()!);
    }

    private static async Task<(string Token, string Answer)> CaptchaAsync(ApiOverDatabase api, HttpClient client)
    {
        using var reply = await ReadAsync(await client.PostAsync("/api/user/auth", Untyped($$"""{"fg_id":"{{Fingerprint}}"}"""), Ct));
        var token = reply.RootElement.GetProperty("c").GetProperty("token").GetString()!;
        return (token, await AnswerOfAsync(api, token));
    }

    private static Task<string> AnswerOfAsync(ApiOverDatabase api, string token) => api.Db.ScalarAsync<string>(
        $"SELECT answer FROM identity.captcha WHERE token_hash = decode('{Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token)))}', 'hex')");

    /// <summary>Another answer of the table: its first symbol changed.</summary>
    private static string Wrong(string answer) => (answer[0] == '2' ? "3" : "2") + answer[1..];

    private static async Task<JsonDocument> LoginAsync(HttpClient client, string username, string password, string? token, string? captcha) =>
        await ReadAsync(await client.PostAsync("/api/user/login", Json(Form(username, password, token, captcha)), Ct));

    /// <summary>As PopupDangKy sends it: a JSON body without a Content-Type, <c>fullname</c> = <c>username</c>, an avatar.</summary>
    private static async Task<JsonDocument> RegisterAsync(HttpClient client, string username, string? token, string? captcha)
    {
        var body = new Dictionary<string, object?>
        {
            ["fullname"] = username,
            ["username"] = username,
            ["password"] = Password,
            ["app_id"] = "web",
            ["avatar"] = "Avatar7",
            ["os"] = "Windows",
            ["device"] = "Computer",
            ["browser"] = "chrome",
            ["referer"] = "",
            ["fg"] = Fingerprint,
            ["bunleid"] = "",
            ["version"] = "3.26.0",
        };
        if (token is not null)
        {
            body["token"] = token;
            body["captcha"] = captcha;
        }

        return await ReadAsync(await client.PostAsync("/api/user/register", Untyped(JsonSerializer.Serialize(body)), Ct));
    }

    /// <summary>As PopupDangNhap sends it, with the fields the server never reads (<c>sign</c>, <c>time</c>, <c>fg</c>…).</summary>
    private static string Form(string username, string password, string? token, string? captcha)
    {
        var body = new Dictionary<string, object?>
        {
            ["username"] = username,
            ["password"] = password,
            ["app_id"] = "web",
            ["os"] = "Windows",
            ["device"] = "Computer",
            ["browser"] = "chrome",
            ["fg"] = Fingerprint,
            ["time"] = 1_765_000_000,
            ["sign"] = "0123456789abcdef0123456789abcdef",
            ["version"] = "3.26.0",
            ["bunleid"] = "",
            ["csrf"] = "",
        };
        if (token is not null)
        {
            body["token"] = token;
            body["captcha"] = captcha;
        }

        return JsonSerializer.Serialize(body);
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    /// <summary>A body without a Content-Type: what the client's XHR sends before it holds a session.</summary>
    private static ByteArrayContent Untyped(string body) => new(Encoding.UTF8.GetBytes(body));

    private static HttpRequestMessage WithSession(HttpMethod method, string path, string session, string body)
    {
        var request = new HttpRequestMessage(method, path) { Content = Json(body) };
        request.Headers.TryAddWithoutValidation("X-TOKEN", session);
        return request;
    }

    private static GenBSession AssertSession(JsonDocument reply, string username, string displayName)
    {
        var root = reply.RootElement;
        AssertKeys(root, "status", "code", "message", "data");
        Assert.Equal("OK", root.GetProperty("status").GetString());
        Assert.Equal(200, root.GetProperty("code").GetInt32());
        var data = Assert.Single(root.GetProperty("data").EnumerateArray());
        AssertKeys(data, "session_id", "token", "token2", "username", "fullname", "avatar");
        Assert.Equal(username, data.GetProperty("username").GetString());
        Assert.Equal(displayName, data.GetProperty("fullname").GetString());
        return new GenBSession(
            data.GetProperty("session_id").GetString()!,
            data.GetProperty("token").GetString()!,
            data.GetProperty("token2").GetString()!,
            displayName);
    }

    /// <summary>An error: never a <c>data</c> key (PopupDangKy takes any <c>data</c> for a success).</summary>
    private static void AssertError(JsonDocument reply, int code, string message)
    {
        var root = reply.RootElement;
        AssertKeys(root, "status", "code", "message");
        Assert.Equal("FAIL", root.GetProperty("status").GetString());
        Assert.Equal(code, root.GetProperty("code").GetInt32());
        Assert.Equal(message, root.GetProperty("message").GetString());
    }

    private static void AssertCaptchaRequired(JsonDocument reply)
    {
        var root = reply.RootElement;
        AssertKeys(root, "status", "code", "message", "auth");
        Assert.Equal("FAIL", root.GetProperty("status").GetString());
        Assert.Equal(400, root.GetProperty("code").GetInt32());
        Assert.Equal(1, root.GetProperty("auth").GetInt32());
        Assert.Equal("Vui lòng nhập mã xác thực", root.GetProperty("message").GetString());
    }

    private static void AssertVerifyRefused(JsonDocument reply, string message)
    {
        var root = reply.RootElement;
        AssertKeys(root, "status", "code", "message", "data");
        Assert.Equal("FAIL", root.GetProperty("status").GetString());
        Assert.Equal(401, root.GetProperty("code").GetInt32());
        Assert.Equal(message, root.GetProperty("message").GetString());
        Assert.Equal(JsonValueKind.Array, root.GetProperty("data").ValueKind);
        Assert.Equal(0, root.GetProperty("data").GetArrayLength());
    }

    /// <summary>Exactly these keys, spelled exactly so: a renamed or extra key fails here, not in the client.</summary>
    private static void AssertKeys(JsonElement element, params string[] keys) =>
        Assert.Equal(keys.Order(StringComparer.Ordinal), element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));

    private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType?.ToString());
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        }
    }

    private sealed record GenBSession(string SessionId, string Token, string Token2, string Fullname);

    private sealed class HitclubStamp : IPortalStampReader
    {
        public Task<string?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<string?>("hitclub");
    }

    /// <summary>Display names in a set order, counting the draws.</summary>
    private sealed class ScriptedNames(params string[] names) : IDisplayNameSource
    {
        private Queue<string> _names = new(names);

        public int Drawn { get; private set; }

        public void Script(params string[] next)
        {
            _names = new Queue<string>(next);
            Drawn = 0;
        }

        public string Draw()
        {
            Drawn++;
            return _names.Dequeue();
        }
    }
}
