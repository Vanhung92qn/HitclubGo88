using Platform.Core.Identity;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// Bot provisioning (P7): <see cref="IIdentityService.ProvisionBotAsync"/> makes a kind = 2 player with a funded wallet
/// and a login — through the same ledger path as a sign-up, so the books stay balanced — and out of the referral tree,
/// so a bot's invite code refers no one.
/// </summary>
public sealed class BotProvisioningTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_provisioned_bot_is_a_kind_2_player_with_a_funded_wallet_a_login_and_no_referrer()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);

        var result = await h.Service.ProvisionBotAsync("botuser0001", "botshow0001", Ct);

        Assert.True(result.Succeeded, result.Error?.Message);
        var id = result.Value;
        // The explicit bot label: kind = 2, and out of the referral tree.
        Assert.Equal(1L, await h.CountAsync($"SELECT count(*) FROM identity.player WHERE id = {id} AND kind = 2"));
        Assert.Equal(1L, await h.CountAsync($"SELECT count(*) FROM identity.player WHERE id = {id} AND referrer_id IS NULL"));
        // player_main (account kind 1) holds the grant; player_safe (kind 2) is empty.
        Assert.Equal(IdentityHarness.Grant, await h.CountAsync($"SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = {id}"));
        Assert.Equal(0L, await h.CountAsync($"SELECT balance FROM ledger.account WHERE kind = 2 AND owner_id = {id}"));
        // One live login, so a bot's bets pass the live-session check like a player's.
        Assert.Equal(1L, await h.CountAsync($"SELECT count(*) FROM identity.login WHERE player_id = {id} AND revoked_at IS NULL"));
        // The grant was minted from coin_issuance in one balanced transaction: every balance still sums to zero.
        Assert.Equal(0L, await h.CountAsync("SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account"));
    }

    /// <summary>
    /// The card-game bots' reserve (docs/THIET-KE-BOT-GAME-BAI.md §4.4): a bot funded with its own grant holds exactly that,
    /// minted in the same one balanced transaction as the sign-up grant.
    /// </summary>
    [Fact]
    public async Task A_bot_provisioned_with_its_own_grant_holds_exactly_that_and_the_books_still_balance()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);

        var result = await h.Service.ProvisionBotAsync("botgrant001", "botgrantsh1", 87_654_000, Ct);

        Assert.True(result.Succeeded, result.Error?.Message);
        Assert.NotEqual(IdentityHarness.Grant, 87_654_000);
        Assert.Equal(87_654_000L, await h.CountAsync($"SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = {result.Value}"));
        Assert.Equal(1L, await h.CountAsync("SELECT count(*) FROM ledger.transaction"));
        Assert.Equal(0L, await h.CountAsync("SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account"));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-5L)]
    [InlineData(IdentityOptions.MaxSignupGrant + 1)]
    public async Task A_grant_out_of_bounds_is_refused_before_anything_is_written(long grant)
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => h.Service.ProvisionBotAsync("botgrant002", "botgrantsh2", grant, Ct));

        Assert.Equal(0L, await h.CountAsync("SELECT count(*) FROM identity.player WHERE kind = 2"));
        Assert.Equal(0L, await h.CountAsync("SELECT count(*) FROM ledger.transaction"));
    }

    [Fact]
    public async Task A_bots_invite_code_refers_no_one()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var bot = await h.Service.ProvisionBotAsync("botref0001", "botrefshow1", Ct);
        Assert.True(bot.Succeeded, bot.Error?.Message);
        var botCode = await h.Db.ScalarAsync<string>($"SELECT invite_code FROM identity.player WHERE id = {bot.Value}");

        var human = await h.SignUpAsync("humanref01", "humanrefsh1", inviteCode: botCode);

        // Signed up under the bot's invite code, yet the human has no referrer: a bot is out of the referral tree.
        Assert.Equal(1L, await h.CountAsync($"SELECT count(*) FROM identity.player WHERE id = {human.PlayerId} AND referrer_id IS NULL"));
    }

    [Fact]
    public async Task A_human_invite_code_still_refers_the_new_player()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var referrer = await h.SignUpAsync("hrefowner1", "hrefownersh1");
        var code = await h.Db.ScalarAsync<string>($"SELECT invite_code FROM identity.player WHERE id = {referrer.PlayerId}");

        var invited = await h.SignUpAsync("hinvited01", "hinvitedsh1", inviteCode: code);

        // The kind = 1 filter did not break real referrals: a human's code still names the referrer.
        Assert.Equal(1L, await h.CountAsync($"SELECT count(*) FROM identity.player WHERE id = {invited.PlayerId} AND referrer_id = {referrer.PlayerId}"));
    }
}
