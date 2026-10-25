using Platform.Core.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// A socket logged in is use (docs/THIET-KE-P4.md §4.5.2): the sweep records it, at most hourly, and only while the login
/// lives — a login already ended (idle, revoked, locked) never comes back to life by it.
/// </summary>
public sealed class LoginUseTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Use_is_recorded_at_most_hourly_and_keeps_a_player_at_a_table_from_going_idle()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var tokens = (await h.SignUpAsync("useful001", "usefulshow1")).Tokens;
        var login = await LoginIdAsync(h, tokens);

        // Within the hour of the sign-in: nothing to record.
        Assert.Equal(0, await h.Service.TouchLoginsAsync([login], Ct));

        // A sweep every 30 s for 8 days, as a socket sitting at a table: recorded once an hour, never idle.
        for (var hour = 0; hour < 8 * 24; hour++)
        {
            h.Clock.Advance(LoginPolicy.UseRecordedEvery + TimeSpan.FromSeconds(1));
            Assert.Equal(1, await h.Service.TouchLoginsAsync([login], Ct));
            Assert.Equal(0, await h.Service.TouchLoginsAsync([login], Ct));
        }

        Assert.Equal(LoginEnd.None, (await h.Service.CheckLoginsAsync([login], Ct))[login]);
    }

    [Fact]
    public async Task Recording_use_never_brings_back_an_idle_a_revoked_or_a_locked_login()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var idle = await LoginIdAsync(h, (await h.SignUpAsync("useful002", "usefulshow2")).Tokens);
        var signedOut = (await h.SignUpAsync("useful003", "usefulshow3")).Tokens;
        await h.Service.SignOutAsync(signedOut.RefreshToken, null, Ct);
        var revoked = await LoginIdAsync(h, signedOut);
        var lockedTokens = (await h.SignUpAsync("useful004", "usefulshow4")).Tokens;
        var locked = await LoginIdAsync(h, lockedTokens);
        await using (var lockIt = h.Db.Admin.CreateCommand($"UPDATE identity.player SET status = 2 WHERE id = (SELECT player_id FROM identity.login WHERE id = {locked})"))
        {
            await lockIt.ExecuteNonQueryAsync(Ct);
        }

        h.Clock.Advance(LoginPolicy.IdleLimit + TimeSpan.FromSeconds(1));

        Assert.Equal(0, await h.Service.TouchLoginsAsync([idle, revoked, locked], Ct));
        var states = await h.Service.CheckLoginsAsync([idle, revoked, locked], Ct);
        Assert.Equal(LoginEnd.Idle, states[idle]);
        Assert.Equal(LoginEnd.SignedOut, states[revoked]);
        Assert.Equal(LoginEnd.Locked, states[locked]);
    }

    private static Task<long> LoginIdAsync(IdentityHarness h, LoginTokens tokens) =>
        h.CountAsync($"SELECT id FROM identity.login WHERE handle = '{tokens.WsToken}'");
}
