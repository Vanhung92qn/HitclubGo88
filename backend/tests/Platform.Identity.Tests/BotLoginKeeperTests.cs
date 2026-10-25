using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The worker keeps the logins of the whole bot reserve alive (docs/THIET-KE-BOT-CHUNG.md §2.1): every bot with a login not
/// revoked — whether a game plays it or not — and nobody else; a crowd pool's login stays its director's to keep. Whether a
/// login lives is asked of the identity service itself, on its own clock.
/// </summary>
public sealed class BotLoginKeeperTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_pass_keeps_every_bots_login_alive_and_nobody_elses()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var first = await BotAsync(h, "reservebot1", "reserveshow1");
        var second = await BotAsync(h, "reservebot2", "reserveshow2");
        var person = await h.SignUpAsync("reservehum1", "reservehumsh1");
        var personLogin = await LoginOfAsync(h, person.PlayerId);
        var pool = await h.Service.ProvisionCrowdPoolAsync("reservepool1", "reservepoolsh1", Ct);
        Assert.True(pool.Succeeded, pool.Error?.Message);
        var poolLogin = await LoginOfAsync(h, pool.Value);
        h.Clock.Advance(TimeSpan.FromDays(29));

        using var keeper = new BotLoginKeeper(h.Db.App, h.Clock, NullLogger<BotLoginKeeper>.Instance);
        Assert.Equal(2, await keeper.KeepAsync(Ct));
        h.Clock.Advance(TimeSpan.FromDays(2));

        Assert.Equal(LoginEnd.None, await EndOfAsync(h, first.Login));
        Assert.Equal(LoginEnd.None, await EndOfAsync(h, second.Login));
        Assert.Equal(LoginEnd.Expired, await EndOfAsync(h, personLogin));
        Assert.Equal(LoginEnd.Expired, await EndOfAsync(h, poolLogin));
    }

    [Fact]
    public async Task A_lapsed_bot_login_lives_again_a_revoked_one_stays_ended_and_a_second_pass_moves_nothing()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var lapsed = await BotAsync(h, "lapsedbot1", "lapsedshow1");
        var revoked = await BotAsync(h, "revokdbot1", "revokdshow1");
        await using (var revoke = h.Db.Admin.CreateCommand($"UPDATE identity.login SET revoked_at = '2026-10-05T03:00:01Z', revoke_reason = 1 WHERE id = {revoked.Login}"))
        {
            Assert.Equal(1, await revoke.ExecuteNonQueryAsync(Ct));
        }

        h.Clock.Advance(TimeSpan.FromDays(31));
        Assert.Equal(LoginEnd.Expired, await EndOfAsync(h, lapsed.Login));

        using var keeper = new BotLoginKeeper(h.Db.App, h.Clock, NullLogger<BotLoginKeeper>.Instance);
        Assert.Equal(1, await keeper.KeepAsync(Ct));
        var kept = await ExpiresAtAsync(h, lapsed.Login);
        Assert.Equal(1, await keeper.KeepAsync(Ct));

        Assert.Equal(LoginEnd.None, await EndOfAsync(h, lapsed.Login));
        Assert.Equal(LoginEnd.SignedOut, await EndOfAsync(h, revoked.Login));
        Assert.Equal(h.Clock.GetUtcNow() + LoginPolicy.LoginLifetime, kept);
        Assert.Equal(kept, await ExpiresAtAsync(h, lapsed.Login));
    }

    [Fact]
    public async Task The_service_keeps_the_logins_as_it_starts()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var bot = await BotAsync(h, "startbot01", "startshow01");
        h.Clock.Advance(TimeSpan.FromDays(29));

        using var keeper = new BotLoginKeeper(h.Db.App, h.Clock, NullLogger<BotLoginKeeper>.Instance);
        await keeper.StartAsync(Ct);
        try
        {
            // The first pass runs at once; the next one only half an hour later.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            var expected = h.Clock.GetUtcNow() + LoginPolicy.LoginLifetime;
            while (await ExpiresAtAsync(h, bot.Login) != expected)
            {
                await Task.Delay(50, timeout.Token);
            }
        }
        finally
        {
            await keeper.StopAsync(Ct);
        }
    }

    private static async Task<(long Bot, long Login)> BotAsync(IdentityHarness h, string username, string displayName)
    {
        var bot = await h.Service.ProvisionBotAsync(username, displayName, Ct);
        Assert.True(bot.Succeeded, bot.Error?.Message);
        return (bot.Value, await LoginOfAsync(h, bot.Value));
    }

    private static Task<long> LoginOfAsync(IdentityHarness h, long playerId) =>
        h.Db.ScalarAsync<long>($"SELECT id FROM identity.login WHERE player_id = {playerId} AND revoked_at IS NULL");

    private static async Task<LoginEnd> EndOfAsync(IdentityHarness h, long login) => (await h.Service.CheckLoginsAsync([login], Ct))[login];

    private static async Task<DateTimeOffset> ExpiresAtAsync(IdentityHarness h, long login)
    {
        await using var command = h.Db.Admin.CreateCommand($"SELECT expires_at FROM identity.login WHERE id = {login}");
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        return reader.GetFieldValue<DateTimeOffset>(0);
    }
}
