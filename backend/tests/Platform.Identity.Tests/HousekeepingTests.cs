using Platform.Core.Identity;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>Housekeeping deletes what can no longer log anyone in, after its retention, and nothing that still can.</summary>
public sealed class HousekeepingTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Expired_and_ended_credentials_go_after_their_retention_and_live_ones_stay()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var ended = (await h.SignUpAsync("sweep0001", "sweepshow1", "secret123")).Tokens;
        await h.Service.SignOutAsync(ended.RefreshToken, null, Ct);

        // Within every retention: nothing is deleted.
        var early = await h.Housekeeping.SweepAsync(Ct);
        Assert.Equal(new IdentityHousekeeping.SweepResult(0, 0, 0, 0, 0), early);

        // A week later: the ended login's credentials go (its access token expired more than a day ago).
        h.Clock.Advance(IdentityHousekeeping.EndedLoginCredentialRetention + TimeSpan.FromMinutes(1));
        var live = (await h.Service.SignInAsync("sweep0001", "secret123", IdentityHarness.Client, Ct)).Value!.Tokens;
        var week = await h.Housekeeping.SweepAsync(Ct);
        Assert.Equal(new IdentityHousekeeping.SweepResult(1, 1, 1, 0, 0), week);
        Assert.NotNull(await h.Service.AuthenticateAccessTokenAsync(live.AccessToken, Ct));
        Assert.True((await h.Service.ResumeAsync(live.RefreshToken, Ct)).Succeeded);

        // Half a year after it ended, the login row itself goes; the player never does.
        h.Clock.Advance(IdentityHousekeeping.EndedLoginRetention);
        var halfYear = await h.Housekeeping.SweepAsync(Ct);
        Assert.Equal(1, halfYear.Logins);
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM identity.player"));
        Assert.Equal(0, await h.CountAsync(
            $"SELECT count(*) FROM identity.login WHERE handle = '{ended.WsToken}'"));
        Assert.True(LoginPolicy.LoginLifetime < IdentityHousekeeping.EndedLoginRetention);
    }
}
