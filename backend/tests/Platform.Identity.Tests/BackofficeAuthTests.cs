using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Core.Identity;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The admin panel's authentication over the real database, connected as backoffice_app exactly like the admin host: a
/// login needs a password AND a current TOTP code; a session is opaque, slides on use, and ends at an idle timeout or an
/// absolute lifetime; logout revokes; every outcome is audited. Running as backoffice_app also proves V030's grants are
/// enough for the whole flow — a missing grant would fail it with "permission denied".
/// </summary>
public sealed class BackofficeAuthTests(PostgresFixture fixture)
{
    private const string Username = "rootadmin";
    private const string Password = "Str0ng-Admin-Pass!";
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.9");
    private const string UserAgent = "test-agent/1.0";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Bootstrap_then_login_with_password_and_totp_succeeds()
    {
        await using var h = await BackofficeAuthHarness.CreateAsync(fixture);
        var uri = await h.Auth.CreateAdminAsync(Username, Password, "Root Admin", "superadmin", Ip, Ct);

        var result = await h.Auth.LoginAsync(Username, Password, h.CodeFor(uri), Ip, UserAgent, Ct);

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Principal);
        Assert.Equal(Username, result.Principal!.Username);
        Assert.True(result.Principal.IsSuperadmin);
        Assert.False(string.IsNullOrEmpty(result.SessionToken));
        Assert.False(string.IsNullOrEmpty(result.CsrfToken));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM backoffice.session WHERE revoked_at IS NULL"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'login.success'"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM backoffice.admin_user WHERE last_login_at IS NOT NULL"));
    }

    [Fact]
    public async Task A_wrong_password_is_refused_without_a_session_and_is_audited()
    {
        await using var h = await BackofficeAuthHarness.CreateAsync(fixture);
        var uri = await h.Auth.CreateAdminAsync(Username, Password, "Root Admin", "superadmin", Ip, Ct);

        var result = await h.Auth.LoginAsync(Username, "not-the-password", h.CodeFor(uri), Ip, UserAgent, Ct);

        Assert.Equal(LoginFailure.InvalidCredentials, result.Failure);
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM backoffice.session"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'login.failure' AND detail->>'reason' = 'bad-password'"));
    }

    [Fact]
    public async Task A_wrong_totp_is_refused_even_with_the_right_password()
    {
        await using var h = await BackofficeAuthHarness.CreateAsync(fixture);
        await h.Auth.CreateAdminAsync(Username, Password, "Root Admin", "superadmin", Ip, Ct);

        var result = await h.Auth.LoginAsync(Username, Password, "000000", Ip, UserAgent, Ct);

        Assert.Equal(LoginFailure.InvalidCredentials, result.Failure);
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM backoffice.session"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'login.failure' AND detail->>'reason' = 'bad-totp'"));
    }

    [Fact]
    public async Task An_unknown_username_is_refused_and_audited()
    {
        await using var h = await BackofficeAuthHarness.CreateAsync(fixture);

        var result = await h.Auth.LoginAsync("nobody", Password, "000000", Ip, UserAgent, Ct);

        Assert.Equal(LoginFailure.InvalidCredentials, result.Failure);
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'login.failure' AND detail->>'reason' = 'unknown-user'"));
    }

    [Fact]
    public async Task A_disabled_admin_cannot_log_in()
    {
        await using var h = await BackofficeAuthHarness.CreateAsync(fixture);
        var uri = await h.Auth.CreateAdminAsync(Username, Password, "Root Admin", "superadmin", Ip, Ct);
        await using (var disable = h.Db.Admin.CreateCommand("UPDATE backoffice.admin_user SET status = 2 WHERE username = $1"))
        {
            disable.Parameters.Add(new NpgsqlParameter { Value = Username });
            await disable.ExecuteNonQueryAsync(Ct);
        }

        var result = await h.Auth.LoginAsync(Username, Password, h.CodeFor(uri), Ip, UserAgent, Ct);

        Assert.Equal(LoginFailure.Disabled, result.Failure);
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM backoffice.session"));
    }

    [Fact]
    public async Task A_session_authenticates_until_its_idle_timeout()
    {
        await using var h = await BackofficeAuthHarness.CreateAsync(fixture);
        var uri = await h.Auth.CreateAdminAsync(Username, Password, "Root Admin", "superadmin", Ip, Ct);
        var token = (await h.Auth.LoginAsync(Username, Password, h.CodeFor(uri), Ip, UserAgent, Ct)).SessionToken!;

        Assert.NotNull(await h.Auth.AuthenticateAsync(token, Ct));

        h.Clock.Advance(BackofficeAuth.IdleTimeout + TimeSpan.FromMinutes(1));
        Assert.Null(await h.Auth.AuthenticateAsync(token, Ct));
    }

    [Fact]
    public async Task A_session_ends_at_its_absolute_lifetime_even_while_it_keeps_being_used()
    {
        await using var h = await BackofficeAuthHarness.CreateAsync(fixture);
        var uri = await h.Auth.CreateAdminAsync(Username, Password, "Root Admin", "superadmin", Ip, Ct);
        var token = (await h.Auth.LoginAsync(Username, Password, h.CodeFor(uri), Ip, UserAgent, Ct)).SessionToken!;

        // Used every 25 minutes (inside the 30-minute idle window) so the idle end never arrives: only the absolute cap can.
        var step = TimeSpan.FromMinutes(25);
        for (var elapsed = TimeSpan.Zero; elapsed <= BackofficeAuth.AbsoluteLifetime + step; elapsed += step)
        {
            var session = await h.Auth.AuthenticateAsync(token, Ct);
            if (elapsed < BackofficeAuth.AbsoluteLifetime)
            {
                Assert.NotNull(session);
            }
            else
            {
                Assert.Null(session);
            }

            h.Clock.Advance(step);
        }
    }

    [Fact]
    public async Task Logout_revokes_the_session_and_the_csrf_token_is_bound_to_it()
    {
        await using var h = await BackofficeAuthHarness.CreateAsync(fixture);
        var uri = await h.Auth.CreateAdminAsync(Username, Password, "Root Admin", "superadmin", Ip, Ct);
        var login = await h.Auth.LoginAsync(Username, Password, h.CodeFor(uri), Ip, UserAgent, Ct);
        var token = login.SessionToken!;

        var session = await h.Auth.AuthenticateAsync(token, Ct);
        Assert.NotNull(session);
        Assert.True(BackofficeAuth.VerifyCsrf(session!, login.CsrfToken));
        Assert.False(BackofficeAuth.VerifyCsrf(session!, "not-the-csrf-token"));

        await h.Auth.LogoutAsync(token, Ip, Ct);

        Assert.Null(await h.Auth.AuthenticateAsync(token, Ct));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM backoffice.session WHERE revoked_at IS NOT NULL"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'logout'"));
    }

    [Fact]
    public async Task Too_many_wrong_passwords_throttle_the_account_even_once_the_password_is_right()
    {
        await using var h = await BackofficeAuthHarness.CreateAsync(fixture);
        var uri = await h.Auth.CreateAdminAsync(Username, Password, "Root Admin", "superadmin", Ip, Ct);

        for (var i = 0; i < LoginPolicy.FailedSignInsAllowed; i++)
        {
            var wrong = await h.Auth.LoginAsync(Username, "wrong", "000000", Ip, UserAgent, Ct);
            Assert.Equal(LoginFailure.InvalidCredentials, wrong.Failure);
        }

        Assert.Equal(LoginFailure.Throttled, (await h.Auth.LoginAsync(Username, "wrong", "000000", Ip, UserAgent, Ct)).Failure);
        // The right password + code do not help while the window holds.
        Assert.Equal(LoginFailure.Throttled, (await h.Auth.LoginAsync(Username, Password, h.CodeFor(uri), Ip, UserAgent, Ct)).Failure);
    }

    [Fact]
    public async Task A_totp_code_cannot_be_used_twice()
    {
        await using var h = await BackofficeAuthHarness.CreateAsync(fixture);
        var uri = await h.Auth.CreateAdminAsync(Username, Password, "Root Admin", "superadmin", Ip, Ct);
        var code = h.CodeFor(uri);

        Assert.True((await h.Auth.LoginAsync(Username, Password, code, Ip, UserAgent, Ct)).Succeeded);
        var replay = await h.Auth.LoginAsync(Username, Password, code, Ip, UserAgent, Ct);

        Assert.Equal(LoginFailure.InvalidCredentials, replay.Failure);
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM backoffice.session"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'login.failure' AND detail->>'reason' = 'totp-replay'"));
    }

    [Fact]
    public async Task A_code_from_an_earlier_step_is_refused_after_a_later_one()
    {
        await using var h = await BackofficeAuthHarness.CreateAsync(fixture);
        var uri = await h.Auth.CreateAdminAsync(Username, Password, "Root Admin", "superadmin", Ip, Ct);

        Assert.True((await h.Auth.LoginAsync(Username, Password, h.CodeFor(uri), Ip, UserAgent, Ct)).Succeeded);
        h.Clock.Advance(TimeSpan.FromSeconds(30));
        Assert.True((await h.Auth.LoginAsync(Username, Password, h.CodeFor(uri), Ip, UserAgent, Ct)).Succeeded);

        // The previous step's code is still inside the +/-1 window, but is not newer than the last accepted step.
        var earlier = Totp.Code(BackofficeAuthHarness.SecretOf(uri), h.CounterNow() - 1);
        var result = await h.Auth.LoginAsync(Username, Password, earlier, Ip, UserAgent, Ct);

        Assert.Equal(LoginFailure.InvalidCredentials, result.Failure);
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'login.failure' AND detail->>'reason' = 'totp-replay'"));
    }

    [Fact]
    public async Task Two_logins_racing_one_code_create_exactly_one_session()
    {
        await using var h = await BackofficeAuthHarness.CreateAsync(fixture);
        var uri = await h.Auth.CreateAdminAsync(Username, Password, "Root Admin", "superadmin", Ip, Ct);
        var code = h.CodeFor(uri);

        var results = await Task.WhenAll(
            h.Auth.LoginAsync(Username, Password, code, Ip, UserAgent, Ct),
            h.Auth.LoginAsync(Username, Password, code, Ip, UserAgent, Ct));

        Assert.Equal(1, results.Count(r => r.Succeeded));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM backoffice.session"));
    }

    [Fact]
    public async Task A_step_up_lifts_its_own_session_only_and_for_five_minutes()
    {
        await using var h = await BackofficeAuthHarness.CreateAsync(fixture);
        var uri = await h.Auth.CreateAdminAsync(Username, Password, "Root Admin", "superadmin", Ip, Ct);
        var first = await h.Auth.LoginAsync(Username, Password, h.CodeFor(uri), Ip, UserAgent, Ct);
        h.Clock.Advance(TimeSpan.FromSeconds(30));
        var second = await h.Auth.LoginAsync(Username, Password, h.CodeFor(uri), Ip, UserAgent, Ct);
        var session = (await h.Auth.AuthenticateAsync(first.SessionToken!, Ct))!;
        Assert.False(session.SteppedUp);

        // The code of the step after the second login's: inside the window, newer than the last one used.
        var next = Totp.Code(BackofficeAuthHarness.SecretOf(uri), h.CounterNow() + 1);
        Assert.Equal(new StepUpResult(StepUpOutcome.SteppedUp, h.Clock.GetUtcNow() + StepUp.Lifetime), await h.Auth.StepUpAsync(session, next, Ip, Ct));

        // The admin's other session asked for no code: it holds none.
        Assert.True((await h.Auth.AuthenticateAsync(first.SessionToken!, Ct))!.SteppedUp);
        Assert.False((await h.Auth.AuthenticateAsync(second.SessionToken!, Ct))!.SteppedUp);
        h.Clock.Advance(StepUp.Lifetime - TimeSpan.FromSeconds(1));
        Assert.True((await h.Auth.AuthenticateAsync(first.SessionToken!, Ct))!.SteppedUp);
        h.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.False((await h.Auth.AuthenticateAsync(first.SessionToken!, Ct))!.SteppedUp);
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'step_up.success'"));
    }

    [Fact]
    public async Task Two_step_ups_and_a_login_racing_one_code_leave_one_winner()
    {
        await using var h = await BackofficeAuthHarness.CreateAsync(fixture);
        var uri = await h.Auth.CreateAdminAsync(Username, Password, "Root Admin", "superadmin", Ip, Ct);
        var first = await h.Auth.LoginAsync(Username, Password, h.CodeFor(uri), Ip, UserAgent, Ct);
        var one = (await h.Auth.AuthenticateAsync(first.SessionToken!, Ct))!;
        h.Clock.Advance(TimeSpan.FromSeconds(30));
        var second = await h.Auth.LoginAsync(Username, Password, h.CodeFor(uri), Ip, UserAgent, Ct);
        var two = (await h.Auth.AuthenticateAsync(second.SessionToken!, Ct))!;

        // Each round a new code, sent at once to a step-up of each session and to a login: one of the three spends the step, whichever.
        // The two step-ups take one path at one speed, so the step-up's own guard is raced every round — a login alone, slower by its
        // password hash, nearly always comes second and is turned away by its own guard, which proves nothing of the step-up's.
        const int Rounds = 10;
        var steppedUp = 0;
        var loggedIn = 0;
        for (var round = 0; round < Rounds; round++)
        {
            h.Clock.Advance(TimeSpan.FromSeconds(30));
            var code = Totp.Code(BackofficeAuthHarness.SecretOf(uri), h.CounterNow());
            var racingOne = h.Auth.StepUpAsync(one, code, Ip, Ct);
            var racingTwo = h.Auth.StepUpAsync(two, code, Ip, Ct);
            var racingLogin = h.Auth.LoginAsync(Username, Password, code, Ip, UserAgent, Ct);
            await Task.WhenAll(racingOne, racingTwo, racingLogin);
            StepUpOutcome[] stepUps = [(await racingOne).Outcome, (await racingTwo).Outcome];
            var login = await racingLogin;

            var won = stepUps.Count(outcome => outcome == StepUpOutcome.SteppedUp);
            Assert.True(
                won + (login.Succeeded ? 1 : 0) == 1,
                $"round {round}: the step-ups came to {stepUps[0]} and {stepUps[1]}, the login to {login.Failure}");
            Assert.All(stepUps, outcome => Assert.True(outcome is StepUpOutcome.SteppedUp or StepUpOutcome.Used, $"round {round}: {outcome}"));
            Assert.True(login.Succeeded || login.Failure == LoginFailure.InvalidCredentials, $"round {round}: the login came to {login.Failure}");
            steppedUp += won;
            loggedIn += login.Succeeded ? 1 : 0;
        }

        Assert.Equal(Rounds, steppedUp + loggedIn);
        Assert.Equal(steppedUp, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'step_up.success'"));
        Assert.Equal(
            (2 * Rounds) - steppedUp,
            await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'step_up.failure' AND detail->>'reason' = 'totp-replay'"));
        Assert.Equal(
            Rounds - loggedIn,
            await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'login.failure' AND detail->>'reason' = 'totp-replay'"));
        Assert.Equal(2 + loggedIn, await h.CountAsync("SELECT count(*) FROM backoffice.session"));
    }

    [Fact]
    public async Task A_session_that_ended_takes_no_step_up_and_spends_no_code()
    {
        await using var h = await BackofficeAuthHarness.CreateAsync(fixture);
        var uri = await h.Auth.CreateAdminAsync(Username, Password, "Root Admin", "superadmin", Ip, Ct);

        // Logged out.
        var login = await h.Auth.LoginAsync(Username, Password, h.CodeFor(uri), Ip, UserAgent, Ct);
        var session = (await h.Auth.AuthenticateAsync(login.SessionToken!, Ct))!;
        await h.Auth.LogoutAsync(login.SessionToken!, Ip, Ct);
        var next = Totp.Code(BackofficeAuthHarness.SecretOf(uri), h.CounterNow() + 1);
        Assert.Equal(new StepUpResult(StepUpOutcome.Ended, null), await h.Auth.StepUpAsync(session, next, Ip, Ct));

        // The code was not spent — the step-up's transaction rolled back with it: a login takes it. Then that session idles out.
        var again = await h.Auth.LoginAsync(Username, Password, next, Ip, UserAgent, Ct);
        Assert.True(again.Succeeded);
        var idle = (await h.Auth.AuthenticateAsync(again.SessionToken!, Ct))!;
        h.Clock.Advance(BackofficeAuth.IdleTimeout + TimeSpan.FromSeconds(1));
        var later = Totp.Code(BackofficeAuthHarness.SecretOf(uri), h.CounterNow());
        Assert.Equal(StepUpOutcome.Ended, (await h.Auth.StepUpAsync(idle, later, Ip, Ct)).Outcome);

        // An admin disabled since: no step-up either, before any code is weighed.
        var last = await h.Auth.LoginAsync(Username, Password, later, Ip, UserAgent, Ct);
        var disabled = (await h.Auth.AuthenticateAsync(last.SessionToken!, Ct))!;
        await using (var disable = h.Db.Admin.CreateCommand("UPDATE backoffice.admin_user SET status = 2 WHERE username = $1"))
        {
            disable.Parameters.Add(new NpgsqlParameter { Value = Username });
            await disable.ExecuteNonQueryAsync(Ct);
        }

        var nextAgain = Totp.Code(BackofficeAuthHarness.SecretOf(uri), h.CounterNow() + 1);
        Assert.Equal(StepUpOutcome.Ended, (await h.Auth.StepUpAsync(disabled, nextAgain, Ip, Ct)).Outcome);

        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM backoffice.session WHERE elevated_until IS NOT NULL"));
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'step_up.success'"));
        Assert.Equal(2, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'step_up.failure' AND detail->>'reason' = 'session-ended'"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'step_up.failure' AND detail->>'reason' = 'disabled'"));
    }

    /// <summary>
    /// <see cref="BackofficeAuth"/> over a fresh migrated database, connected as backoffice_app like the admin host, on a
    /// clock the test controls. Produces TOTP codes the way an authenticator does: from the secret in the otpauth:// URI.
    /// </summary>
    private sealed class BackofficeAuthHarness : IAsyncDisposable
    {
        private BackofficeAuthHarness(TestDatabase db)
        {
            Db = db;
            Backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
            Clock = new ManualClock(new DateTimeOffset(2026, 10, 18, 3, 0, 0, TimeSpan.Zero));
            var options = new BackofficeOptions { TotpKey = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray() };
            Auth = new BackofficeAuth(
                Backoffice, new PasswordHashing(), new SignInThrottle(Clock), new TotpSecretProtector(options), Clock,
                NullLogger<BackofficeAuth>.Instance);
        }

        public TestDatabase Db { get; }

        public NpgsqlDataSource Backoffice { get; }

        public ManualClock Clock { get; }

        public BackofficeAuth Auth { get; }

        public static async Task<BackofficeAuthHarness> CreateAsync(PostgresFixture fixture) =>
            new(await fixture.CreateDatabaseAsync());

        public Task<long> CountAsync(string sql) => Db.ScalarAsync<long>(sql);

        /// <summary>The decoded TOTP secret carried in an otpauth:// URI (as an authenticator reads the QR).</summary>
        public static byte[] SecretOf(string otpAuthUri) => Base32Decode(QueryValue(otpAuthUri, "secret"));

        /// <summary>The TOTP step (counter) at the harness clock's current time.</summary>
        public long CounterNow() => (long)Math.Floor((Clock.GetUtcNow() - DateTimeOffset.UnixEpoch) / TimeSpan.FromSeconds(30));

        /// <summary>The current 6-digit code for the secret carried in an otpauth:// URI, at the harness clock's time.</summary>
        public string CodeFor(string otpAuthUri) => Totp.Code(SecretOf(otpAuthUri), CounterNow());

        public async ValueTask DisposeAsync()
        {
            await Backoffice.DisposeAsync();
            await Db.DisposeAsync();
        }

        private static string QueryValue(string uri, string key)
        {
            var query = uri[(uri.IndexOf('?') + 1)..];
            foreach (var pair in query.Split('&'))
            {
                var eq = pair.IndexOf('=');
                if (eq > 0 && pair[..eq] == key)
                {
                    return Uri.UnescapeDataString(pair[(eq + 1)..]);
                }
            }

            throw new InvalidOperationException($"No '{key}' in {uri}");
        }

        private static byte[] Base32Decode(string value)
        {
            const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
            var output = new List<byte>(value.Length * 5 / 8);
            int buffer = 0, bits = 0;
            foreach (var c in value)
            {
                var index = alphabet.IndexOf(char.ToUpperInvariant(c));
                if (index < 0)
                {
                    continue;
                }

                buffer = (buffer << 5) | index;
                bits += 5;
                if (bits >= 8)
                {
                    bits -= 8;
                    output.Add((byte)((buffer >> bits) & 0xff));
                }
            }

            return [.. output];
        }
    }
}
