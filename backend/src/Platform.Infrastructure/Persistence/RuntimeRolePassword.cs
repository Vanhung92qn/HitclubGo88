using System.Security.Cryptography;
using System.Text;
using Npgsql;

namespace Platform.Infrastructure.Persistence;

/// <summary>
/// Sets the password of the runtime role so that the PLAINTEXT never reaches the server: a SCRAM-SHA-256
/// verifier is computed here and PostgreSQL stores it as given. Nothing on the way may record the verifier either:
/// the server log is silenced for the transaction (every message below PANIC, statements, parameters, error
/// context), and so are pg_stat_statements and auto_explain should they ever be loaded.
/// </summary>
/// <remarks>
/// ALTER ROLE cannot take a bind parameter: the verifier travels as a parameter into a transaction-local
/// setting and format('%L') quotes it server-side — it is never concatenated into SQL text here. It still ends
/// up in the text of the statement the DO block executes, which any message raised while it runs would quote as its
/// CONTEXT: an error, but also a LOG line (log_lock_waits) or a parse-tree dump (debug_print_*), which csvlog and
/// jsonlog write whatever <c>log_error_verbosity</c> says (rounds 3-4). Hence <c>log_min_messages = panic</c> for the
/// transaction — it also covers a FATAL — and, for the client, a DO block that raises a fresh error carrying only
/// the SQLSTATE and message, which this method strips down to the same two once more.
/// The SET LOCAL lines need a superuser (the migrator's owner role is one); without one this fails before the
/// verifier is sent.
/// Used by Platform.Migrator and by the test fixture, so every database test exercises this path.
/// </remarks>
public static class RuntimeRolePassword
{
    private const int Iterations = 4096;

    /// <summary>
    /// Runs ALTER ROLE for the role and verifier stashed in transaction-local settings. Exposed to the tests, which
    /// run it on its own to prove that a failure carries no verifier out of the server.
    /// </summary>
    internal const string AlterRoleSql = """
        DO $$
        BEGIN
            EXECUTE format('ALTER ROLE %I PASSWORD %L',
                           current_setting('platform.app_role_name'),
                           current_setting('platform.app_role_verifier'));
        EXCEPTION WHEN OTHERS OR query_canceled THEN
            -- A fresh error: no CONTEXT quoting the ALTER ROLE statement, in any log format or client field.
            RAISE EXCEPTION USING ERRCODE = SQLSTATE, MESSAGE = SQLERRM;
        END
        $$
        """;

    public static Task SetAsync(NpgsqlDataSource ownerDataSource, string password, CancellationToken cancellationToken) =>
        SetAsync(ownerDataSource, password, "platform_app", cancellationToken);

    /// <summary>
    /// Sets the password of the admin host's login role (backoffice_app, V030), the same way. A method of its own rather
    /// than a public role parameter so the public API stays role-scoped: a caller cannot aim it at an arbitrary role.
    /// </summary>
    public static Task SetBackofficeAppAsync(NpgsqlDataSource ownerDataSource, string password, CancellationToken cancellationToken) =>
        SetAsync(ownerDataSource, password, "backoffice_app", cancellationToken);

    /// <summary>
    /// Sets the password of the live monitor's read-only login role (live_monitor_reader, V355) the same way — or, with no
    /// password configured, clears it (<c>PASSWORD NULL</c>): the role then cannot log in at all. Optional, unlike the two above:
    /// nothing but the monitor's database-read mode needs the role (docs/THIET-KE-LIVE.md §4.7 (a)), and a deploy without the
    /// value must not leave a password the operator meant to withdraw.
    /// </summary>
    public static Task SetLiveMonitorReaderAsync(NpgsqlDataSource ownerDataSource, string? password, CancellationToken cancellationToken) =>
        string.IsNullOrEmpty(password)
            ? ClearAsync(ownerDataSource, "live_monitor_reader", cancellationToken)
            : SetAsync(ownerDataSource, password, "live_monitor_reader", cancellationToken);

    /// <summary>
    /// Removes a role's password: no verifier, nothing to keep out of a log. The role is a parameter only so that tests can aim it
    /// at a role of their own; its name is quoted server-side (<c>format('%I')</c>), never concatenated here.
    /// </summary>
    internal static async Task ClearAsync(NpgsqlDataSource ownerDataSource, string role, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ownerDataSource);
        await using var connection = await ownerDataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var stash = new NpgsqlCommand("SELECT set_config('platform.cleared_role_name', $1, true)", connection, transaction))
        {
            stash.Parameters.Add(new NpgsqlParameter { Value = role });
            await stash.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var clear = new NpgsqlCommand(ClearRoleSql, connection, transaction))
        {
            await clear.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private const string ClearRoleSql = """
        DO $$
        BEGIN
            EXECUTE format('ALTER ROLE %I PASSWORD NULL', current_setting('platform.cleared_role_name'));
        END
        $$
        """;

    /// <summary>The role is a parameter only so that tests can make ALTER ROLE fail.</summary>
    internal static async Task SetAsync(
        NpgsqlDataSource ownerDataSource, string password, string role, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ownerDataSource);
        var verifier = ScramSha256Verifier(password);

        await using var connection = await ownerDataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using (var quiet = new NpgsqlCommand(
            """
            SET LOCAL log_min_messages = 'panic';
            SET LOCAL log_min_duration_statement = -1;
            SET LOCAL log_statement = 'none';
            SET LOCAL log_min_error_statement = 'panic';
            SET LOCAL log_error_verbosity = 'terse';
            SET LOCAL log_parameter_max_length = 0;
            SET LOCAL log_parameter_max_length_on_error = 0;
            SET LOCAL pg_stat_statements.track = 'none';
            SET LOCAL auto_explain.log_min_duration = -1;
            SET LOCAL lock_timeout = '10s';
            """,
            connection,
            transaction))
        {
            await quiet.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var stash = new NpgsqlCommand(
            "SELECT set_config('platform.app_role_verifier', $1, true), set_config('platform.app_role_name', $2, true)",
            connection,
            transaction))
        {
            stash.Parameters.Add(new NpgsqlParameter { Value = verifier });
            stash.Parameters.Add(new NpgsqlParameter { Value = role });
            await stash.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var alter = new NpgsqlCommand(AlterRoleSql, connection, transaction))
        {
            try
            {
                await alter.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Any failure — a server error, or a cancellation wrapping one: only a SQLSTATE and a message leave
                // here, never the exception itself, whose Where/ToString()/Data could quote the verifier.
                var reason = ex is PostgresException pg ? $"{pg.SqlState} {pg.MessageText}" : ex.GetType().Name;
                throw new InvalidOperationException($"Setting the password of role '{role}' failed: {reason}");
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// SCRAM-SHA-256 verifier in PostgreSQL's storage format (RFC 5802 / RFC 7677):
    /// <c>SCRAM-SHA-256$&lt;iterations&gt;:&lt;salt&gt;$&lt;StoredKey&gt;:&lt;ServerKey&gt;</c>.
    /// </summary>
    public static string ScramSha256Verifier(string password, byte[]? salt = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);

        // SASLprep is not implemented: printable ASCII without spaces is exactly the set where it is the identity.
        if (password.Any(c => c is < '!' or > '~'))
        {
            throw new ArgumentException("The runtime role password must be printable ASCII without spaces.", nameof(password));
        }

        salt ??= RandomNumberGenerator.GetBytes(16);
        var saltedPassword = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.ASCII.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, 32);
        var clientKey = HMACSHA256.HashData(saltedPassword, "Client Key"u8);
        var storedKey = SHA256.HashData(clientKey);
        var serverKey = HMACSHA256.HashData(saltedPassword, "Server Key"u8);

        return $"SCRAM-SHA-256${Iterations}:{Convert.ToBase64String(salt)}${Convert.ToBase64String(storedKey)}:{Convert.ToBase64String(serverKey)}";
    }
}
