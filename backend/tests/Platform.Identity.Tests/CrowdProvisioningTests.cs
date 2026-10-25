using Platform.Core.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The crowd's accounts (P7c, player kind 3): an IDENTITY is a name and nothing else — no wallet, no grant, no login, no way to
/// sign in (owner, Q4: it holds nothing); a POOL is funded and logged in exactly as a bot, so its chunks are bets like any.
/// </summary>
public sealed class CrowdProvisioningTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_crowd_identity_is_a_name_and_nothing_else()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);

        var created = await h.Service.ProvisionCrowdIdentityAsync("crowdname01", "crowdshow01", Ct);

        Assert.True(created.Succeeded, created.Error?.Message);
        var id = created.Value;
        Assert.Equal(1L, await h.CountAsync($"SELECT count(*) FROM identity.player WHERE id = {id} AND kind = 3 AND referrer_id IS NULL AND referral_path = '{id}'"));
        Assert.Equal(0L, await h.CountAsync($"SELECT count(*) FROM identity.login WHERE player_id = {id}"));
        Assert.Equal(0L, await h.CountAsync($"SELECT count(*) FROM ledger.account WHERE owner_id = {id} AND kind IN (1, 2)"));
        Assert.Equal(0L, await h.CountAsync("SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account"));
        // A sign-in looks for people only; the identity's password secret was thrown away anyway.
        Assert.Equal(IdentityFailure.WrongCredentials, (await h.Service.SignInAsync("crowdname01", "secret123", IdentityHarness.Client, Ct)).Error?.Failure);
    }

    [Fact]
    public async Task A_crowd_identitys_taken_name_is_told_apart_and_a_bad_name_refused()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        Assert.True((await h.Service.ProvisionCrowdIdentityAsync("crowdname02", "crowdshow02", Ct)).Succeeded);

        Assert.Equal(IdentityFailure.UsernameTaken, (await h.Service.ProvisionCrowdIdentityAsync("crowdname02", "crowdshow03", Ct)).Error?.Failure);
        Assert.Equal(IdentityFailure.DisplayNameTaken, (await h.Service.ProvisionCrowdIdentityAsync("crowdname03", "crowdshow02", Ct)).Error?.Failure);
        Assert.Equal(IdentityFailure.InvalidDisplayName, (await h.Service.ProvisionCrowdIdentityAsync("crowdname04", "short", Ct)).Error?.Failure);
        Assert.Equal(IdentityFailure.DisplayNameSameAsUsername, (await h.Service.ProvisionCrowdIdentityAsync("crowdname05", "crowdname05", Ct)).Error?.Failure);
    }

    [Fact]
    public async Task A_crowd_pool_is_funded_and_logged_in_as_a_bot()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);

        var created = await h.Service.ProvisionCrowdPoolAsync("crowdpool01", "crowdpoolsh1", Ct);

        Assert.True(created.Succeeded, created.Error?.Message);
        var id = created.Value;
        Assert.Equal(1L, await h.CountAsync($"SELECT count(*) FROM identity.player WHERE id = {id} AND kind = 3"));
        Assert.Equal(IdentityHarness.Grant, await h.CountAsync($"SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = {id}"));
        Assert.Equal(1L, await h.CountAsync($"SELECT count(*) FROM identity.login WHERE player_id = {id} AND revoked_at IS NULL AND user_agent = 'crowd'"));
        Assert.Equal(0L, await h.CountAsync("SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account"));
    }
}
