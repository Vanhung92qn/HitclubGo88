using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;

namespace Platform.Infrastructure.Identity;

/// <summary>
/// Hourly: deletes access tokens a day after they expired, the remaining credentials of logins that ended a week ago,
/// and logins themselves half a year after they ended (kept that long for support: who signed in from where); image captchas an
/// hour after they expired (<see cref="CaptchaPolicy.Retention"/>). Players are never deleted.
/// </summary>
public sealed partial class IdentityHousekeeping(NpgsqlDataSource dataSource, TimeProvider time, ILogger<IdentityHousekeeping> logger)
    : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    public static readonly TimeSpan ExpiredAccessTokenRetention = TimeSpan.FromDays(1);
    public static readonly TimeSpan EndedLoginCredentialRetention = TimeSpan.FromDays(7);
    public static readonly TimeSpan EndedLoginRetention = TimeSpan.FromDays(180);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, time);
        do
        {
            try
            {
                var swept = await SweepAsync(stoppingToken).ConfigureAwait(false);
                Log.Swept(logger, swept.AccessTokens, swept.RefreshTokens, swept.Signatures, swept.Logins, swept.Captchas);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Housekeeping only (no money, no live credential): reported, and tried again at the next tick.
                Log.SweepFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    /// <summary>One sweep, in one transaction. A login has ended when it was revoked, expired, or went idle.</summary>
    public async Task<SweepResult> SweepAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var batch = new NpgsqlBatch(connection, transaction)
        {
            BatchCommands =
            {
                Delete("DELETE FROM identity.access_token WHERE expires_at < $1", now - ExpiredAccessTokenRetention),
                Delete(
                    """
                    DELETE FROM identity.refresh_token AS rt
                     USING identity.login AS l
                     WHERE rt.login_id = l.id AND (l.revoked_at < $1 OR l.expires_at < $1 OR l.last_used_at < $2)
                    """,
                    now - EndedLoginCredentialRetention,
                    now - LoginPolicy.IdleLimit - EndedLoginCredentialRetention),
                Delete(
                    """
                    DELETE FROM identity.socket_signature AS s
                     USING identity.login AS l
                     WHERE s.login_id = l.id AND (l.revoked_at < $1 OR l.expires_at < $1 OR l.last_used_at < $2)
                    """,
                    now - EndedLoginCredentialRetention,
                    now - LoginPolicy.IdleLimit - EndedLoginCredentialRetention),
                Delete(
                    """
                    DELETE FROM identity.login AS l
                     WHERE (l.revoked_at < $1 OR l.expires_at < $1 OR l.last_used_at < $2)
                       AND NOT EXISTS (SELECT 1 FROM identity.access_token AS a WHERE a.login_id = l.id)
                       AND NOT EXISTS (SELECT 1 FROM identity.refresh_token AS rt WHERE rt.login_id = l.id)
                       AND NOT EXISTS (SELECT 1 FROM identity.socket_signature AS s WHERE s.login_id = l.id)
                    """,
                    now - EndedLoginRetention,
                    now - LoginPolicy.IdleLimit - EndedLoginRetention),
                Delete("DELETE FROM identity.captcha WHERE expires_at < $1", now - CaptchaPolicy.Retention),
            },
        };

        await batch.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        var commands = batch.BatchCommands;
        return new SweepResult(
            commands[0].RecordsAffected,
            commands[1].RecordsAffected,
            commands[2].RecordsAffected,
            commands[3].RecordsAffected,
            commands[4].RecordsAffected);
    }

    private static NpgsqlBatchCommand Delete(string sql, params DateTimeOffset[] cutoffs)
    {
        var command = new NpgsqlBatchCommand(sql);
        foreach (var cutoff in cutoffs)
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = cutoff });
        }

        return command;
    }

    public sealed record SweepResult(long AccessTokens, long RefreshTokens, long Signatures, long Logins, long Captchas);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "Identity housekeeping deleted {AccessTokens} access tokens, {RefreshTokens} refresh tokens, {Signatures} signatures, {Logins} logins, {Captchas} captchas")]
        public static partial void Swept(ILogger logger, long accessTokens, long refreshTokens, long signatures, long logins, long captchas);

        [LoggerMessage(Level = LogLevel.Error, Message = "Identity housekeeping failed; retrying at the next tick")]
        public static partial void SweepFailed(ILogger logger, Exception exception);
    }
}
