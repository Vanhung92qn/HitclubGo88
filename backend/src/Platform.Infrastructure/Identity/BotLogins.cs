using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;

namespace Platform.Infrastructure.Identity;

/// <summary>
/// Keeps bots' logins in use and alive (P7, 2026-10-13). A login ends after <see cref="LoginPolicy.IdleLimit"/> unused and
/// <see cref="LoginPolicy.LoginLifetime"/> after it opened; a person signs in again, a bot never does — so without this,
/// every bot's bets are refused as "session ended" on its login's 30th day. The database function
/// <c>identity.keep_bot_logins</c> (V018) moves the two times forward for logins of bots (kind 2) and of nothing else.
/// </summary>
public static class BotLogins
{
    /// <summary>
    /// Keeps the live (not revoked) logins of the bots among <paramref name="bots"/> in use at <paramref name="now"/> and alive
    /// for a whole <see cref="LoginPolicy.LoginLifetime"/> from it; a bot login that had expired lives again. Returns how many
    /// logins were kept; a person among <paramref name="bots"/> is left as is.
    /// </summary>
    public static async Task<int> KeepAsync(
        NpgsqlDataSource dataSource, IReadOnlyCollection<long> bots, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(bots);
        if (bots.Count == 0)
        {
            return 0;
        }

        await using var command = dataSource.CreateCommand("SELECT identity.keep_bot_logins($1, $2, $3)");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = bots.ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = now.ToUniversalTime() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Interval, Value = LoginPolicy.LoginLifetime });
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
    }
}
