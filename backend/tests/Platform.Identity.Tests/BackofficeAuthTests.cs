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
