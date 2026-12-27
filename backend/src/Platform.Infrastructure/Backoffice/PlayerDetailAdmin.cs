using System.Data;
using System.Text.Json.Nodes;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// The admin's player detail page, part A (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §2): everything the database knows of one player, read
/// as backoffice_app through V540's functions (admin_board_reader's), never a password hash. What a superadmin alone sees (the owner,
/// 2026-11-27, Q9): the number and the email in full, the addresses and the devices — anyone else reads the number and the email masked
/// and no address or device; the database hands them over, this class drops them.
/// </summary>
public sealed class PlayerDetailAdmin(NpgsqlDataSource dataSource, BusinessCalendar calendar, TimeProvider time)
{
    /// <summary>A page's default and most rows (the functions clamp to 200 too).</summary>
    public const int DefaultPage = 50;

    public const int MostPage = 200;

    /// <summary>The "this week" of the page: the business days from six before today to today.</summary>
    public const int WeekDays = 7;

    /// <summary>
    /// One snapshot of the player (REPEATABLE READ: a round that settles in between is not half seen): who it is, its money outside the
    /// rounds, where it sits, its nets of today and this week by game, its lifetime by game. Null: no such player.
    /// </summary>
    public async Task<JsonObject?> DetailAsync(long playerId, bool superadmin, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var today = calendar.BusinessDayOf(now);
        var dayStart = calendar.StartOf(today);
        var weekStart = calendar.StartOf(today.AddDays(-(WeekDays - 1)));

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);
        if (await ReadAsync(connection, transaction, "SELECT identity.admin_player_profile($1)", cancellationToken, Bigint(playerId)).ConfigureAwait(false)
            is not JsonObject profile)
        {
            return null;
        }

        var money = await ReadAsync(connection, transaction, "SELECT game.admin_player_money($1)", cancellationToken, Bigint(playerId)).ConfigureAwait(false);
        var seats = await ReadAsync(connection, transaction, "SELECT game.admin_player_seats($1)", cancellationToken, Bigint(playerId)).ConfigureAwait(false);
        var todayNets = await ReadAsync(connection, transaction, "SELECT game.admin_player_nets($1, $2)", cancellationToken, Bigint(playerId), Instant(dayStart))
            .ConfigureAwait(false);
        var weekNets = await ReadAsync(connection, transaction, "SELECT game.admin_player_nets($1, $2)", cancellationToken, Bigint(playerId), Instant(weekStart))
            .ConfigureAwait(false);
        var lifetime = await ReadAsync(connection, transaction, "SELECT game.admin_player_lifetime($1)", cancellationToken, Bigint(playerId))
            .ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        return new JsonObject
        {
            ["full"] = superadmin,
            ["at"] = now,
            ["profile"] = ShapeProfile(profile, superadmin, now),
            ["money"] = money,
            ["seats"] = seats,
            ["today"] = new JsonObject
            {
                ["from"] = dayStart,
                ["day"] = today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                ["nets"] = todayNets,
            },
            ["week"] = new JsonObject { ["from"] = weekStart, ["days"] = WeekDays, ["nets"] = weekNets },
            ["lifetime"] = lifetime,
        };
    }

    /// <summary>The player's logins, newest first, before a login id. The address and the device for a superadmin only.</summary>
    public async Task<JsonArray> LoginsAsync(long playerId, long? before, int limit, bool superadmin, CancellationToken cancellationToken)
    {
        var rows = await ReadPageAsync("SELECT identity.admin_player_logins($1, $2, $3)", playerId, before, limit, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        foreach (var row in rows.OfType<JsonObject>())
        {
            row["live"] = IsLive(row, profileStatus: null, now);
            if (!superadmin)
            {
                row["ip"] = null;
                row["userAgent"] = null;
                row["deviceId"] = null;
                row["platformId"] = null;
            }
        }

        return rows;
    }

    /// <summary>The main account's entries, newest first, before an account sequence number: amount, balance after, reference, game.</summary>
    public Task<JsonArray> StatementAsync(long playerId, long? before, int limit, CancellationToken cancellationToken) =>
        ReadPageAsync("SELECT game.admin_player_statement($1, $2, $3)", playerId, before, limit, cancellationToken);

    /// <summary>The mail in the player's box, newest first, before a mail id.</summary>
    public Task<JsonArray> MailAsync(long playerId, long? before, int limit, CancellationToken cancellationToken) =>
        ReadPageAsync("SELECT game.admin_player_mail($1, $2, $3)", playerId, before, limit, cancellationToken);

    /// <summary>The giftcodes the player took, newest first, before a use id (a superadmin's read: a code is coins).</summary>
    public Task<JsonArray> GiftcodesAsync(long playerId, long? before, int limit, CancellationToken cancellationToken) =>
        ReadPageAsync("SELECT game.admin_player_giftcodes($1, $2, $3)", playerId, before, limit, cancellationToken);

    /// <summary>
    /// The admins' acts on the player (audit.event, target <c>player:&lt;id&gt;</c>, V540's index), newest first, before an event id: who,
    /// what, the detail. The admin's own address for a superadmin only.
    /// </summary>
    public async Task<JsonArray> AuditAsync(long playerId, long? before, int limit, bool superadmin, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            """
            SELECT e.id, e.occurred_at, e.actor_user_id, u.username, e.action, e.detail::text, host(e.client_ip)
              FROM audit.event AS e
              LEFT JOIN backoffice.admin_user AS u ON u.id = e.actor_user_id
             WHERE e.target = $1 AND ($2 IS NULL OR e.id < $2)
             ORDER BY e.id DESC
             LIMIT $3
            """,
            connection);
        command.Parameters.Add(new NpgsqlParameter { Value = "player:" + playerId.ToString(System.Globalization.CultureInfo.InvariantCulture), NpgsqlDbType = NpgsqlDbType.Text });
        command.Parameters.Add(new NpgsqlParameter { Value = before.HasValue ? before.Value : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
        command.Parameters.Add(new NpgsqlParameter { Value = PageOf(limit), NpgsqlDbType = NpgsqlDbType.Integer });

        var rows = new JsonArray();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new JsonObject
            {
                ["id"] = reader.GetInt64(0),
                ["at"] = reader.GetFieldValue<DateTimeOffset>(1),
                ["actorId"] = reader.IsDBNull(2) ? null : reader.GetInt64(2),
                ["actor"] = reader.IsDBNull(3) ? null : reader.GetString(3),
                ["action"] = reader.GetString(4),
                ["detail"] = reader.IsDBNull(5) ? null : JsonNode.Parse(reader.GetString(5)),
                ["ip"] = superadmin && !reader.IsDBNull(6) ? reader.GetString(6) : null,
            });
        }

        return rows;
    }

    /// <summary>A page's size: the default when none is asked, clamped to [1, <see cref="MostPage"/>].</summary>
    public static int PageOf(int limit) => limit <= 0 ? DefaultPage : Math.Min(limit, MostPage);

    /// <summary>
    /// What the page shows of the profile: the number and the email masked and the address dropped unless <paramref name="superadmin"/>,
    /// and whether the newest login lives — by the one rule (LoginStateSql: active, not revoked, not expired, used within the idle limit),
    /// on the application's clock.
    /// </summary>
    internal static JsonObject ShapeProfile(JsonObject profile, bool superadmin, DateTimeOffset now)
    {
        if (profile["phone"] is JsonObject phone && phone["phone"]?.GetValue<string>() is { } number)
        {
            phone["phone"] = superadmin ? PhoneNumbers.Local(number) : PhoneNumbers.Masked(number);
        }

        // The generation-B number (V823) and the code open for it right now: a sandbox sends no SMS, so this is where the code can
        // be read when the player's inbox is not at hand. The code activates a number, so it is a superadmin's alone, as the number is.
        if (profile["phoneGenB"] is JsonObject activated)
        {
            if (activated["phone"]?.GetValue<string>() is { } mobile)
            {
                activated["phone"] = superadmin ? PhoneNumbers.Local(mobile) : PhoneNumbers.Masked(mobile);
            }

            if (activated["codePhone"]?.GetValue<string>() is { } asked)
            {
                activated["codePhone"] = superadmin ? PhoneNumbers.Local(asked) : PhoneNumbers.Masked(asked);
            }

            if (!superadmin)
            {
                activated["code"] = null;
            }
        }

        if (profile["email"] is JsonObject email && email["email"]?.GetValue<string>() is { } address)
        {
            email["email"] = superadmin ? address : EmailAddresses.Masked(address);
        }

        if (!superadmin)
        {
            profile["createdIp"] = null;
        }

        if (profile["login"] is JsonObject login)
        {
            login["live"] = IsLive(login, profile["status"]?.GetValue<short>(), now);
        }

        return profile;
    }

    /// <summary>Whether a login row lives at <paramref name="now"/>; a status other than active (when known) ends every login.</summary>
    internal static bool IsLive(JsonObject login, short? profileStatus, DateTimeOffset now) =>
        (profileStatus is null || LoginStateSql.IsActive(profileStatus.Value))
        && login["revokedAt"] is null
        && login["expiresAt"]?.GetValue<DateTimeOffset>() > now
        && login["lastUsedAt"]?.GetValue<DateTimeOffset>() > now - LoginPolicy.IdleLimit;

    private async Task<JsonArray> ReadPageAsync(string sql, long playerId, long? before, int limit, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var page = await ReadAsync(
                connection,
                null,
                sql,
                cancellationToken,
                Bigint(playerId),
                new NpgsqlParameter { Value = before.HasValue ? before.Value : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint },
                new NpgsqlParameter { Value = PageOf(limit), NpgsqlDbType = NpgsqlDbType.Integer })
            .ConfigureAwait(false);
        return page as JsonArray ?? [];
    }

    private static async Task<JsonNode?> ReadAsync(
        NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, CancellationToken cancellationToken, params NpgsqlParameter[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddRange(parameters);
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value is string json ? JsonNode.Parse(json) : null;
    }

    private static NpgsqlParameter Bigint(long value) => new() { Value = value, NpgsqlDbType = NpgsqlDbType.Bigint };

    private static NpgsqlParameter Instant(DateTimeOffset value) => new() { Value = value.ToUniversalTime(), NpgsqlDbType = NpgsqlDbType.TimestampTz };
}
