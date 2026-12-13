using Platform.Core.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// A gen-B session (docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.7): the client's session_id is the login's refresh token, which the gen-B
/// wire never exchanges. Verifying it issues one new signature on the same login and records the use, and never exchanges the
/// token; a token the Sunwin path exchanged is no gen-B session and revokes nothing; X-TOKEN names the login by the same checks
/// and writes nothing. Every login state is in <see cref="LoginStateMatrixTests"/>.
/// </summary>
public sealed class GenBSessionTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Verifying_returns_the_same_session_a_new_signature_and_the_login_handle_and_never_exchanges_the_token()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var player = await h.SignUpAsync("genbsess1", "genbshow1");
        var first = player.Tokens;
        var refreshRows = await h.CountAsync("SELECT count(*) FROM identity.refresh_token");
        var accessRows = await h.CountAsync("SELECT count(*) FROM identity.access_token");

        var verified = await h.Service.VerifySessionAsync(first.RefreshToken, Ct);
        var again = await h.Service.VerifySessionAsync(first.RefreshToken, Ct);

        Assert.True(verified.Succeeded, verified.Error?.Message);
        Assert.True(again.Succeeded, again.Error?.Message);
        var session = verified.Value!;
        Assert.Equal(first.RefreshToken, session.SessionToken);
        Assert.Equal(first.WsToken, session.WsToken);
        Assert.Equal((player.PlayerId, "genbsess1", "genbshow1"), (session.PlayerId, session.Username, session.DisplayName));
        Assert.NotEqual(first.Signature, session.Signature);
        Assert.NotEqual(session.Signature, again.Value!.Signature);
        // The new signature logs a socket in on the same login; the old one still does (a mini socket holding it reconnects).
        var loginId = await h.CountAsync($"SELECT id FROM identity.login WHERE handle = '{first.WsToken}'");
        Assert.Equal(loginId, (await h.Service.AuthenticateSocketAsync(session.Signature, Ct))?.LoginId);
        Assert.Equal(loginId, (await h.Service.AuthenticateSocketAsync(first.Signature, Ct))?.LoginId);
        // Never exchanged: the same token row, unspent; no other token issued.
        Assert.Equal(refreshRows, await h.CountAsync("SELECT count(*) FROM identity.refresh_token"));
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM identity.refresh_token WHERE used_at IS NOT NULL"));
        Assert.Equal(accessRows, await h.CountAsync("SELECT count(*) FROM identity.access_token"));
        Assert.Equal(3, await h.CountAsync($"SELECT count(*) FROM identity.socket_signature WHERE login_id = {loginId}"));
    }

    [Fact]
    public async Task Verifying_records_the_login_in_use()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var first = (await h.SignUpAsync("genbsess2", "genbshow2")).Tokens;
        h.Clock.Advance(TimeSpan.FromDays(5));

        Assert.True((await h.Service.VerifySessionAsync(first.RefreshToken, Ct)).Succeeded);

        Assert.Equal(1, await h.CountAsync(
            $"SELECT count(*) FROM identity.login WHERE handle = '{first.WsToken}' AND last_used_at = '{h.Clock.GetUtcNow():O}'::timestamptz"));
        // Five days after that verify, ten after the sign-in: past the idle limit only if the verify was not recorded.
        h.Clock.Advance(TimeSpan.FromDays(5));
        Assert.True((await h.Service.VerifySessionAsync(first.RefreshToken, Ct)).Succeeded);
    }

    [Fact]
    public async Task A_token_the_Sunwin_path_exchanged_is_no_gen_B_session_and_revokes_nothing()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var first = (await h.SignUpAsync("genbsess3", "genbshow3")).Tokens;
        var rotated = (await h.Service.ResumeAsync(first.RefreshToken, Ct)).Value!.Tokens;
        var signatures = await h.CountAsync("SELECT count(*) FROM identity.socket_signature");

        var withinGrace = await h.Service.VerifySessionAsync(first.RefreshToken, Ct);
        h.Clock.Advance(LoginPolicy.RefreshTokenReuseGrace + TimeSpan.FromSeconds(1));
        var afterGrace = await h.Service.VerifySessionAsync(first.RefreshToken, Ct);

        Assert.Equal(IdentityFailure.SessionEnded, withinGrace.Error?.Failure);
        Assert.Equal(IdentityFailure.SessionEnded, afterGrace.Error?.Failure);
        Assert.Null(await h.Service.AuthenticateSessionAsync(first.RefreshToken, Ct));
        Assert.Equal(signatures, await h.CountAsync("SELECT count(*) FROM identity.socket_signature"));
        // Nothing revoked: the login lives on the token that replaced it, which is itself a session never exchanged.
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM identity.login WHERE revoked_at IS NOT NULL"));
        Assert.True((await h.Service.VerifySessionAsync(rotated.RefreshToken, Ct)).Succeeded);
    }

    [Fact]
    public async Task X_TOKEN_names_the_login_of_a_live_session_and_writes_nothing()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var player = await h.SignUpAsync("genbsess4", "genbshow4");
        var t = player.Tokens;
        h.Clock.Advance(TimeSpan.FromHours(3));

        var session = await h.Service.AuthenticateSessionAsync(t.RefreshToken, Ct);

        Assert.Equal((player.PlayerId, "genbsess4", "genbshow4"), (session?.PlayerId, session?.Username, session?.DisplayName));
        Assert.Equal(await h.CountAsync($"SELECT id FROM identity.login WHERE handle = '{t.WsToken}'"), session?.LoginId);
        // Read only: the use is not recorded (the verify and the socket record it).
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM identity.login WHERE last_used_at > created_at"));
        // Only a session token names it: another credential of the same login, or a token one character off, names nobody.
        Assert.Null(await h.Service.AuthenticateSessionAsync(t.AccessToken, Ct));
        Assert.Null(await h.Service.AuthenticateSessionAsync(t.Signature, Ct));
        Assert.Null(await h.Service.AuthenticateSessionAsync(t.WsToken, Ct));
        var tampered = t.RefreshToken[..^1] + (t.RefreshToken[^1] == 'A' ? 'B' : 'A');
        Assert.Null(await h.Service.AuthenticateSessionAsync(tampered, Ct));
        Assert.False((await h.Service.VerifySessionAsync(tampered, Ct)).Succeeded);
    }

    [Fact]
    public async Task Verifies_of_one_session_at_once_each_get_a_signature_on_the_same_login()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var first = (await h.SignUpAsync("genbsess5", "genbshow5")).Tokens;

        var verified = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => h.Service.VerifySessionAsync(first.RefreshToken, Ct)));

        Assert.All(verified, v => Assert.True(v.Succeeded, v.Error?.Message));
        Assert.Equal(8, verified.Select(v => v.Value!.Signature).Distinct().Count());
        Assert.Equal(1 + 8, await h.CountAsync("SELECT count(*) FROM identity.socket_signature"));
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM identity.refresh_token WHERE used_at IS NOT NULL"));
    }
}
