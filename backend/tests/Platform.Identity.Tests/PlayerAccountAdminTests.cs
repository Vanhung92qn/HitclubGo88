using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The admin's writes to an account against real PostgreSQL, through the admin host's role and V541's functions (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md
/// §3; the owner, 2026-11-27, §9.0): a lock until a time or for good ends the logins and refuses the sign-in in the owner's words; an unlock
/// leaves the logins ended; a forced logout, a new password the server draws and a new name each end the logins as 8; a closing is for good;
/// the worker lifts a lock past its time; a lock racing a sign-in never leaves a live login on a locked player; nothing of a password reaches
/// the audit; player_admin is a member of nothing and the runtime role runs none of it.
/// </summary>
public sealed partial class PlayerAccountAdminTests(PostgresFixture fixture)
{
    private const string Reason = "Vi phạm quy định, khoá để kiểm tra.";
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.9");
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_lock_until_a_time_ends_the_logins_tells_its_time_and_an_unlock_leaves_them_ended()
    {
        await using var w = await World.CreateAsync(fixture);
        var player = await w.H.SignUpAsync("lockme001", "lockshow01", "secret123");
        var until = DateTimeOffset.UtcNow.AddDays(2);

        Assert.Equal(PlayerAccountOutcome.BadReason, (await w.Accounts.LockAsync(player.PlayerId, until, "   ", w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(PlayerAccountOutcome.BadUntil, (await w.Accounts.LockAsync(player.PlayerId, DateTimeOffset.UtcNow.AddMinutes(-1), Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(PlayerAccountOutcome.NotFound, (await w.Accounts.LockAsync(player.PlayerId + 1_000_000, until, Reason, w.Actor, Ip, Ct)).Outcome);

        var locked = await w.Accounts.LockAsync(player.PlayerId, until, Reason, w.Actor, Ip, Ct);
        Assert.Equal((PlayerAccountOutcome.Done, 1), (locked.Outcome, locked.EndedLogins));
        Assert.Equal(2, await w.H.CountAsync($"SELECT status::bigint FROM identity.player WHERE id = {player.PlayerId}"));
        Assert.Equal(8, await w.H.CountAsync($"SELECT revoke_reason::bigint FROM identity.login WHERE player_id = {player.PlayerId}"));
        // Told after COMMIT: the player locked, its login ended by an admin.
        Assert.Contains(new PlayerLocked(player.PlayerId), w.H.Bus.Published);
        Assert.Contains(w.H.Bus.Published, e => e is LoginsEnded { Reason: LoginEnd.AdminEnded } ended && ended.LoginIds.Count == 1);

        // The sign-in: refused, with the lock's time in Vietnam (the owner's words, §8).
        var refused = await w.H.Service.SignInAsync("lockme001", "secret123", IdentityHarness.Client, Ct);
        Assert.Equal(IdentityFailure.Locked, refused.Error?.Failure);
        Assert.Equal(IdentityMessages.LockedUntil(TruncateToMicroseconds(until), Calendar.TimeZone), refused.Error?.Message);
        Assert.Contains("Tài khoản của bạn đã bị khoá tới ", refused.Error?.Message, StringComparison.Ordinal);

        // A second lock replaces the first, its history kept; the history and what is in force read back.
        Assert.Equal(PlayerAccountOutcome.Done, (await w.Accounts.LockAsync(player.PlayerId, null, Reason, w.Actor, Ip, Ct)).Outcome);
        var rows = await w.Accounts.RestrictionsAsync(player.PlayerId, Ct);
        Assert.Equal(2, rows.Count);
        Assert.True(rows[0]!["inForce"]!.GetValue<bool>());
        Assert.False(rows[1]!["inForce"]!.GetValue<bool>());
        Assert.Equal(IdentityMessages.Locked, (await w.H.Service.SignInAsync("lockme001", "secret123", IdentityHarness.Client, Ct)).Error?.Message);

        // The unlock: active again, the old login still ended; a sign-in opens a new one.
        Assert.Equal(PlayerAccountOutcome.Done, (await w.Accounts.UnlockAsync(player.PlayerId, "Đã xác minh", w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(PlayerAccountOutcome.NotLocked, (await w.Accounts.UnlockAsync(player.PlayerId, "Lần nữa", w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(1, await w.H.CountAsync($"SELECT status::bigint FROM identity.player WHERE id = {player.PlayerId}"));
        var oldLogin = await w.H.Service.CheckLoginsAsync([await w.H.CountAsync($"SELECT min(id) FROM identity.login WHERE player_id = {player.PlayerId}")], Ct);
        Assert.Equal(LoginEnd.AdminEnded, oldLogin.Single().Value);
        Assert.True((await w.H.Service.SignInAsync("lockme001", "secret123", IdentityHarness.Client, Ct)).Succeeded);
        Assert.Equal(3, await w.H.CountAsync($"SELECT count(*) FROM audit.event WHERE target = 'player:{player.PlayerId}' AND action IN ('player.lock', 'player.unlock')"));
    }

    [Fact]
    public async Task A_forced_logout_a_new_password_and_a_new_name_each_end_the_logins_as_an_admins()
    {
        await using var w = await World.CreateAsync(fixture);
        var player = await w.H.SignUpAsync("account01", "accshow001", "secret123");
        var other = await w.H.SignUpAsync("account02", "accshow002", "secret123");

        var logout = await w.Accounts.EndLoginsAsync(player.PlayerId, Reason, w.Actor, Ip, Ct);
        Assert.Equal((PlayerAccountOutcome.Done, 1), (logout.Outcome, logout.EndedLogins));
        Assert.Equal(IdentityMessages.AdminEnded, IdentityMessages.WhyLoginEnded(LoginEnd.AdminEnded));
        Assert.Equal(1, await w.H.CountAsync($"SELECT status::bigint FROM identity.player WHERE id = {player.PlayerId}"));
        Assert.True((await w.H.Service.SignInAsync("account01", "secret123", IdentityHarness.Client, Ct)).Succeeded);

        // A new password: drawn by the rule, it signs in, the old one does not; the audit holds no password.
        var reset = await w.Accounts.ResetPasswordAsync(player.PlayerId, Reason, w.Actor, Ip, Ct);
        Assert.Equal((PlayerAccountOutcome.Done, 1), (reset.Outcome, reset.EndedLogins));
        Assert.Equal(PasswordProblem.None, IdentityRules.CheckPassword(reset.Password));
        Assert.Equal(PlayerAccountAdmin.PasswordLength, reset.Password!.Length);
        Assert.Equal(IdentityFailure.WrongCredentials, (await w.H.Service.SignInAsync("account01", "secret123", IdentityHarness.Client, Ct)).Error?.Failure);
        Assert.True((await w.H.Service.SignInAsync("account01", reset.Password, IdentityHarness.Client, Ct)).Succeeded);
        Assert.Equal(0, await w.H.CountAsync($"SELECT count(*) FROM audit.event WHERE detail::text LIKE '%{reset.Password}%'"));
        Assert.Equal(1, await w.H.CountAsync($"SELECT count(*) FROM audit.event WHERE target = 'player:{player.PlayerId}' AND action = 'player.password.reset'"));

        // A new name: the rules hold; the other's name is taken; the username is not a name.
        Assert.Equal(PlayerAccountOutcome.BadName, (await w.Accounts.RenameAsync(player.PlayerId, "ab", Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(PlayerAccountOutcome.NameTaken, (await w.Accounts.RenameAsync(player.PlayerId, "accshow002", Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(PlayerAccountOutcome.BadName, (await w.Accounts.RenameAsync(player.PlayerId, "account01", Reason, w.Actor, Ip, Ct)).Outcome);
        var renamed = await w.Accounts.RenameAsync(player.PlayerId, " NewName01 ", Reason, w.Actor, Ip, Ct);
        Assert.Equal((PlayerAccountOutcome.Done, 1), (renamed.Outcome, renamed.EndedLogins));
        Assert.Equal("newname01", await w.H.Db.ScalarAsync<string>($"SELECT display_name FROM identity.player WHERE id = {player.PlayerId}"));
        Assert.Equal("accshow002", await w.H.Db.ScalarAsync<string>($"SELECT display_name FROM identity.player WHERE id = {other.PlayerId}"));
        Assert.Equal(0, await w.H.CountAsync($"SELECT count(*) FROM identity.login WHERE player_id = {player.PlayerId} AND revoked_at IS NULL"));
    }

    [Fact]
    public async Task A_closing_is_for_good_and_the_worker_lifts_only_a_lock_past_its_time()
    {
        await using var w = await World.CreateAsync(fixture);
        var closed = await w.H.SignUpAsync("closeme01", "closeshow1", "secret123");
        var timed = await w.H.SignUpAsync("timedlk01", "timedshow1", "secret123");

        Assert.Equal(PlayerAccountOutcome.Done, (await w.Accounts.CloseAsync(closed.PlayerId, Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(3, await w.H.CountAsync($"SELECT status::bigint FROM identity.player WHERE id = {closed.PlayerId}"));
        Assert.Equal(PlayerAccountOutcome.Closed, (await w.Accounts.CloseAsync(closed.PlayerId, Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(PlayerAccountOutcome.Closed, (await w.Accounts.LockAsync(closed.PlayerId, null, Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(PlayerAccountOutcome.Closed, (await w.Accounts.UnlockAsync(closed.PlayerId, Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(IdentityMessages.Locked, (await w.H.Service.SignInAsync("closeme01", "secret123", IdentityHarness.Client, Ct)).Error?.Message);
        Assert.Contains(new PlayerLocked(closed.PlayerId), w.H.Bus.Published);

        // A lock whose time came (moved back as the owner: the CHECK wants a time ahead of its writing): the worker lifts it, once.
        Assert.Equal(PlayerAccountOutcome.Done, (await w.Accounts.LockAsync(timed.PlayerId, DateTimeOffset.UtcNow.AddHours(1), Reason, w.Actor, Ip, Ct)).Outcome);
        var expiry = new PlayerLockExpiry(w.H.Db.App, NullLogger<PlayerLockExpiry>.Instance, TimeProvider.System);
        Assert.Equal(0, await expiry.PassAsync(Ct));
        await w.OwnerAsync($"UPDATE identity.player_restriction SET set_at = set_at - interval '2 hours', until = now() - interval '1 second' WHERE player_id = {timed.PlayerId}");
        Assert.Equal(1, await expiry.PassAsync(Ct));
        Assert.Equal(0, await expiry.PassAsync(Ct));
        Assert.Equal(1, await w.H.CountAsync($"SELECT status::bigint FROM identity.player WHERE id = {timed.PlayerId}"));
        Assert.Equal(3, await w.H.CountAsync($"SELECT status::bigint FROM identity.player WHERE id = {closed.PlayerId}"));
        Assert.Equal(1, await w.H.CountAsync($"SELECT count(*) FROM identity.player_restriction WHERE player_id = {timed.PlayerId} AND lifted_at IS NOT NULL AND lifted_by IS NULL"));
    }

    /// <summary>
    /// Review B1 round 1: a lock whose time passed while it waited for the player's row broke ck_player_restriction_until, and the page read it
    /// as a bad display name. Now by the constraint's name: a time not ahead, nothing written.
    /// </summary>
    [Fact]
    public async Task A_lock_whose_time_passed_while_it_waited_is_told_so_and_writes_nothing()
    {
        await using var w = await World.CreateAsync(fixture);
        var player = await w.H.SignUpAsync("waitlk001", "waitshow01", "secret123");
        await using var holder = await w.H.Db.Admin.OpenConnectionAsync(Ct);
        await using var hold = await holder.BeginTransactionAsync(Ct);
        await using (var take = new NpgsqlCommand($"SELECT 1 FROM identity.player WHERE id = {player.PlayerId} FOR UPDATE", holder, hold))
        {
            await take.ExecuteNonQueryAsync(Ct);
        }

        // The time from the database's own clock, which judges it (review B1 round 2: the test machine's and a container's may differ by
        // seconds), and two seconds ahead: the function's first check passes even on a cold connection.
        var until = new DateTimeOffset(await w.H.Db.ScalarAsync<DateTime>("SELECT clock_timestamp() + interval '2 seconds'"), TimeSpan.Zero);
        var lockIt = Task.Run(() => w.Accounts.LockAsync(player.PlayerId, until, Reason, w.Actor, Ip, Ct), Ct);
        // Until the lock waits on the row (as Platform.Ledger.Tests' LockWaits: internal there).
        for (var waited = 0; await w.H.CountAsync("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'") == 0; waited += 20)
        {
            Assert.True(waited < 10_000, "the lock never waited on the player's row");
            await Task.Delay(TimeSpan.FromMilliseconds(20), Ct);
        }

        Assert.False(lockIt.IsCompleted, "the lock did not wait");
        for (var waited = 0; await w.H.Db.ScalarAsync<bool>($"SELECT clock_timestamp() <= '{until:O}'::timestamptz"); waited += 50)
        {
            Assert.True(waited < 10_000, "the database's clock never passed the lock's time");
            await Task.Delay(TimeSpan.FromMilliseconds(50), Ct);
        }

        await hold.CommitAsync(Ct);

        Assert.Equal(PlayerAccountOutcome.BadUntil, (await lockIt).Outcome);
        Assert.Equal(1, await w.H.CountAsync($"SELECT status::bigint FROM identity.player WHERE id = {player.PlayerId}"));
        Assert.Equal(0, await w.H.CountAsync($"SELECT count(*) FROM identity.player_restriction WHERE player_id = {player.PlayerId}"));
    }

    [Fact]
    public async Task A_lock_racing_a_sign_in_never_leaves_a_live_login_on_a_locked_player()
    {
        await using var w = await World.CreateAsync(fixture);
        for (var round = 0; round < 12; round++)
        {
            var name = $"race{round:D5}";
            var player = await w.H.SignUpAsync(name, $"raceshow{round:D2}", "secret123");
            var signIn = Task.Run(() => w.H.Service.SignInAsync(name, "secret123", IdentityHarness.Client, Ct), Ct);
            var lockIt = Task.Run(() => w.Accounts.LockAsync(player.PlayerId, null, Reason, w.Actor, Ip, Ct), Ct);
            await Task.WhenAll(signIn, lockIt);
            var signedIn = await signIn;
            var lockedIt = await lockIt;

            Assert.Equal(PlayerAccountOutcome.Done, lockedIt.Outcome);
            // Whichever went first, no login of the locked player is left unrevoked.
            Assert.Equal(0, await w.H.CountAsync($"SELECT count(*) FROM identity.login WHERE player_id = {player.PlayerId} AND revoked_at IS NULL"));
            if (signedIn.Succeeded)
            {
                var live = await w.H.Service.CheckLoginsAsync([await w.H.CountAsync($"SELECT max(id) FROM identity.login WHERE player_id = {player.PlayerId}")], Ct);
                Assert.Equal(LoginEnd.Locked, live.Single().Value);
            }
            else
            {
                Assert.Equal(IdentityFailure.Locked, signedIn.Error?.Failure);
            }
        }
    }

    [Fact]
    public async Task Player_admin_is_a_member_of_nothing_and_only_the_admin_host_runs_its_writes()
    {
        await using var w = await World.CreateAsync(fixture);
        Assert.Equal(0, await w.H.CountAsync(
            "SELECT count(*) FROM pg_auth_members AS m WHERE m.member = 'player_admin'::regrole OR m.roleid = 'player_admin'::regrole"));
        Assert.Equal("player_admin", await w.H.Db.ScalarAsync<string>(
            "SELECT string_agg(DISTINCT pg_get_userbyid(p.proowner), ',') FROM pg_proc AS p WHERE p.proname IN ('admin_lock_player', 'admin_unlock_player', 'admin_end_logins', 'admin_set_password', 'admin_rename_player', 'admin_close_player', 'lift_expired_locks')"));

        foreach (var call in new[]
                 {
                     "identity.admin_lock_player(1, NULL, 'x', 1)", "identity.admin_unlock_player(1, 'x', 1)", "identity.admin_end_logins(1)",
                     "identity.admin_set_password(1, repeat('h', 20))", "identity.admin_rename_player(1, 'abcdefgh')", "identity.admin_close_player(1, 'x', 1)",
                 })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(async () =>
            {
                await using var command = w.H.Db.App.CreateCommand("SELECT * FROM " + call);
                await command.ExecuteNonQueryAsync(Ct);
            });
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        }

        // The admin host's role writes no status, password nor name by itself.
        var direct = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var command = w.Backoffice.CreateCommand("UPDATE identity.player SET status = 2 WHERE id = 1");
            await command.ExecuteNonQueryAsync(Ct);
        });
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, direct.SqlState);
    }

    [Fact]
    public void The_words_a_player_reads_are_the_owners()
    {
        // §8, as the owner approved them (2026-11-27).
        Assert.Equal("Tài khoản của bạn đã bị khoá. Vui lòng liên hệ CSKH.", IdentityMessages.Locked);
        Assert.Equal("Tài khoản đã bị khoá.", IdentityMessages.AccountLocked);
        Assert.Equal("Phiên đăng nhập đã kết thúc. Vui lòng đăng nhập lại.", IdentityMessages.AdminEnded);
        // 18:30 on 28/11 in Vietnam is 11:30 UTC.
        Assert.Equal(
            "Tài khoản của bạn đã bị khoá tới 18:30 ngày 28/11. Vui lòng liên hệ CSKH.",
            IdentityMessages.LockedUntil(new DateTimeOffset(2026, 11, 28, 11, 30, 0, TimeSpan.Zero), Calendar.TimeZone));
    }

    private static DateTimeOffset TruncateToMicroseconds(DateTimeOffset value) => new(value.Ticks - (value.Ticks % 10), value.Offset);

    private sealed class World : IAsyncDisposable
    {
        private World(IdentityHarness h, long actor)
        {
            H = h;
            Actor = actor;
            Backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(h.Db.AppConnectionString));
            Accounts = new PlayerAccountAdmin(Backoffice, new PasswordHashing(), h.Bus, NullLogger<PlayerAccountAdmin>.Instance);
        }

        public IdentityHarness H { get; }

        public long Actor { get; }

        public NpgsqlDataSource Backoffice { get; }

        public PlayerAccountAdmin Accounts { get; }

        public static async Task<World> CreateAsync(PostgresFixture fixture)
        {
            var h = await IdentityHarness.CreateAsync(fixture);
            await using var insert = h.Db.Admin.CreateCommand(
                """
                INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
                VALUES ('accountadmin', 'accountadmin', 'AQAAAAIAAYagAAAAEPlaceholderHashForGameTestsOnly==', decode(repeat('00', 40), 'hex'), 1)
                RETURNING id
                """);
            return new World(h, (long)(await insert.ExecuteScalarAsync(Ct))!);
        }

        public async Task OwnerAsync(string sql)
        {
            await using var command = H.Db.Admin.CreateCommand(sql);
            await command.ExecuteNonQueryAsync(Ct);
        }

        public async ValueTask DisposeAsync()
        {
            await Backoffice.DisposeAsync();
            await H.DisposeAsync();
        }
    }
}
