using Npgsql;
using Platform.Core.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// One live login per player (docs/THIET-KE-P4.md §4.5.1, owner decision D1): a password sign-in ends the player's other
/// login (reason 3, replaced) in the same transaction; a page load does not; two sign-ins at once leave exactly one; the
/// database refuses a second live login whatever the code does; and V005 left one live login per player behind it.
/// </summary>
public sealed class OneLiveLoginTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_password_sign_in_replaces_the_players_other_login_and_nobody_elses()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var first = (await h.SignUpAsync("single001", "singleshow1")).Tokens;
        var neighbour = (await h.SignUpAsync("single002", "singleshow2")).Tokens;

        var second = await h.Service.SignInAsync("single001", "secret123", IdentityHarness.Client, Ct);

        Assert.True(second.Succeeded, second.Error?.Message);
        Assert.Equal(LoginEnd.Replaced, await h.Service.WhyLoginEndedAsync(first.Signature, Ct));
        Assert.Null(await h.Service.AuthenticateSocketAsync(first.Signature, Ct));
        Assert.Null(await h.Service.AuthenticateAccessTokenAsync(first.AccessToken, Ct));
        Assert.Equal(IdentityFailure.SessionEnded, (await h.Service.ResumeAsync(first.RefreshToken, Ct)).Error?.Failure);
        Assert.NotNull(await h.Service.AuthenticateSocketAsync(second.Value!.Tokens.Signature, Ct));
        Assert.NotNull(await h.Service.AuthenticateSocketAsync(neighbour.Signature, Ct));
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM identity.login WHERE player_id = {second.Value.PlayerId} AND revoked_at IS NULL"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM identity.login WHERE revoke_reason = 3"));
    }

    [Fact]
    public async Task A_sign_in_after_the_old_login_ran_out_of_time_succeeds_and_revokes_it_too()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var signedUp = await h.SignUpAsync("single006", "singleshow6");
        // Past its 30 days, never revoked: the unique index still counts it.
        h.Clock.Advance(LoginPolicy.LoginLifetime + TimeSpan.FromDays(1));

        var back = await h.Service.SignInAsync("single006", "secret123", IdentityHarness.Client, Ct);

        Assert.True(back.Succeeded, back.Error?.Message);
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM identity.login WHERE player_id = {signedUp.PlayerId} AND revoke_reason = 3"));
        Assert.NotNull(await h.Service.AuthenticateSocketAsync(back.Value!.Tokens.Signature, Ct));
    }

    [Fact]
    public async Task A_page_load_or_tab_return_creates_no_login_and_replaces_nobody()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var signedUp = await h.SignUpAsync("single003", "singleshow3");

        // loginToken, as every tab of the browser sends it: the same login, fresh credentials.
        var resumed = await h.Service.ResumeAsync(signedUp.Tokens.RefreshToken, Ct);

        Assert.True(resumed.Succeeded, resumed.Error?.Message);
        Assert.NotNull(await h.Service.AuthenticateSocketAsync(signedUp.Tokens.Signature, Ct));
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM identity.login WHERE player_id = {signedUp.PlayerId}"));
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM identity.login WHERE revoked_at IS NOT NULL"));
    }

    [Fact]
    public async Task Sign_ins_of_one_player_at_once_all_succeed_and_leave_exactly_one_live_login()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var signedUp = await h.SignUpAsync("single004", "singleshow4");

        var signIns = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() => h.Service.SignInAsync("single004", "secret123", IdentityHarness.Client, Ct), Ct)));

        // Run one after the other on the locked player row: none meets the unique index, each replaces the one before.
        Assert.All(signIns, s => Assert.True(s.Succeeded, s.Error?.Message));
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM identity.login WHERE player_id = {signedUp.PlayerId} AND revoked_at IS NULL"));
        Assert.Equal(8, await h.CountAsync($"SELECT count(*) FROM identity.login WHERE player_id = {signedUp.PlayerId} AND revoke_reason = 3"));
        var live = 0;
        foreach (var signIn in signIns)
        {
            live += await h.Service.AuthenticateSocketAsync(signIn.Value!.Tokens.Signature, Ct) is null ? 0 : 1;
        }

        Assert.Equal(1, live);
    }

    [Fact]
    public async Task The_database_refuses_a_second_live_login_of_a_player()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var signedUp = await h.SignUpAsync("single005", "singleshow5");

        await using var insert = h.Db.Admin.CreateCommand(
            $"""
            INSERT INTO identity.login (player_id, handle, created_at, last_used_at, expires_at)
            VALUES ({signedUp.PlayerId}, 'ws_AAAAAAAAAAAAAAAAAAAAAB', now(), now(), now() + interval '1 day')
            """);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync(Ct));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, refused.SqlState);
        Assert.Equal("uq_login_one_live", refused.ConstraintName);
    }

    [Fact]
    public async Task The_migration_keeps_each_players_newest_live_login_and_revokes_the_others_as_replaced()
    {
        long older = 0, signedOut = 0, newest = 0, alone = 0;
        await fixture.MigrateThroughAsync(
            "20261005180000_ReferralDepthLimit",
            async owner =>
            {
                // Before V005: one player with two live logins and a signed-out one, another with one live login.
                await ExecuteAsync(owner,
                    """
                    INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
                    VALUES (1, 1, 'twolive001', 'twoliveshow1', 'AQAAAAIAAYagAAAAEPlaceholderHashForMigrationTests==', 'twxyzab2', '1'),
                           (2, 1, 'onelive002', 'oneliveshow2', 'AQAAAAIAAYagAAAAEPlaceholderHashForMigrationTests==', 'nexyzab3', '2')
                    """);
                older = await LoginAsync(owner, 1, "ws_AAAAAAAAAAAAAAAAAAAAA1", revoked: false);
                signedOut = await LoginAsync(owner, 1, "ws_AAAAAAAAAAAAAAAAAAAAA2", revoked: true);
                newest = await LoginAsync(owner, 1, "ws_AAAAAAAAAAAAAAAAAAAAA3", revoked: false);
                alone = await LoginAsync(owner, 2, "ws_AAAAAAAAAAAAAAAAAAAAA4", revoked: false);
            },
            async owner =>
            {
                Assert.Equal((short)3, await ReasonAsync(owner, older));
                Assert.Equal((short)1, await ReasonAsync(owner, signedOut));
                Assert.Null(await ReasonAsync(owner, newest));
                Assert.Null(await ReasonAsync(owner, alone));
            });
    }

    private static async Task ExecuteAsync(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<long> LoginAsync(NpgsqlDataSource owner, long playerId, string handle, bool revoked)
    {
        await using var command = owner.CreateCommand(
            $"""
            INSERT INTO identity.login (player_id, handle, created_at, last_used_at, expires_at, revoked_at, revoke_reason)
            VALUES ({playerId}, '{handle}', now(), now(), now() + interval '30 days',
                    {(revoked ? "now()" : "NULL")}, {(revoked ? "1" : "NULL")})
            RETURNING id
            """);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<short?> ReasonAsync(NpgsqlDataSource owner, long loginId)
    {
        await using var command = owner.CreateCommand($"SELECT revoke_reason FROM identity.login WHERE id = {loginId}");
        return await command.ExecuteScalarAsync(Ct) is short reason ? reason : null;
    }
}
