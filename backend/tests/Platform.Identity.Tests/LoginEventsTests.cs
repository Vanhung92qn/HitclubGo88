using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// What identity tells the cluster after it committed (docs/THIET-KE-P4.md §4.4): every login it ends, with the reason —
/// a sign-in replacing it, a sign-out, a replayed refresh token — and nothing when nothing ended.
/// </summary>
public sealed class LoginEventsTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_sign_up_ends_no_login_and_tells_nothing()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);

        await h.SignUpAsync("events001", "eventsshow1");

        Assert.Empty(h.Bus.Published);
    }

    [Fact]
    public async Task A_sign_in_tells_which_login_it_replaced()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var first = await h.SignUpAsync("events002", "eventsshow2");
        var firstLogin = await LoginIdAsync(h, first.Tokens);

        await h.Service.SignInAsync("events002", "secret123", IdentityHarness.Client, Ct);

        var ended = Assert.IsType<LoginsEnded>(Assert.Single(h.Bus.Published));
        Assert.Equal([firstLogin], ended.LoginIds);
        Assert.Equal(LoginEnd.Replaced, ended.Reason);
    }

    [Fact]
    public async Task A_sign_out_tells_its_login_once_and_a_sign_in_after_it_replaces_nothing()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var signedUp = await h.SignUpAsync("events003", "eventsshow3");
        var login = await LoginIdAsync(h, signedUp.Tokens);

        await h.Service.SignOutAsync(signedUp.Tokens.RefreshToken, signedUp.Tokens.AccessToken, Ct);
        await h.Service.SignOutAsync(signedUp.Tokens.RefreshToken, signedUp.Tokens.AccessToken, Ct);
        await h.Service.SignInAsync("events003", "secret123", IdentityHarness.Client, Ct);

        var ended = Assert.IsType<LoginsEnded>(Assert.Single(h.Bus.Published));
        Assert.Equal([login], ended.LoginIds);
        Assert.Equal(LoginEnd.SignedOut, ended.Reason);
    }

    [Fact]
    public async Task A_replayed_refresh_token_tells_the_login_it_revoked()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var signedUp = await h.SignUpAsync("events004", "eventsshow4");
        var login = await LoginIdAsync(h, signedUp.Tokens);
        Assert.True((await h.Service.ResumeAsync(signedUp.Tokens.RefreshToken, Ct)).Succeeded);
        h.Clock.Advance(LoginPolicy.RefreshTokenReuseGrace + TimeSpan.FromSeconds(1));

        await h.Service.ResumeAsync(signedUp.Tokens.RefreshToken, Ct);

        var ended = Assert.IsType<LoginsEnded>(Assert.Single(h.Bus.Published));
        Assert.Equal([login], ended.LoginIds);
        Assert.Equal(LoginEnd.RefreshTokenReplayed, ended.Reason);
    }

    private static Task<long> LoginIdAsync(IdentityHarness h, LoginTokens tokens) =>
        h.CountAsync($"SELECT id FROM identity.login WHERE handle = '{tokens.WsToken}'");
}
