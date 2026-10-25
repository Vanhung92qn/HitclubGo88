using Npgsql;
using Platform.Core.Identity;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// Bot logins kept alive (P7, 2026-10-13): a login ends 30 days after it opened; a bot never signs in again, so without
/// this every bot bet is refused on the 30th day. <see cref="BotLogins.KeepAsync"/> (identity.keep_bot_logins, V018) keeps
/// a bot's login in use and alive — never a person's. Whether a login lives is asked of the identity service itself
/// (<see cref="IIdentityService.CheckLoginsAsync"/>), on its own clock.
/// </summary>
public sealed class BotLoginsTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_bots_login_kept_on_its_29th_day_still_lives_on_its_31st()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var (bot, login) = await BotAsync(h, "keepbot001", "keepshow001");

        h.Clock.Advance(TimeSpan.FromDays(29));
        Assert.Equal(1, await BotLogins.KeepAsync(h.Db.App, [bot], h.Clock.GetUtcNow(), Ct));
        h.Clock.Advance(TimeSpan.FromDays(2));

        Assert.Equal(LoginEnd.None, await EndOfAsync(h, login));
    }

    [Fact]
    public async Task A_bots_login_that_expired_lives_again_once_kept()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var (bot, login) = await BotAsync(h, "lapsebot01", "lapseshow01");
        h.Clock.Advance(TimeSpan.FromDays(31));
        Assert.Equal(LoginEnd.Expired, await EndOfAsync(h, login));

        Assert.Equal(1, await BotLogins.KeepAsync(h.Db.App, [bot], h.Clock.GetUtcNow(), Ct));

        Assert.Equal(LoginEnd.None, await EndOfAsync(h, login));
    }

    [Fact]
    public async Task A_crowd_pools_login_is_kept_as_a_bots()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        // A crowd pool (P7c, kind 3) bets through the same live-session check as a bot (V019).
        var pool = await h.Service.ProvisionCrowdPoolAsync("keeppool01", "keeppoolsh1", Ct);
        Assert.True(pool.Succeeded, pool.Error?.Message);
        var login = await h.Db.ScalarAsync<long>($"SELECT id FROM identity.login WHERE player_id = {pool.Value} AND revoked_at IS NULL");
        h.Clock.Advance(TimeSpan.FromDays(29));

        Assert.Equal(1, await BotLogins.KeepAsync(h.Db.App, [pool.Value], h.Clock.GetUtcNow(), Ct));
        h.Clock.Advance(TimeSpan.FromDays(2));

        Assert.Equal(LoginEnd.None, await EndOfAsync(h, login));
    }

    [Fact]
    public async Task A_persons_login_keeps_its_lifetime()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var person = await h.SignUpAsync("keephuman1", "keephumansh1");
        var login = await h.Db.ScalarAsync<long>($"SELECT id FROM identity.login WHERE player_id = {person.PlayerId} AND revoked_at IS NULL");
        h.Clock.Advance(TimeSpan.FromDays(29));

        Assert.Equal(0, await BotLogins.KeepAsync(h.Db.App, [person.PlayerId], h.Clock.GetUtcNow(), Ct));
        h.Clock.Advance(TimeSpan.FromDays(2));

        Assert.Equal(LoginEnd.Expired, await EndOfAsync(h, login));
    }

    [Fact]
    public async Task A_revoked_bot_login_stays_ended()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var (bot, login) = await BotAsync(h, "revokebot1", "revokeshow1");
        await using (var revoke = h.Db.Admin.CreateCommand($"UPDATE identity.login SET revoked_at = '2026-10-05T03:00:01Z', revoke_reason = 1 WHERE id = {login}"))
        {
            Assert.Equal(1, await revoke.ExecuteNonQueryAsync(Ct));
        }

        Assert.Equal(0, await BotLogins.KeepAsync(h.Db.App, [bot], h.Clock.GetUtcNow(), Ct));

        Assert.Equal(LoginEnd.SignedOut, await EndOfAsync(h, login));
    }

    [Fact]
    public async Task A_logins_times_only_move_forward()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var (bot, login) = await BotAsync(h, "forwardbot", "forwardshow");
        var start = h.Clock.GetUtcNow();

        await BotLogins.KeepAsync(h.Db.App, [bot], start.AddDays(20), Ct);
        // An earlier time (a host whose clock lags): neither time goes back.
        await BotLogins.KeepAsync(h.Db.App, [bot], start.AddDays(10), Ct);

        Assert.Equal(start.AddDays(20), await TimeAsync(h, $"SELECT last_used_at FROM identity.login WHERE id = {login}"));
        Assert.Equal(start.AddDays(20) + LoginPolicy.LoginLifetime, await TimeAsync(h, $"SELECT expires_at FROM identity.login WHERE id = {login}"));
    }

    [Theory]
    [InlineData("interval '31 days'")]
    [InlineData("interval '0'")]
    [InlineData("NULL")]
    public async Task A_lifetime_no_login_may_have_is_refused(string lifetime)
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var (bot, _) = await BotAsync(h, "lifebot001", "lifeshow001");

        await using var command = h.Db.App.CreateCommand($"SELECT identity.keep_bot_logins(ARRAY[{bot}]::bigint[], '2026-10-06T00:00:00Z', {lifetime})");
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteScalarAsync(Ct));

        Assert.Equal(PostgresErrorCodes.InvalidParameterValue, error.SqlState);
    }

    private static async Task<(long Bot, long Login)> BotAsync(IdentityHarness h, string username, string displayName)
    {
        var bot = await h.Service.ProvisionBotAsync(username, displayName, Ct);
        Assert.True(bot.Succeeded, bot.Error?.Message);
        var login = await h.Db.ScalarAsync<long>($"SELECT id FROM identity.login WHERE player_id = {bot.Value} AND revoked_at IS NULL");
        return (bot.Value, login);
    }

    private static async Task<LoginEnd> EndOfAsync(IdentityHarness h, long login) => (await h.Service.CheckLoginsAsync([login], Ct))[login];

    private static async Task<DateTimeOffset> TimeAsync(IdentityHarness h, string sql)
    {
        await using var command = h.Db.Admin.CreateCommand(sql);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        return reader.GetFieldValue<DateTimeOffset>(0);
    }
}
