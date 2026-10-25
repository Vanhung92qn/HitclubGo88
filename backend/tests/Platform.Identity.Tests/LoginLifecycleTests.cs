using Platform.Core.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// A login after sign-in (P3 verify table): loginToken rotates the refresh token and keeps the socket handle; a token
/// replayed after its grace period revokes the whole login; refreshToken never rotates; sign-out ends every credential
/// of exactly one login; everything expires on time; a tampered credential is refused.
/// </summary>
public sealed class LoginLifecycleTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Resuming_rotates_the_refresh_token_issues_fresh_credentials_and_keeps_the_socket_handle()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var first = (await h.SignUpAsync("cycle0001", "cycleshow1")).Tokens;

        var resumed = await h.Service.ResumeAsync(first.RefreshToken, Ct);

        Assert.True(resumed.Succeeded, resumed.Error?.Message);
        var next = resumed.Value!.Tokens;
        Assert.NotEqual(first.RefreshToken, next.RefreshToken);
        Assert.NotEqual(first.AccessToken, next.AccessToken);
        Assert.NotEqual(first.Signature, next.Signature);
        // A tab coming back keeps its old ?token= (LobbyViewController.ts:865-901): the handle must not change.
        Assert.Equal(first.WsToken, next.WsToken);
        // The previous access token and signature stay valid: another tab may still hold them.
        Assert.NotNull(await h.Service.AuthenticateAccessTokenAsync(first.AccessToken, Ct));
        Assert.NotNull(await h.Service.AuthenticateSocketAsync(first.Signature, Ct));
        Assert.NotNull(await h.Service.AuthenticateSocketAsync(next.Signature, Ct));
        Assert.True(await h.Service.IsKnownHandleAsync(next.WsToken, Ct));
    }

    [Fact]
    public async Task A_refresh_token_presented_again_within_the_grace_period_is_a_second_tab_not_a_theft()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var first = (await h.SignUpAsync("cycle0002", "cycleshow2")).Tokens;

        var tabA = await h.Service.ResumeAsync(first.RefreshToken, Ct);
        h.Clock.Advance(LoginPolicy.RefreshTokenReuseGrace - TimeSpan.FromSeconds(1));
        var tabB = await h.Service.ResumeAsync(first.RefreshToken, Ct);

        Assert.True(tabA.Succeeded && tabB.Succeeded);
        Assert.NotEqual(tabA.Value!.Tokens.RefreshToken, tabB.Value!.Tokens.RefreshToken);
        Assert.True((await h.Service.ResumeAsync(tabA.Value.Tokens.RefreshToken, Ct)).Succeeded);
        Assert.True((await h.Service.ResumeAsync(tabB.Value.Tokens.RefreshToken, Ct)).Succeeded);
    }

    [Fact]
    public async Task A_refresh_token_replayed_after_the_grace_period_revokes_every_credential_of_the_login()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var player = await h.SignUpAsync("cycle0003", "cycleshow3");
        var first = player.Tokens;
        var rotated = (await h.Service.ResumeAsync(first.RefreshToken, Ct)).Value!.Tokens;
        h.Clock.Advance(LoginPolicy.RefreshTokenReuseGrace + TimeSpan.FromSeconds(1));

        var replay = await h.Service.ResumeAsync(first.RefreshToken, Ct);

        Assert.Equal(IdentityFailure.SessionEnded, replay.Error?.Failure);
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM identity.login WHERE player_id = {player.PlayerId} AND revoke_reason = 2"));
        await AssertLoginEndedAsync(h, first);
        await AssertLoginEndedAsync(h, rotated);
    }

    [Fact]
    public async Task Refreshing_the_access_token_never_rotates_and_accepts_a_token_another_tab_rotated()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var first = (await h.SignUpAsync("cycle0004", "cycleshow4")).Tokens;
        await h.Service.ResumeAsync(first.RefreshToken, Ct);
        h.Clock.Advance(TimeSpan.FromMinutes(5));

        // The tab that kept the old token in memory (GameHTTPNetwork.ts:354) refreshes with it.
        var refreshed = await h.Service.RefreshAccessTokenAsync(first.RefreshToken, Ct);
        var again = await h.Service.RefreshAccessTokenAsync(first.RefreshToken, Ct);

        Assert.True(refreshed.Succeeded && again.Succeeded);
        Assert.NotEqual(refreshed.Value, again.Value);
        Assert.NotNull(await h.Service.AuthenticateAccessTokenAsync(refreshed.Value!, Ct));
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM identity.login WHERE revoked_at IS NOT NULL"));
    }

    [Fact]
    public async Task Signing_out_ends_every_credential_of_that_login_and_of_no_other()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        // P4.2: the other login is another player's — one live login per player (docs/THIET-KE-P4.md §4.5.1).
        var other = (await h.SignUpAsync("cycle0015", "cycleshow15", "secret123")).Tokens;
        var mine = (await h.SignUpAsync("cycle0005", "cycleshow5", "secret123")).Tokens;

        await h.Service.SignOutAsync(mine.RefreshToken, mine.AccessToken, Ct);
        await h.Service.SignOutAsync(mine.RefreshToken, mine.AccessToken, Ct);

        await AssertLoginEndedAsync(h, mine);
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM identity.login WHERE revoke_reason = 1"));
        Assert.NotNull(await h.Service.AuthenticateAccessTokenAsync(other.AccessToken, Ct));
        Assert.True((await h.Service.ResumeAsync(other.RefreshToken, Ct)).Succeeded);
    }

    [Fact]
    public async Task Signing_out_with_either_credential_alone_is_enough()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        // P4.2: two players — a second sign-in of one player would end the first login itself (§4.5.1).
        var byRefresh = (await h.SignUpAsync("cycle0006", "cycleshow6", "secret123")).Tokens;
        var byAccess = (await h.SignUpAsync("cycle0016", "cycleshow16", "secret123")).Tokens;

        await h.Service.SignOutAsync(byRefresh.RefreshToken, null, Ct);
        await h.Service.SignOutAsync(null, byAccess.AccessToken, Ct);

        await AssertLoginEndedAsync(h, byRefresh);
        await AssertLoginEndedAsync(h, byAccess);
        // Ended by those sign-outs, not otherwise.
        Assert.Equal(2, await h.CountAsync("SELECT count(*) FROM identity.login WHERE revoke_reason = 1"));
    }

    [Fact]
    public async Task Credentials_expire_on_time()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var tokens = (await h.SignUpAsync("cycle0007", "cycleshow7")).Tokens;

        h.Clock.Advance(LoginPolicy.AccessTokenLifetime - TimeSpan.FromSeconds(1));
        Assert.NotNull(await h.Service.AuthenticateAccessTokenAsync(tokens.AccessToken, Ct));
        h.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Null(await h.Service.AuthenticateAccessTokenAsync(tokens.AccessToken, Ct));

        // Idle: a week without a page load, a tab return or a refresh ends the login.
        h.Clock.Advance(LoginPolicy.IdleLimit);
        await AssertLoginEndedAsync(h, tokens);
    }

    [Fact]
    public async Task An_active_login_still_ends_thirty_days_after_its_password_sign_in()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var tokens = (await h.SignUpAsync("cycle0008", "cycleshow8")).Tokens;
        var current = tokens.RefreshToken;
        // Used every six days: never idle.
        for (var elapsed = TimeSpan.Zero; elapsed + TimeSpan.FromDays(6) < LoginPolicy.LoginLifetime; elapsed += TimeSpan.FromDays(6))
        {
            h.Clock.Advance(TimeSpan.FromDays(6));
            var resumed = await h.Service.ResumeAsync(current, Ct);
            Assert.True(resumed.Succeeded, resumed.Error?.Message);
            current = resumed.Value!.Tokens.RefreshToken;
        }

        h.Clock.Advance(TimeSpan.FromDays(6));

        Assert.Equal(IdentityFailure.SessionEnded, (await h.Service.ResumeAsync(current, Ct)).Error?.Failure);
    }

    [Fact]
    public async Task A_tampered_credential_or_one_of_another_kind_is_refused()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var t = (await h.SignUpAsync("cycle0009", "cycleshow9")).Tokens;

        Assert.Null(await h.Service.AuthenticateAccessTokenAsync(Tamper(t.AccessToken), Ct));
        Assert.Null(await h.Service.AuthenticateSocketAsync(Tamper(t.Signature), Ct));
        Assert.False(await h.Service.IsKnownHandleAsync(Tamper(t.WsToken), Ct));
        Assert.Equal(IdentityFailure.SessionEnded, (await h.Service.ResumeAsync(Tamper(t.RefreshToken), Ct)).Error?.Failure);
        Assert.Equal(IdentityFailure.SessionEnded, (await h.Service.RefreshAccessTokenAsync(Tamper(t.RefreshToken), Ct)).Error?.Failure);
        // Right value, wrong kind.
        Assert.Null(await h.Service.AuthenticateAccessTokenAsync(t.Signature, Ct));
        Assert.Null(await h.Service.AuthenticateSocketAsync(t.AccessToken, Ct));
        Assert.Equal(IdentityFailure.SessionEnded, (await h.Service.ResumeAsync(t.AccessToken, Ct)).Error?.Failure);
        // The untouched originals still work: the refusals above came from the tampering.
        Assert.NotNull(await h.Service.AuthenticateAccessTokenAsync(t.AccessToken, Ct));
        Assert.NotNull(await h.Service.AuthenticateSocketAsync(t.Signature, Ct));
    }

    private static string Tamper(string credential)
    {
        var last = credential[^1];
        return credential[..^1] + (last == 'A' ? 'B' : 'A');
    }

    private static async Task AssertLoginEndedAsync(IdentityHarness h, LoginTokens tokens)
    {
        Assert.Null(await h.Service.AuthenticateAccessTokenAsync(tokens.AccessToken, Ct));
        Assert.Null(await h.Service.AuthenticateSocketAsync(tokens.Signature, Ct));
        // Its sockets still open: their LogIn says why (docs/THIET-KE-P4.md §4.5.6).
        Assert.True(await h.Service.IsKnownHandleAsync(tokens.WsToken, Ct));
        Assert.Equal(IdentityFailure.SessionEnded, (await h.Service.ResumeAsync(tokens.RefreshToken, Ct)).Error?.Failure);
        Assert.Equal(IdentityFailure.SessionEnded, (await h.Service.RefreshAccessTokenAsync(tokens.RefreshToken, Ct)).Error?.Failure);
    }
}
