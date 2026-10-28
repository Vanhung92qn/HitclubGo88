using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The card-game bots' reserve on a real PostgreSQL (docs/THIET-KE-BOT-GAME-BAI.md §4.4): every bot with a live login — the
/// login a table's hold checks — with its main balance; a bot whose login ended, and every person, is not in it.
/// </summary>
public sealed class CardBotReserveTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_reserve_is_every_bot_with_a_live_login_and_its_main_balance()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var rich = (await h.Service.ProvisionBotAsync("reservebot01", "reservebotsh1", 250_000_000, Ct)).Value;
        var poor = (await h.Service.ProvisionBotAsync("reservebot02", "reservebotsh2", 30_000_000, Ct)).Value;
        var signedOut = (await h.Service.ProvisionBotAsync("reservebot03", "reservebotsh3", 40_000_000, Ct)).Value;
        await h.SignUpAsync("reservehuman1", "reservehumsh1");
        await using (var revoke = h.Db.Admin.CreateCommand($"UPDATE identity.login SET revoked_at = now(), revoke_reason = 1 WHERE player_id = {signedOut}"))
        {
            await revoke.ExecuteNonQueryAsync(Ct);
        }

        var reserve = await new CardBotReserveStore(h.Db.App, h.Clock).ReadAsync(Ct);

        Assert.Equal([(rich, 250_000_000L), (poor, 30_000_000L)], reserve.Select(bot => (bot.PlayerId, bot.Balance)));
        Assert.Equal(await h.Db.ScalarAsync<long>($"SELECT id FROM identity.login WHERE player_id = {rich}"), reserve[0].LoginId);
        Assert.Equal(("reservebot01", "reservebotsh1"), (reserve[0].Username, reserve[0].DisplayName));

        // A login idle past the limit is no longer live: the hold would refuse it, so the reserve does not offer it.
        h.Clock.Advance(Platform.Core.Identity.LoginPolicy.IdleLimit + TimeSpan.FromMinutes(1));
        Assert.Empty(await new CardBotReserveStore(h.Db.App, h.Clock).ReadAsync(Ct));
    }
}
