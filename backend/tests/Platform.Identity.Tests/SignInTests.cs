using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Identity;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>Password sign-in: one answer for every wrong guess, a throttle per account, and a lock told only to its owner.</summary>
public sealed class SignInTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_right_password_opens_a_new_login_with_new_credentials()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var signedUp = await h.SignUpAsync("signin001", "signinshow1", "secret123");

        var result = await h.Service.SignInAsync("SIGNIN001", "secret123", IdentityHarness.Client, Ct);

        Assert.True(result.Succeeded, result.Error?.Message);
        var signedIn = result.Value!;
        Assert.Equal(signedUp.PlayerId, signedIn.PlayerId);
        Assert.Equal("signin001", signedIn.Username);
        Assert.Equal("signinshow1", signedIn.DisplayName);
        Assert.NotEqual(signedUp.Tokens.AccessToken, signedIn.Tokens.AccessToken);
        Assert.NotEqual(signedUp.Tokens.WsToken, signedIn.Tokens.WsToken);
        Assert.Equal(2, await h.CountAsync($"SELECT count(*) FROM identity.login WHERE player_id = {signedIn.PlayerId}"));
        Assert.NotNull(await h.Service.AuthenticateAccessTokenAsync(signedIn.Tokens.AccessToken, Ct));
    }

    [Fact]
    public async Task A_wrong_password_an_unknown_name_and_a_malformed_name_get_the_same_answer()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        await h.SignUpAsync("signin002", "signinshow2", "secret123");

        var wrongPassword = await h.Service.SignInAsync("signin002", "secret124", IdentityHarness.Client, Ct);
        var unknownName = await h.Service.SignInAsync("nobody0001", "secret123", IdentityHarness.Client, Ct);
        var malformedName = await h.Service.SignInAsync("x", "secret123", IdentityHarness.Client, Ct);

        Assert.All(new[] { wrongPassword, unknownName, malformedName }, r =>
        {
            Assert.Equal(IdentityFailure.WrongCredentials, r.Error?.Failure);
            Assert.Equal(IdentityMessages.WrongCredentials, r.Error?.Message);
        });
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM identity.login"));
    }

    [Fact]
    public async Task Ten_wrong_passwords_refuse_the_name_for_fifteen_minutes_even_with_the_right_one()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        await h.SignUpAsync("signin003", "signinshow3", "secret123");
        for (var i = 0; i < LoginPolicy.FailedSignInsAllowed; i++)
        {
            await h.Service.SignInAsync("signin003", "wrong" + i + "x", IdentityHarness.Client, Ct);
        }

        var blocked = await h.Service.SignInAsync("signin003", "secret123", IdentityHarness.Client, Ct);
        h.Clock.Advance(LoginPolicy.ThrottleWindow);
        var afterWindow = await h.Service.SignInAsync("signin003", "secret123", IdentityHarness.Client, Ct);

        Assert.Equal(IdentityFailure.Throttled, blocked.Error?.Failure);
        Assert.True(afterWindow.Succeeded, afterWindow.Error?.Message);
    }

    [Fact]
    public async Task Guesses_sent_together_are_counted_together_so_none_past_the_tenth_is_verified()
    {
        // Review P4.6 round 4 (B4-1): the throttle was asked before the database and the hash, and told only after them —
        // 120 guesses sent at once were all verified, 119 wrong and the right one last signing in.
        await using var h = await IdentityHarness.CreateAsync(fixture);
        await h.SignUpAsync("signin005", "signinshow5", "secret123");

        var guesses = await Task.WhenAll(Enumerable.Range(0, 30).Select(i =>
            Task.Run(() => h.Service.SignInAsync("signin005", "wrong" + i + "x", IdentityHarness.Client, Ct))));
        var right = await h.Service.SignInAsync("signin005", "secret123", IdentityHarness.Client, Ct);

        Assert.Equal(LoginPolicy.FailedSignInsAllowed, guesses.Count(r => r.Error?.Failure == IdentityFailure.WrongCredentials));
        Assert.Equal(30 - LoginPolicy.FailedSignInsAllowed, guesses.Count(r => r.Error?.Failure == IdentityFailure.Throttled));
        Assert.Equal(IdentityFailure.Throttled, right.Error?.Failure);
    }

    [Fact]
    public async Task A_name_no_account_has_is_never_refused_as_throttled_there_is_nothing_to_guess()
    {
        // Only accounts are counted: names without one would fill the throttle's store as fast as anyone can type them, and
        // whether a name is taken is public anyway (the sign-up form asks it).
        await using var h = await IdentityHarness.CreateAsync(fixture);

        for (var i = 0; i <= LoginPolicy.FailedSignInsAllowed; i++)
        {
            var result = await h.Service.SignInAsync("nobody0002", "wrong" + i + "x", IdentityHarness.Client, Ct);
            Assert.Equal(IdentityFailure.WrongCredentials, result.Error?.Failure);
        }
    }

    [Fact]
    public async Task A_locked_account_is_told_only_to_whoever_knows_its_password()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var player = await h.SignUpAsync("signin004", "signinshow4", "secret123");
        await using (var lockIt = h.Db.Admin.CreateCommand($"UPDATE identity.player SET status = 2 WHERE id = {player.PlayerId}"))
        {
            await lockIt.ExecuteNonQueryAsync(Ct);
        }

        var wrong = await h.Service.SignInAsync("signin004", "secret124", IdentityHarness.Client, Ct);
        var right = await h.Service.SignInAsync("signin004", "secret123", IdentityHarness.Client, Ct);

        Assert.Equal(IdentityFailure.WrongCredentials, wrong.Error?.Failure);
        Assert.Equal(IdentityFailure.Locked, right.Error?.Failure);
        // Its existing credentials die with the lock too.
        Assert.Null(await h.Service.AuthenticateAccessTokenAsync(player.Tokens.AccessToken, Ct));
        Assert.Null(await h.Service.AuthenticateSocketAsync(player.Tokens.Signature, Ct));
        Assert.Equal(IdentityFailure.Locked, (await h.Service.ResumeAsync(player.Tokens.RefreshToken, Ct)).Error?.Failure);
    }

    [Fact]
    public async Task A_status_this_build_does_not_know_is_locked_at_sign_in_as_in_every_predicate()
    {
        // Review P4.6 round 7 (B7-1): the sign-in read only 2 as locked. A blocking status a newer release adds (or an
        // operator sets) opened a new login — revoking the player's others — that every predicate then read as locked.
        // The CHECK of today's schema refuses it: dropped here, as a later migration would widen it.
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var player = await h.SignUpAsync("signin005", "signinshow5", "secret123");
        foreach (var sql in new[]
                 {
                     "ALTER TABLE identity.player DROP CONSTRAINT ck_player_status",
                     $"UPDATE identity.player SET status = 4 WHERE id = {player.PlayerId}",
                 })
        {
            await using var command = h.Db.Admin.CreateCommand(sql);
            await command.ExecuteNonQueryAsync(Ct);
        }

        var right = await h.Service.SignInAsync("signin005", "secret123", IdentityHarness.Client, Ct);

        Assert.Equal(IdentityFailure.Locked, right.Error?.Failure);
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM identity.login WHERE player_id = {player.PlayerId}"));
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM identity.login WHERE player_id = {player.PlayerId} AND revoked_at IS NULL"));
        Assert.Equal(IdentityFailure.Locked, (await h.Service.ResumeAsync(player.Tokens.RefreshToken, Ct)).Error?.Failure);
    }

    [Fact]
    public async Task A_lock_that_commits_while_the_password_is_checked_still_refuses_the_sign_in()
    {
        // Review P4.6 round 8 (B8-1): the status was judged as read before the password's hash. A lock that committed in
        // between opened a login every predicate read as locked, and revoked the player's other logins. Here the lock waits
        // on the player's row while the sign-in comes to it: the sign-in reads the player (no lock), checks the password, and
        // waits for the row; the lock commits; the sign-in must see it.
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var player = await h.SignUpAsync("signin006", "signinshow6", "secret123");
        await using var admin = await h.Db.Admin.OpenConnectionAsync(Ct);
        await using var locking = await admin.BeginTransactionAsync(Ct);
        var holder = await PidAsync(admin, locking);
        await ExecuteAsync(admin, locking, $"SELECT id FROM identity.player WHERE id = {player.PlayerId} FOR UPDATE");

        var signingIn = h.Service.SignInAsync("signin006", "secret123", IdentityHarness.Client, Ct);
        await WaitUntilBlockedByAsync(h, holder, signingIn);
        await ExecuteAsync(admin, locking, $"UPDATE identity.player SET status = 2 WHERE id = {player.PlayerId}");
        await locking.CommitAsync(Ct);

        Assert.Equal(IdentityFailure.Locked, (await signingIn).Error?.Failure);
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM identity.login WHERE player_id = {player.PlayerId}"));
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM identity.login WHERE player_id = {player.PlayerId} AND revoked_at IS NULL"));
    }

    [Fact]
    public async Task A_rehash_never_writes_over_a_password_changed_since_it_was_verified()
    {
        // Review P4.6 round 9 (B9-2): the rehash wrote whatever was there — a reset that committed between the sign-in's read
        // and its rehash was undone, the old password working again. Here the reset holds the player's row while the sign-in
        // comes to rehash a hash of weaker parameters, then commits.
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var player = await h.SignUpAsync("signin007", "signinshow7", "secret123");
        var weaker = WeakerHash("secret123");
        var reset = new PasswordHashing().Hash("newsecret9");
        await SetHashAsync(h, player.PlayerId, weaker);

        await using var admin = await h.Db.Admin.OpenConnectionAsync(Ct);
        await using var resetting = await admin.BeginTransactionAsync(Ct);
        var holder = await PidAsync(admin, resetting);
        await ExecuteAsync(admin, resetting, $"SELECT id FROM identity.player WHERE id = {player.PlayerId} FOR UPDATE");

        var signingIn = h.Service.SignInAsync("signin007", "secret123", IdentityHarness.Client, Ct);
        await WaitUntilBlockedByAsync(h, holder, signingIn);
        await ExecuteAsync(admin, resetting, $"UPDATE identity.player SET password_hash = '{reset}' WHERE id = {player.PlayerId}");
        await resetting.CommitAsync(Ct);

        // The in-flight sign-in had checked the old password: no login opens on it (review P4.6 round 10, B10-1).
        Assert.Equal(IdentityFailure.WrongCredentials, (await signingIn).Error?.Failure);
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM identity.login WHERE player_id = {player.PlayerId}"));
        // The reset stands: the new password signs in, the old one no longer does.
        Assert.True((await h.Service.SignInAsync("signin007", "newsecret9", IdentityHarness.Client, Ct)).Succeeded);
        Assert.Equal(IdentityFailure.WrongCredentials, (await h.Service.SignInAsync("signin007", "secret123", IdentityHarness.Client, Ct)).Error?.Failure);
    }

    [Fact]
    public async Task A_sign_in_whose_password_was_reset_meanwhile_opens_no_login()
    {
        // Review P4.6 round 10 (B10-1): the password was judged before the hash, the login opened after — a reset that
        // committed in between (with the revocation of the player's logins, as an incident response does) still let the old
        // password open a live login for 30 days. Judged again under the player's row lock.
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var player = await h.SignUpAsync("signin008", "signinshow8", "secret123");
        var reset = new PasswordHashing().Hash("newsecret9");
        await using var admin = await h.Db.Admin.OpenConnectionAsync(Ct);
        await using var resetting = await admin.BeginTransactionAsync(Ct);
        var holder = await PidAsync(admin, resetting);
        await ExecuteAsync(admin, resetting, $"SELECT id FROM identity.player WHERE id = {player.PlayerId} FOR UPDATE");

        var signingIn = h.Service.SignInAsync("signin008", "secret123", IdentityHarness.Client, Ct);
        await WaitUntilBlockedByAsync(h, holder, signingIn);
        await ExecuteAsync(admin, resetting, $"UPDATE identity.player SET password_hash = '{reset}' WHERE id = {player.PlayerId}");
        await ExecuteAsync(admin, resetting,
            $"UPDATE identity.login SET revoked_at = now(), revoke_reason = 1 WHERE player_id = {player.PlayerId} AND revoked_at IS NULL");
        await resetting.CommitAsync(Ct);

        Assert.Equal(IdentityFailure.WrongCredentials, (await signingIn).Error?.Failure);
        Assert.Equal(0, await h.CountAsync($"SELECT count(*) FROM identity.login WHERE player_id = {player.PlayerId} AND revoked_at IS NULL"));
    }

    [Fact]
    public async Task A_sign_in_whose_password_was_reset_meanwhile_is_not_told_the_account_is_locked()
    {
        // The hash is judged before the status under the lock: whoever no longer holds the current password is not told the
        // account is locked (review P4.6 round 10).
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var player = await h.SignUpAsync("signin009", "signinshow9", "secret123");
        var reset = new PasswordHashing().Hash("newsecret9");
        await using var admin = await h.Db.Admin.OpenConnectionAsync(Ct);
        await using var resetting = await admin.BeginTransactionAsync(Ct);
        var holder = await PidAsync(admin, resetting);
        await ExecuteAsync(admin, resetting, $"SELECT id FROM identity.player WHERE id = {player.PlayerId} FOR UPDATE");

        var signingIn = h.Service.SignInAsync("signin009", "secret123", IdentityHarness.Client, Ct);
        await WaitUntilBlockedByAsync(h, holder, signingIn);
        await ExecuteAsync(admin, resetting, $"UPDATE identity.player SET password_hash = '{reset}', status = 2 WHERE id = {player.PlayerId}");
        await resetting.CommitAsync(Ct);

        Assert.Equal(IdentityFailure.WrongCredentials, (await signingIn).Error?.Failure);
    }

    [Fact]
    public async Task A_rehash_of_the_same_password_meanwhile_does_not_turn_the_sign_in_away()
    {
        // Another sign-in of the same password renewed the hash while this one ran: the hash changed, the password did not.
        // Read and checked again once — a flat "wrong password" turned away a right one (review P4.6 round 10).
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var player = await h.SignUpAsync("signin010", "signinshow10", "secret123");
        await SetHashAsync(h, player.PlayerId, WeakerHash("secret123"));
        var renewed = new PasswordHashing().Hash("secret123");
        await using var admin = await h.Db.Admin.OpenConnectionAsync(Ct);
        await using var renewing = await admin.BeginTransactionAsync(Ct);
        var holder = await PidAsync(admin, renewing);
        await ExecuteAsync(admin, renewing, $"SELECT id FROM identity.player WHERE id = {player.PlayerId} FOR UPDATE");

        var signingIn = h.Service.SignInAsync("signin010", "secret123", IdentityHarness.Client, Ct);
        await WaitUntilBlockedByAsync(h, holder, signingIn);
        await ExecuteAsync(admin, renewing, $"UPDATE identity.player SET password_hash = '{renewed}' WHERE id = {player.PlayerId}");
        await renewing.CommitAsync(Ct);

        Assert.True((await signingIn).Succeeded);
        Assert.Equal(renewed, await h.Db.ScalarAsync<string>($"SELECT password_hash FROM identity.player WHERE id = {player.PlayerId}"));
    }

    [Fact]
    public async Task A_hash_of_older_parameters_is_renewed_at_sign_in()
    {
        // Review P4.6 round 10 (B10-2): no test proved the rehash still wrote — a swapped argument or condition left every
        // old hash on its old parameters for good, each sign-in paying two hashes.
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var player = await h.SignUpAsync("signin011", "signinshow11", "secret123");
        var weaker = WeakerHash("secret123");
        await SetHashAsync(h, player.PlayerId, weaker);

        Assert.True((await h.Service.SignInAsync("signin011", "secret123", IdentityHarness.Client, Ct)).Succeeded);

        var stored = await h.Db.ScalarAsync<string>($"SELECT password_hash FROM identity.player WHERE id = {player.PlayerId}");
        Assert.NotEqual(weaker, stored);
        Assert.Equal(PasswordVerificationResult.Success, new PasswordHashing().Verify(stored, "secret123"));
        Assert.True((await h.Service.SignInAsync("signin011", "secret123", IdentityHarness.Client, Ct)).Succeeded);
    }

    [Fact]
    public async Task A_sign_in_whose_password_changed_twice_meanwhile_answers_busy_and_opens_no_login()
    {
        // Review P4.6 round 11 (B11-1): "changed twice, busy" was held by no test — dropped, the sign-in answered success
        // with no credentials, which only the endpoint's catch turned into the same toast. The first change, a rehash of the
        // same password, commits while the sign-in waits on the player's row; the second, a reset to another password, while
        // it waits to judge again after its re-check — busy, not a third check that would read it as a wrong password.
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var player = await h.SignUpAsync("signin012", "signinshow12", "secret123");
        var logs = new CapturedLogger<PostgresIdentityService>();
        var service = h.ServiceOver(h.Db.Ledger, logs);
        var rehashed = new PasswordHashing().Hash("secret123");
        var reset = new PasswordHashing().Hash("newsecret9");
        await using var first = await h.Db.Admin.OpenConnectionAsync(Ct);
        await using var rehashing = await first.BeginTransactionAsync(Ct);
        var firstHolder = await PidAsync(first, rehashing);
        await ExecuteAsync(first, rehashing, $"SELECT id FROM identity.player WHERE id = {player.PlayerId} FOR UPDATE");

        var signingIn = service.SignInAsync("signin012", "secret123", IdentityHarness.Client, Ct);
        await WaitUntilBlockedByAsync(h, firstHolder, signingIn);
        // The second holder asks for the table: granted only once the sign-in's first try has ended (it holds the table's
        // row-share lock through it), it then holds the sign-in's next try — the re-check, a plain read, goes past it.
        await using var second = await h.Db.Admin.OpenConnectionAsync(Ct);
        await using var resetting = await second.BeginTransactionAsync(Ct);
        var secondHolder = await PidAsync(second, resetting);
        var holding = ExecuteAsync(second, resetting, "LOCK TABLE identity.player IN EXCLUSIVE MODE");
        await WaitUntilWaitingAsync(h, secondHolder);
        await ExecuteAsync(first, rehashing, $"UPDATE identity.player SET password_hash = '{rehashed}' WHERE id = {player.PlayerId}");
        await rehashing.CommitAsync(Ct);
        await holding;
        await WaitUntilBlockedByAsync(h, secondHolder, signingIn);
        await ExecuteAsync(second, resetting, $"UPDATE identity.player SET password_hash = '{reset}' WHERE id = {player.PlayerId}");
        await resetting.CommitAsync(Ct);

        Assert.Equal(IdentityFailure.Busy, (await signingIn).Error?.Failure);
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM identity.login WHERE player_id = {player.PlayerId}"));
        Assert.Contains(
            (LogLevel.Warning, $"Sign-in of player {player.PlayerId} answered busy: its password hash changed twice while it ran"),
            logs.Lines);
    }

    /// <summary>A hash of the password with weaker parameters than today's: "rehash needed" — checked, the case rests on it.</summary>
    private static string WeakerHash(string password)
    {
        var weaker = new PasswordHasher<object>(Options.Create(new PasswordHasherOptions { IterationCount = 1_000 }))
            .HashPassword(new object(), password);
        Assert.Equal(PasswordVerificationResult.SuccessRehashNeeded, new PasswordHashing().Verify(weaker, password));
        return weaker;
    }

    private static async Task SetHashAsync(IdentityHarness h, long playerId, string hash)
    {
        await using var command = h.Db.Admin.CreateCommand($"UPDATE identity.player SET password_hash = '{hash}' WHERE id = {playerId}");
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<int> PidAsync(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        await using var command = new NpgsqlCommand("SELECT pg_backend_pid()", connection, transaction);
        return (int)(await command.ExecuteScalarAsync(Ct))!;
    }

    /// <summary>
    /// A session waits on a lock this test's own transaction holds: the sign-in has come to the player's row. Any lock wait
    /// of the database matched as well — the outbox's NOTIFY queued behind another assembly's, on a shared cluster — and the
    /// test could go on before the sign-in got there (review P4.6 round 9).
    /// </summary>
    private static async Task WaitUntilBlockedByAsync(IdentityHarness h, int holder, Task signingIn)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (await h.CountAsync($"SELECT count(*) FROM pg_stat_activity WHERE {holder} = ANY(pg_blocking_pids(pid))") == 0)
        {
            // Ended before it came to the row: the case did not run what it claims to (review P4.6 round 10).
            Assert.False(signingIn.IsCompleted, "the sign-in ended before it waited on the player's row");
            await Task.Delay(20, timeout.Token);
        }
    }

    /// <summary>The session <paramref name="pid"/> waits on a lock, whoever holds it.</summary>
    private static async Task WaitUntilWaitingAsync(IdentityHarness h, int pid)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (await h.CountAsync($"SELECT count(*) FROM unnest(pg_blocking_pids({pid}))") == 0)
        {
            await Task.Delay(20, timeout.Token);
        }
    }
}
