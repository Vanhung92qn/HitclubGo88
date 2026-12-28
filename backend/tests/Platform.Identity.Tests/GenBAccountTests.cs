using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The generation-B profile popup's own account work through the real API against a real database (chat 03 of the fourth round,
/// docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.8): the avatar a player picks (sixty frames, V820) and the password it changes itself. Both
/// go to <c>/api/user/update-info</c>; what the body carries says which. The captcha's answer is read from the test's own database, as
/// <see cref="GenBRestTests"/> reads it: production has no other way past it.
/// </summary>
public sealed class GenBAccountTests(PostgresFixture fixture)
{
    private const string Fingerprint = "0123456789abcdef0123456789abcdef";
    private const string Password = "secret123";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_picked_avatar_is_stored_and_comes_back_in_the_reply_the_session_and_the_next_login()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        await SignUpAsync(api, "avatarpick1", "avatarshower1");
        var session = await SignInAsync(api, client, "avatarpick1");

        // Before it picks: the face its id gives, which the page wears in the lobby and every table draws — never none.
        var id = await api.Db.ScalarAsync<long>("SELECT id FROM identity.player WHERE username = 'avatarpick1'");
        using (var unpicked = await ReadAsync(await client.GetAsync($"/api/user/verify?token={session}&fg={Fingerprint}", Ct)))
        {
            Assert.Equal(AvatarNames.Of(AvatarNames.IdFor(id, null)), unpicked.RootElement.GetProperty("data")[0].GetProperty("avatar").GetString());
        }

        // The last frame of the atlas: V432's 1..20 had no room for it (V820 widens the CHECK to 1..60).
        using (var picked = await UpdateAsync(client, session, """{"avatar":"Avatar59"}"""))
        {
            var root = picked.RootElement;
            AssertKeys(root, "status", "code", "message", "data");
            Assert.Equal(("OK", 200, ""), (root.GetProperty("status").GetString(), root.GetProperty("code").GetInt32(), root.GetProperty("message").GetString()));
            var data = Assert.Single(root.GetProperty("data").EnumerateArray());
            AssertKeys(data, "avatar");
            Assert.Equal("Avatar59", data.GetProperty("avatar").GetString());
        }

        // Stored as the id the frame names, and carried by the session the next socket LogIn reads (cmd 100's "a").
        Assert.Equal((short)60, await api.Db.ScalarAsync<short>("SELECT avatar_id FROM identity.player WHERE username = 'avatarpick1'"));
        var live = await api.Services.GetRequiredService<IIdentityService>().AuthenticateSessionAsync(session, Ct);
        Assert.Equal((short?)60, live!.AvatarId);
        Assert.Equal("Avatar59", AvatarNames.Of(AvatarNames.IdFor(live.PlayerId, live.AvatarId)));

        // And in the reply of the session check and of the next login, so a page that comes back draws the same face.
        using (var verified = await ReadAsync(await client.GetAsync($"/api/user/verify?token={session}&fg={Fingerprint}", Ct)))
        {
            Assert.Equal("Avatar59", verified.RootElement.GetProperty("data")[0].GetProperty("avatar").GetString());
        }

        var captcha = await CaptchaAsync(api, client);
        using var again = await LoginAsync(client, "avatarpick1", Password, captcha.Token, captcha.Answer);
        Assert.Equal("Avatar59", again.RootElement.GetProperty("data")[0].GetProperty("avatar").GetString());
    }

    [Fact]
    public async Task A_frame_the_atlas_does_not_hold_is_refused_and_stores_nothing()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        await SignUpAsync(api, "avatarpick2", "avatarshower2");
        var session = await SignInAsync(api, client, "avatarpick2");

        foreach (var name in new[] { "Avatar60", "Avatar07", "Avatar-1", "Avatar", "avatar3", "Avatar1x", "Avatar999" })
        {
            using var refused = await UpdateAsync(client, session, $$"""{"avatar":"{{name}}"}""");
            AssertRefused(refused, "Ảnh đại diện không hợp lệ.");
        }

        Assert.True(await api.Db.ScalarAsync<bool>("SELECT avatar_id IS NULL FROM identity.player WHERE username = 'avatarpick2'"));
    }

    [Fact]
    public async Task A_change_of_password_spends_the_captcha_and_needs_the_current_password()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        await SignUpAsync(api, "changepw001", "changeshower1");
        var session = await SignInAsync(api, client, "changepw001");

        // No captcha at all: the box the popup shows, code 400 (its one toast), auth 1 as at login.
        using (var missing = await UpdateAsync(client, session, $$"""{"fullname":"changeshower1","password":"newsecret1","old_password":"{{Password}}"}"""))
        {
            var root = missing.RootElement;
            AssertKeys(root, "status", "code", "message", "auth");
            Assert.Equal((400, "Vui lòng nhập mã xác thực"), (root.GetProperty("code").GetInt32(), root.GetProperty("message").GetString()));
        }

        // A wrong answer: 203, the code the popup answers with a new image.
        var wrong = await CaptchaAsync(api, client);
        using (var refused = await UpdateAsync(client, session, Body("newsecret1", Password, wrong.Token, Wrong(wrong.Answer))))
        {
            AssertRefused(refused, "Mã xác thực không đúng", 203);
        }

        // The right answer with the wrong current password: told apart from a weak new one, and the image is spent all the same.
        var spent = await CaptchaAsync(api, client);
        using (var refused = await UpdateAsync(client, session, Body("newsecret1", "secret124", spent.Token, spent.Answer)))
        {
            AssertRefused(refused, "Mật khẩu hiện tại không đúng.");
        }

        using (var reused = await UpdateAsync(client, session, Body("newsecret1", Password, spent.Token, spent.Answer)))
        {
            AssertRefused(reused, "Mã xác thực không đúng", 203);
        }

        // The new password equal to the old one, and one too weak for the server's own rule: nothing written either way.
        var same = await CaptchaAsync(api, client);
        using (var refused = await UpdateAsync(client, session, Body(Password, Password, same.Token, same.Answer)))
        {
            AssertRefused(refused, "Mật khẩu mới phải khác mật khẩu hiện tại.");
        }

        var weak = await CaptchaAsync(api, client);
        using (var refused = await UpdateAsync(client, session, Body("abcdefgh", Password, weak.Token, weak.Answer)))
        {
            AssertRefused(refused, "Mật khẩu tối thiểu 6 kí tự gồm chữ và số");
        }

        // Through all of it the old password is still the one that signs in, and the session still lives.
        using var verified = await ReadAsync(await client.GetAsync($"/api/user/verify?token={session}&fg={Fingerprint}", Ct));
        Assert.Equal("OK", verified.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_changed_password_keeps_the_page_that_changed_it_and_only_the_new_one_signs_in_again()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        await SignUpAsync(api, "changepw002", "changeshower2");
        var session = await SignInAsync(api, client, "changepw002");

        var captcha = await CaptchaAsync(api, client);
        using (var changed = await UpdateAsync(client, session, Body("newsecret1", Password, captcha.Token, captcha.Answer)))
        {
            var root = changed.RootElement;
            AssertKeys(root, "status", "code", "message", "data");
            Assert.Equal(("OK", 200), (root.GetProperty("status").GetString(), root.GetProperty("code").GetInt32()));
            var data = Assert.Single(root.GetProperty("data").EnumerateArray());
            AssertKeys(data, "password_level");
            // 1 is the one value the popup will not close on (PopupChangePassword.ts:216-220).
            Assert.Equal(2, data.GetProperty("password_level").GetInt32());
        }

        // The page that changed it plays on: its login is untouched, so nothing carries the new reason (V820).
        Assert.Equal(
            1L,
            await api.Db.ScalarAsync<long>("SELECT count(*) FROM identity.login AS l JOIN identity.player AS p ON p.id = l.player_id WHERE p.username = 'changepw002' AND l.revoked_at IS NULL"));
        Assert.Equal(
            0L,
            await api.Db.ScalarAsync<long>("SELECT count(*) FROM identity.login AS l JOIN identity.player AS p ON p.id = l.player_id WHERE p.username = 'changepw002' AND l.revoke_reason = 10"));

        // Its session still verifies and still authenticates: the popup needs no sign-in step (PopupChangePassword.ts:181-193).
        using (var alive = await ReadAsync(await client.GetAsync($"/api/user/verify?token={session}&fg={Fingerprint}", Ct)))
        {
            Assert.Equal("OK", alive.RootElement.GetProperty("status").GetString());
        }

        var identity = api.Services.GetRequiredService<IIdentityService>();
        var still = await identity.AuthenticateSessionAsync(session, Ct);
        Assert.NotNull(still);

        // The other half of the predicate, which no live login can show while uq_login_one_live (V005) holds one per player: asked to
        // keep none, the same change ends the login it was called on, with this reason and no other.
        var ended = await identity.ChangePasswordAsync(still.PlayerId, null, "newsecret1", "newsecret2", Ct);
        Assert.True(ended.Succeeded, ended.Error?.Message);
        Assert.Equal([still.LoginId], ended.Value!.EndedLogins);
        Assert.Equal(
            1L,
            await api.Db.ScalarAsync<long>("SELECT count(*) FROM identity.login AS l JOIN identity.player AS p ON p.id = l.player_id WHERE p.username = 'changepw002' AND l.revoke_reason = 10"));
        Assert.Null(await identity.AuthenticateSessionAsync(session, Ct));

        // Neither password that was replaced signs in; the last one does.
        foreach (var gone in new[] { Password, "newsecret1" })
        {
            var old = await CaptchaAsync(api, client);
            using var refused = await LoginAsync(client, "changepw002", gone, old.Token, old.Answer);
            AssertRefused(refused, "Tên đăng nhập hoặc mật khẩu không đúng.", 1);
        }

        var fresh = await CaptchaAsync(api, client);
        using var signedIn = await LoginAsync(client, "changepw002", "newsecret2", fresh.Token, fresh.Answer);
        Assert.Equal("OK", signedIn.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Update_info_without_a_session_or_without_anything_to_change_says_so_in_the_one_code_the_popups_toast()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        await SignUpAsync(api, "changepw003", "changeshower3");
        var session = await SignInAsync(api, client, "changepw003");

        using (var stale = await UpdateAsync(client, "rt_not-a-session", """{"avatar":"Avatar3"}"""))
        {
            AssertRefused(stale, "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.");
        }

        // A rename or a number through this command: neither is served yet, and said so rather than left hanging.
        using (var nothing = await UpdateAsync(client, session, """{"fullname":"changeshower3"}"""))
        {
            AssertRefused(nothing, "Chức năng này chưa được hỗ trợ.");
        }
    }

    /// <summary>
    /// The seat frames of the generation-B games spell the picked avatar, and a player who picked none wears the face its id gives it —
    /// over all sixty, so a table of bots is a table of different faces.
    /// </summary>
    [Theory]
    [InlineData(null, 1)]
    [InlineData((short)1, 1)]
    [InlineData((short)60, 60)]
    [InlineData((short)0, 1)]
    [InlineData((short)61, 1)]
    public void A_seats_avatar_is_the_one_the_player_picked_else_the_one_its_id_gives(short? picked, int shown)
    {
        // Player 60 * k: its id gives the first face, so a pick outside the atlas shows as none.
        Assert.Equal(shown, AvatarNames.IdFor(AvatarNames.Count * 3, picked));
        Assert.Equal("Avatar" + (shown - 1), AvatarNames.Of(AvatarNames.IdFor(AvatarNames.Count * 3, picked)));
    }

    [Fact]
    public void Sixty_players_in_a_row_who_never_picked_wear_sixty_faces()
    {
        var faces = Enumerable.Range(1_000, AvatarNames.Count).Select(playerId => AvatarNames.Of(AvatarNames.IdFor(playerId, null)));

        Assert.Equal(AvatarNames.Count, faces.Distinct().Count());
    }

    private static string Body(string password, string oldPassword, string token, string captcha) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["fullname"] = "whatever",
            ["password"] = password,
            ["old_password"] = oldPassword,
            ["token"] = token,
            ["captcha"] = captcha,
        });

    private async Task<ApiOverDatabase> ApiAsync() =>
        new(
            await fixture.CreateDatabaseAsync(),
            null,
            new Dictionary<string, string?> { [Portal.ConfigurationKey] = "hitclub" },
            // The fixture's databases carry Sunwin's stamp: the host is told it runs on a hitclub one.
            s => s.AddSingleton<IPortalStampReader>(new HitclubStampForAccounts()));

    private static async Task SignUpAsync(ApiOverDatabase api, string username, string displayName)
    {
        var signedUp = await api.Services.GetRequiredService<IIdentityService>()
            .SignUpAsync(new SignupRequest(username, Password, displayName, null, new ClientInfo(null, null, null, null)), Ct);
        if (!signedUp.Succeeded)
        {
            throw new InvalidOperationException(signedUp.Error!.Message);
        }
    }

    /// <summary>Signs in through the REST and gives back the <c>session_id</c> every later call carries in <c>X-TOKEN</c>.</summary>
    private static async Task<string> SignInAsync(ApiOverDatabase api, HttpClient client, string username)
    {
        var captcha = await CaptchaAsync(api, client);
        using var reply = await LoginAsync(client, username, Password, captcha.Token, captcha.Answer);
        Assert.Equal("OK", reply.RootElement.GetProperty("status").GetString());
        return reply.RootElement.GetProperty("data")[0].GetProperty("session_id").GetString()!;
    }

    private static async Task<(string Token, string Answer)> CaptchaAsync(ApiOverDatabase api, HttpClient client)
    {
        using var reply = await ReadAsync(await client.PostAsync("/api/user/auth", Untyped($$"""{"fg_id":"{{Fingerprint}}"}"""), Ct));
        var token = reply.RootElement.GetProperty("c").GetProperty("token").GetString()!;
        return (token, await api.Db.ScalarAsync<string>(
            $"SELECT answer FROM identity.captcha WHERE token_hash = decode('{Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token)))}', 'hex')"));
    }

    /// <summary>Another answer of the table: its first symbol changed.</summary>
    private static string Wrong(string answer) => (answer[0] == '2' ? "3" : "2") + answer[1..];

    private static async Task<JsonDocument> LoginAsync(HttpClient client, string username, string password, string token, string captcha)
    {
        var body = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["username"] = username,
            ["password"] = password,
            ["token"] = token,
            ["captcha"] = captcha,
            ["fg"] = Fingerprint,
        });
        return await ReadAsync(await client.PostAsync("/api/user/login", new StringContent(body, Encoding.UTF8, "application/json"), Ct));
    }

    private static async Task<JsonDocument> UpdateAsync(HttpClient client, string session, string body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/user/update-info")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("X-TOKEN", session);
        return await ReadAsync(await client.SendAsync(request, Ct));
    }

    private static void AssertRefused(JsonDocument reply, string message, int code = 400)
    {
        var root = reply.RootElement;
        AssertKeys(root, "status", "code", "message");
        Assert.Equal("FAIL", root.GetProperty("status").GetString());
        Assert.Equal(code, root.GetProperty("code").GetInt32());
        Assert.Equal(message, root.GetProperty("message").GetString());
    }

    /// <summary>Exactly these keys, spelled exactly so: a renamed or extra key fails here, not in the client.</summary>
    private static void AssertKeys(JsonElement element, params string[] keys) =>
        Assert.Equal(keys.Order(StringComparer.Ordinal), element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));

    private static ByteArrayContent Untyped(string body) => new(Encoding.UTF8.GetBytes(body));

    private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        }
    }

    private sealed class HitclubStampForAccounts : IPortalStampReader
    {
        public Task<string?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<string?>("hitclub");
    }
}
