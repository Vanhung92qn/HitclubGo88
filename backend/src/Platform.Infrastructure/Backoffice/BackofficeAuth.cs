using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

/// <summary>Who is logged in (V030 backoffice.admin_user + its roles).</summary>
public sealed record AdminPrincipal(long UserId, string Username, string DisplayName, bool IsSuperadmin);

/// <summary>
/// An authenticated session: who it is, the hash of its CSRF token (the endpoint checks the submitted one), its row, and whether it
/// holds a step-up — a TOTP code given within <see cref="StepUp.Lifetime"/> before the instant it was authenticated (B6).
/// </summary>
public sealed record AdminSession(AdminPrincipal Principal, byte[] CsrfHash, long SessionId, bool SteppedUp);

/// <summary>What a step-up came to (B6, <see cref="BackofficeAuth.StepUpAsync"/>).</summary>
public enum StepUpOutcome
{
    /// <summary>The code was right and its step new: the session holds a step-up until <see cref="StepUpResult.Until"/>.</summary>
    SteppedUp,

    /// <summary>The code was not the authenticator's, or the secret could not be opened: nothing written but the audit row.</summary>
    BadCode,

    /// <summary>The code was right, but its step was used already — at the login or a step-up before: a code works once.</summary>
    Used,

    /// <summary>The account had its attempts (the login's own throttle): refused before the code is looked at.</summary>
    Throttled,

    /// <summary>The session ended meanwhile, or the admin was disabled: nothing written, the step not taken.</summary>
    Ended,
}

/// <summary>A step-up's outcome and, when it holds, until when.</summary>
public sealed record StepUpResult(StepUpOutcome Outcome, DateTimeOffset? Until);

public enum LoginFailure
{
    None,
    InvalidCredentials,
    Throttled,
    Disabled,
}

/// <summary>The outcome of a login: on success the raw session and CSRF tokens (returned once, stored only hashed).</summary>
public sealed record LoginResult(AdminPrincipal? Principal, string? SessionToken, string? CsrfToken, LoginFailure Failure)
{
    public bool Succeeded => Failure == LoginFailure.None && Principal is not null;

    public static LoginResult Fail(LoginFailure failure) => new(null, null, null, failure);
}

/// <summary>
/// The admin panel's authentication, over V030's backoffice schema. A login needs a password AND a current TOTP code;
/// success issues an opaque 32-byte session token (and a CSRF token), stored only as its SHA-256. Sessions slide on use
/// up to an idle timeout and end at an absolute lifetime; logout revokes. Every outcome is written to the append-only
/// audit log. No secret is ever stored in the clear (password: PBKDF2; tokens: SHA-256; TOTP secret: AES-GCM sealed).
/// </summary>
public sealed partial class BackofficeAuth(
    NpgsqlDataSource dataSource,
    PasswordHashing hashing,
    SignInThrottle throttle,
    TotpSecretProtector totp,
    TimeProvider time,
    ILogger<BackofficeAuth> logger)
{
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan AbsoluteLifetime = TimeSpan.FromHours(12);

    private const string Issuer = "Platform Admin";
    private const short ActiveStatus = 1;
    private const int TokenBytes = 32;

    public async Task<LoginResult> LoginAsync(
        string? username, string? password, string? totpCode, IPAddress? ip, string? userAgent, CancellationToken cancellationToken)
    {
        password ??= string.Empty;

        // A username no admin could have never reaches the database — but still costs a hash, so the answer takes as
        // long as a real miss (the throttle and the hasher's decoy both guard timing).
        if (!IsUsername(username))
        {
            hashing.VerifyDecoy(password);
            await using var miss = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await AuditAsync(miss, null, null, "login.failure", "username:" + Trim(username), Reason("bad-username"), ip, cancellationToken).ConfigureAwait(false);
            return LoginResult.Fail(LoginFailure.InvalidCredentials);
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        var user = await LookupAsync(connection, username!, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            hashing.VerifyDecoy(password);
            await AuditAsync(connection, null, null, "login.failure", "username:" + username, Reason("unknown-user"), ip, cancellationToken).ConfigureAwait(false);
            return LoginResult.Fail(LoginFailure.InvalidCredentials);
        }

        if (user.Status != ActiveStatus)
        {
            hashing.VerifyDecoy(password);
            await AuditAsync(connection, null, user.Id, "login.failure", null, Reason("disabled"), ip, cancellationToken).ConfigureAwait(false);
            return LoginResult.Fail(LoginFailure.Disabled);
        }

        // Counted before the password is verified, so guesses sent together are counted together (SignInThrottle).
        if (!throttle.TryBegin(user.Id))
        {
            await AuditAsync(connection, null, user.Id, "login.failure", null, Reason("throttled"), ip, cancellationToken).ConfigureAwait(false);
            return LoginResult.Fail(LoginFailure.Throttled);
        }

        if (hashing.Verify(user.PasswordHash, password) == PasswordVerificationResult.Failed)
        {
            await AuditAsync(connection, null, user.Id, "login.failure", null, Reason("bad-password"), ip, cancellationToken).ConfigureAwait(false);
            return LoginResult.Fail(LoginFailure.InvalidCredentials);
        }

        byte[] secret;
        try
        {
            secret = totp.Open(user.TotpSecret);
        }
        catch (CryptographicException)
        {
            // The sealing key changed, or the row is corrupt: nobody can log in until it is reset. Loud, not a silent lockout.
            Log.TotpUnreadable(logger, user.Id);
            await AuditAsync(connection, null, user.Id, "login.failure", null, Reason("totp-unreadable"), ip, cancellationToken).ConfigureAwait(false);
            return LoginResult.Fail(LoginFailure.InvalidCredentials);
        }

        var now = time.GetUtcNow();
        var step = Totp.Match(secret, totpCode, now);
        CryptographicOperations.ZeroMemory(secret);
        if (step is null)
        {
            await AuditAsync(connection, null, user.Id, "login.failure", null, Reason("bad-totp"), ip, cancellationToken).ConfigureAwait(false);
            return LoginResult.Fail(LoginFailure.InvalidCredentials);
        }

        var token = NewToken();
        var csrf = NewToken();

        await using (var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
        {
            // Replay guard (RFC 6238 §5.2): consume the TOTP step. A code already used — or any step not newer than the
            // last accepted — updates no row; under the row lock, two logins racing one code leave exactly one winner.
            int consumed;
            await using (var consume = new NpgsqlCommand(
                """
                UPDATE backoffice.admin_user SET totp_last_step = $2, last_login_at = now()
                 WHERE id = $1 AND (totp_last_step IS NULL OR totp_last_step < $2)
                """,
                connection,
                transaction))
            {
                consume.Parameters.Add(new NpgsqlParameter { Value = user.Id });
                consume.Parameters.Add(new NpgsqlParameter { Value = step.Value });
                consumed = await consume.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            if (consumed == 0)
            {
                await AuditAsync(connection, transaction, user.Id, "login.failure", null, Reason("totp-replay"), ip, cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return LoginResult.Fail(LoginFailure.InvalidCredentials);
            }

            // Right: forget the account's failed attempts and issue a NEW session (no fixation).
            throttle.Succeeded(user.Id);
            await using (var insert = new NpgsqlCommand(
                """
                INSERT INTO backoffice.session (user_id, token_hash, csrf_hash, absolute_expires_at, idle_expires_at, client_ip, user_agent)
                VALUES ($1, $2, $3, $4, $5, $6, $7)
                """,
                connection,
                transaction))
            {
                insert.Parameters.Add(new NpgsqlParameter { Value = user.Id });
                insert.Parameters.Add(new NpgsqlParameter { Value = HashToken(token) });
                insert.Parameters.Add(new NpgsqlParameter { Value = HashToken(csrf) });
                insert.Parameters.Add(new NpgsqlParameter { Value = now + AbsoluteLifetime });
                insert.Parameters.Add(new NpgsqlParameter { Value = now + IdleTimeout });
                insert.Parameters.Add(Inet(ip));
                insert.Parameters.Add(NullableText(userAgent));
                await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await AuditAsync(connection, transaction, user.Id, "login.success", null, null, ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return new LoginResult(
            new AdminPrincipal(user.Id, user.Username, user.DisplayName, user.IsSuperadmin), token, csrf, LoginFailure.None);
    }

    /// <summary>Validates the opaque session token and slides its idle window; null when it is missing, expired or revoked.</summary>
    public async Task<AdminSession?> AuthenticateAsync(string? rawToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(rawToken))
        {
            return null;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        long sessionId;
        AdminPrincipal principal;
        byte[] csrfHash;
        bool steppedUp;
        await using (var load = new NpgsqlCommand(
            """
            SELECT s.id, s.user_id, s.csrf_hash, s.revoked_at, s.absolute_expires_at, s.idle_expires_at,
                   u.username, u.display_name, u.status,
                   EXISTS(SELECT 1 FROM backoffice.user_role ur JOIN backoffice.role r ON r.id = ur.role_id
                          WHERE ur.user_id = u.id AND r.is_superadmin) AS is_superadmin,
                   s.elevated_until
              FROM backoffice.session s
              JOIN backoffice.admin_user u ON u.id = s.user_id
             WHERE s.token_hash = $1
            """,
            connection))
        {
            load.Parameters.Add(new NpgsqlParameter { Value = HashToken(rawToken) });
            await using var reader = await load.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            var now = time.GetUtcNow();
            var revokedAt = await reader.IsDBNullAsync(3, cancellationToken).ConfigureAwait(false)
                ? (DateTimeOffset?)null
                : reader.GetFieldValue<DateTimeOffset>(3);
            var absoluteExpiresAt = reader.GetFieldValue<DateTimeOffset>(4);
            var idleExpiresAt = reader.GetFieldValue<DateTimeOffset>(5);
            var status = reader.GetInt16(8);
            if (revokedAt is not null || now >= absoluteExpiresAt || now >= idleExpiresAt || status != ActiveStatus)
            {
                return null;
            }

            sessionId = reader.GetInt64(0);
            principal = new AdminPrincipal(reader.GetInt64(1), reader.GetString(6), reader.GetString(7), reader.GetBoolean(9));
            csrfHash = reader.GetFieldValue<byte[]>(2);
            // The step-up holds strictly before its end, by the same clock and instant as the session's own ends above.
            steppedUp = !await reader.IsDBNullAsync(10, cancellationToken).ConfigureAwait(false)
                && now < reader.GetFieldValue<DateTimeOffset>(10);
        }

        // Slide the idle window (an absolute end still caps the total life).
        await using (var touch = new NpgsqlCommand(
            "UPDATE backoffice.session SET last_seen_at = now(), idle_expires_at = $2 WHERE id = $1 AND revoked_at IS NULL",
            connection))
        {
            touch.Parameters.Add(new NpgsqlParameter { Value = sessionId });
            touch.Parameters.Add(new NpgsqlParameter { Value = time.GetUtcNow() + IdleTimeout });
            await touch.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        return new AdminSession(principal, csrfHash, sessionId, steppedUp);
    }

    /// <summary>
    /// A step-up of <paramref name="session"/> (B6): a TOTP code, checked as a login checks it, opens <see cref="StepUp.Lifetime"/> in which
    /// the dangerous writes take the session. The code consumes the admin's TOTP step — the login's own counter, under the same row lock — so
    /// a code works once, at a login or here; its guesses count in the login's own throttle. Every outcome is audited (step_up.success /
    /// step_up.failure with a reason), and no outcome, log line or audit row carries the code.
    /// </summary>
    public async Task<StepUpResult> StepUpAsync(AdminSession session, string? totpCode, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        var userId = session.Principal.UserId;
        var target = "session:" + session.SessionId.ToString(System.Globalization.CultureInfo.InvariantCulture);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        // Counted before the code is looked at, as a login counts its guesses (SignInThrottle): one budget for both.
        if (!throttle.TryBegin(userId))
        {
            await AuditAsync(connection, userId, "step_up.failure", target, Reason("throttled"), ip, cancellationToken).ConfigureAwait(false);
            return new StepUpResult(StepUpOutcome.Throttled, null);
        }

        byte[]? sealedSecret;
        await using (var read = new NpgsqlCommand(
            "SELECT totp_secret FROM backoffice.admin_user WHERE id = $1 AND status = $2", connection))
        {
            read.Parameters.Add(new NpgsqlParameter { Value = userId });
            read.Parameters.Add(new NpgsqlParameter { Value = ActiveStatus });
            sealedSecret = await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as byte[];
        }

        if (sealedSecret is null)
        {
            await AuditAsync(connection, userId, "step_up.failure", target, Reason("disabled"), ip, cancellationToken).ConfigureAwait(false);
            return new StepUpResult(StepUpOutcome.Ended, null);
        }

        byte[] secret;
        try
        {
            secret = totp.Open(sealedSecret);
        }
        catch (CryptographicException)
        {
            Log.TotpUnreadable(logger, userId);
            await AuditAsync(connection, userId, "step_up.failure", target, Reason("totp-unreadable"), ip, cancellationToken).ConfigureAwait(false);
            return new StepUpResult(StepUpOutcome.BadCode, null);
        }

        var now = time.GetUtcNow();
        var step = Totp.Match(secret, totpCode, now);
        CryptographicOperations.ZeroMemory(secret);
        if (step is null)
        {
            await AuditAsync(connection, userId, "step_up.failure", target, Reason("bad-totp"), ip, cancellationToken).ConfigureAwait(false);
            return new StepUpResult(StepUpOutcome.BadCode, null);
        }

        var until = now + StepUp.Lifetime;
        await using (var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
        {
            // The login's replay guard, the same statement (RFC 6238 §5.2): a step not newer than the last accepted updates no row, and two
            // uses of one code racing — at a login or here — leave one winner under the row's lock. The admin's row before the session's,
            // as a login takes them: one order of locks for every transaction that takes both.
            int consumed;
            await using (var consume = new NpgsqlCommand(
                "UPDATE backoffice.admin_user SET totp_last_step = $2 WHERE id = $1 AND (totp_last_step IS NULL OR totp_last_step < $2)",
                connection,
                transaction))
            {
                consume.Parameters.Add(new NpgsqlParameter { Value = userId });
                consume.Parameters.Add(new NpgsqlParameter { Value = step.Value });
                consumed = await consume.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            if (consumed == 0)
            {
                await AuditAsync(connection, transaction, userId, "step_up.failure", target, Reason("totp-replay"), ip, cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return new StepUpResult(StepUpOutcome.Used, null);
            }

            // Only a session still alive by the same clock; one that ended meanwhile takes nothing, and the step stays the login's.
            int held;
            await using (var elevate = new NpgsqlCommand(
                """
                UPDATE backoffice.session SET elevated_until = $3
                 WHERE id = $1 AND user_id = $2 AND revoked_at IS NULL AND absolute_expires_at > $4 AND idle_expires_at > $4
                """,
                connection,
                transaction))
            {
                elevate.Parameters.Add(new NpgsqlParameter { Value = session.SessionId });
                elevate.Parameters.Add(new NpgsqlParameter { Value = userId });
                elevate.Parameters.Add(new NpgsqlParameter { Value = until });
                elevate.Parameters.Add(new NpgsqlParameter { Value = now });
                held = await elevate.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            if (held == 0)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                await AuditAsync(connection, userId, "step_up.failure", target, Reason("session-ended"), ip, cancellationToken).ConfigureAwait(false);
                return new StepUpResult(StepUpOutcome.Ended, null);
            }

            await AuditAsync(
                connection, transaction, userId, "step_up.success", target,
                $"{{\"until\":\"{until.ToString("O", System.Globalization.CultureInfo.InvariantCulture)}\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        // Right, as a login is right: the account's failed attempts are forgotten.
        throttle.Succeeded(userId);
        return new StepUpResult(StepUpOutcome.SteppedUp, until);
    }

    public async Task LogoutAsync(string? rawToken, IPAddress? ip, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(rawToken))
        {
            return;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        long? userId;
        await using (var revoke = new NpgsqlCommand(
            "UPDATE backoffice.session SET revoked_at = now(), revoke_reason = 'logout' WHERE token_hash = $1 AND revoked_at IS NULL RETURNING user_id",
            connection))
        {
            revoke.Parameters.Add(new NpgsqlParameter { Value = HashToken(rawToken) });
            var result = await revoke.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            userId = result is long id ? id : null;
        }

        if (userId is { } revokedUser)
        {
            await AuditAsync(connection, null, revokedUser, "logout", null, null, ip, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Creates an admin, assigns it a role by name, and returns the <c>otpauth://</c> URI to add to an authenticator — the
    /// ONLY time the TOTP secret is shown. Used by the bootstrap CLI (Platform.Admin --bootstrap-admin).
    /// </summary>
    public async Task<string> CreateAdminAsync(
        string username, string password, string displayName, string roleName, IPAddress? ip, CancellationToken cancellationToken)
    {
        if (!IsUsername(username))
        {
            throw new ArgumentException("A username is 3-32 of a-z, 0-9 or underscore.", nameof(username));
        }

        ArgumentException.ThrowIfNullOrEmpty(password);
        ArgumentException.ThrowIfNullOrEmpty(displayName);

        var secret = Totp.NewSecret();
        var sealedSecret = totp.Seal(secret);
        var passwordHash = hashing.Hash(password);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        long userId;
        await using (var insert = new NpgsqlCommand(
            """
            INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
            VALUES ($1, $2, $3, $4, 1) RETURNING id
            """,
            connection,
            transaction))
        {
            insert.Parameters.Add(new NpgsqlParameter { Value = username });
            insert.Parameters.Add(new NpgsqlParameter { Value = displayName });
            insert.Parameters.Add(new NpgsqlParameter { Value = passwordHash });
            insert.Parameters.Add(new NpgsqlParameter { Value = sealedSecret });
            userId = (long)(await insert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        await using (var assign = new NpgsqlCommand(
            "INSERT INTO backoffice.user_role (user_id, role_id) SELECT $1, r.id FROM backoffice.role r WHERE r.name = $2",
            connection,
            transaction))
        {
            assign.Parameters.Add(new NpgsqlParameter { Value = userId });
            assign.Parameters.Add(new NpgsqlParameter { Value = roleName });
            if (await assign.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Role '{roleName}' does not exist.");
            }
        }

        await AuditAsync(connection, transaction, userId, "admin_user.create", "admin_user:" + username, null, ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        var uri = Totp.OtpAuthUri(Issuer, username, secret);
        CryptographicOperations.ZeroMemory(secret);
        return uri;
    }

    /// <summary>Does the submitted CSRF token match the one bound to the session? Constant-time.</summary>
    public static bool VerifyCsrf(AdminSession session, string? submitted)
    {
        ArgumentNullException.ThrowIfNull(session);
        return !string.IsNullOrEmpty(submitted)
            && CryptographicOperations.FixedTimeEquals(HashToken(submitted), session.CsrfHash);
    }

    private static async Task<AdminUserRow?> LookupAsync(NpgsqlConnection connection, string username, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT u.id, u.username, u.display_name, u.password_hash, u.totp_secret, u.status,
                   EXISTS(SELECT 1 FROM backoffice.user_role ur JOIN backoffice.role r ON r.id = ur.role_id
                          WHERE ur.user_id = u.id AND r.is_superadmin) AS is_superadmin
              FROM backoffice.admin_user u
             WHERE u.username = $1
            """,
            connection);
        command.Parameters.Add(new NpgsqlParameter { Value = username });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new AdminUserRow(
            reader.GetInt64(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetFieldValue<byte[]>(4),
            reader.GetInt16(5),
            reader.GetBoolean(6));
    }

    private static async Task AuditAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        long? actorUserId,
        string action,
        string? target,
        string? detailJson,
        IPAddress? ip,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "INSERT INTO audit.event (actor_user_id, action, target, detail, client_ip) VALUES ($1, $2, $3, $4, $5)",
            connection,
            transaction);
        command.Parameters.Add(new NpgsqlParameter { Value = actorUserId.HasValue ? actorUserId.Value : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
        command.Parameters.Add(new NpgsqlParameter { Value = action });
        command.Parameters.Add(NullableText(target));
        command.Parameters.Add(new NpgsqlParameter { Value = detailJson ?? (object)DBNull.Value, NpgsqlDbType = NpgsqlDbType.Jsonb });
        command.Parameters.Add(Inet(ip));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static Task AuditAsync(
        NpgsqlConnection connection, long? actorUserId, string action, string? target, string? detailJson, IPAddress? ip, CancellationToken cancellationToken) =>
        AuditAsync(connection, null, actorUserId, action, target, detailJson, ip, cancellationToken);

    private static string Reason(string reason) => $"{{\"reason\":\"{reason}\"}}";

    private static bool IsUsername(string? value) =>
        value is { Length: >= 3 and <= 32 } && value.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_');

    private static string Trim(string? value) => value is null ? string.Empty : value[..Math.Min(value.Length, 64)];

    private static string NewToken() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes));

    private static byte[] HashToken(string token) => SHA256.HashData(Encoding.ASCII.GetBytes(token));

    private static NpgsqlParameter Inet(IPAddress? ip) =>
        new() { Value = ip is null ? DBNull.Value : ip, NpgsqlDbType = NpgsqlDbType.Inet };

    private static NpgsqlParameter NullableText(string? value) =>
        new() { Value = value is null ? DBNull.Value : value, NpgsqlDbType = NpgsqlDbType.Text };

    private sealed record AdminUserRow(
        long Id, string Username, string DisplayName, string PasswordHash, byte[] TotpSecret, short Status, bool IsSuperadmin);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "Could not open the TOTP secret of admin {UserId}; the ADMIN_TOTP_KEY may have changed")]
        public static partial void TotpUnreadable(ILogger logger, long userId);
    }
}
