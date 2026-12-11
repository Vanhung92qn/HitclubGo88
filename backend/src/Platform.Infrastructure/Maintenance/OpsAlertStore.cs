using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Maintenance;

/// <summary>What one message to the operations chat was for (report.ops_alert_message.purpose).</summary>
public enum OpsMessagePurpose : short
{
    Alerts = 1,
    Test = 2,
    Bound = 3,
}

/// <summary>A message delivered to the operations chat, as the log of messages keeps it: the alerts' keys when it told alerts.</summary>
public sealed record OpsSentMessage(OpsMessagePurpose Purpose, bool Loud, IReadOnlyList<string> Keys, string Body);

/// <summary>
/// The alerts' state between rounds (report.ops_alert, V556) and the log of what was delivered (report.ops_alert_message, kept
/// <see cref="MessagesKept"/>). Written by one worker at a time — the holder of the operations bot's lock.
/// </summary>
public sealed class OpsAlertStore(NpgsqlDataSource dataSource)
{
    /// <summary>The log of messages keeps a month.</summary>
    public static readonly TimeSpan MessagesKept = TimeSpan.FromDays(30);

    public async Task<IReadOnlyList<OpsAlertState>> ReadAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT a.key, a.source, a.kind, a.subject, a.level, a.words, a.first_seen_at, a.last_seen_at, a.seen_streak, a.absent_streak,
                   a.announced_level, a.announced_at
              FROM report.ops_alert AS a
             ORDER BY a.key
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var states = new List<OpsAlertState>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            states.Add(new OpsAlertState(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                (AlertLevel)reader.GetInt16(4),
                reader.GetString(5),
                reader.GetFieldValue<DateTimeOffset>(6),
                reader.GetFieldValue<DateTimeOffset>(7),
                reader.GetInt32(8),
                reader.GetInt32(9),
                reader.IsDBNull(10) ? null : (AlertLevel)reader.GetInt16(10),
                reader.IsDBNull(11) ? null : reader.GetFieldValue<DateTimeOffset>(11)));
        }

        return states;
    }

    /// <summary>How many messages of alerts were delivered in the last <paramref name="span"/> (the database's clock).</summary>
    public async Task<int> AlertMessagesWithinAsync(TimeSpan span, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT count(*)::integer FROM report.ops_alert_message AS m WHERE m.purpose = 1 AND m.sent_at > clock_timestamp() - $1");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Interval, Value = span });
        return (int)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>
    /// A round's end, in one transaction: the alerts' state becomes <paramref name="states"/> (a key not among them is gone), the message
    /// the round delivered is logged, and the log's messages older than <see cref="MessagesKept"/> go.
    /// </summary>
    public async Task SaveRoundAsync(IReadOnlyList<OpsAlertState> states, OpsSentMessage? message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(states);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using (var gone = new NpgsqlCommand("DELETE FROM report.ops_alert WHERE NOT (key = ANY ($1))", connection, transaction))
        {
            gone.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = states.Select(s => s.Key).ToArray() });
            await gone.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (states.Count > 0)
        {
            await using var upsert = new NpgsqlCommand(
                """
                INSERT INTO report.ops_alert AS a
                       (key, source, kind, subject, level, words, first_seen_at, last_seen_at, seen_streak, absent_streak, announced_level, announced_at)
                SELECT * FROM unnest($1::text[], $2::text[], $3::text[], $4::text[], $5::smallint[], $6::text[], $7::timestamptz[], $8::timestamptz[],
                                     $9::integer[], $10::integer[], $11::smallint[], $12::timestamptz[])
                ON CONFLICT (key) DO UPDATE
                   SET source = excluded.source, kind = excluded.kind, subject = excluded.subject, level = excluded.level, words = excluded.words,
                       first_seen_at = excluded.first_seen_at, last_seen_at = excluded.last_seen_at, seen_streak = excluded.seen_streak,
                       absent_streak = excluded.absent_streak, announced_level = excluded.announced_level, announced_at = excluded.announced_at
                """, connection, transaction);
            upsert.Parameters.Add(Array(NpgsqlDbType.Text, states.Select(s => s.Key).ToArray()));
            upsert.Parameters.Add(Array(NpgsqlDbType.Text, states.Select(s => s.Source).ToArray()));
            upsert.Parameters.Add(Array(NpgsqlDbType.Text, states.Select(s => s.Kind).ToArray()));
            upsert.Parameters.Add(Array(NpgsqlDbType.Text, states.Select(s => s.Subject).ToArray()));
            upsert.Parameters.Add(Array(NpgsqlDbType.Smallint, states.Select(s => (short)s.Level).ToArray()));
            upsert.Parameters.Add(Array(NpgsqlDbType.Text, states.Select(s => s.Words).ToArray()));
            upsert.Parameters.Add(Array(NpgsqlDbType.TimestampTz, states.Select(s => s.FirstSeenAt.ToUniversalTime()).ToArray()));
            upsert.Parameters.Add(Array(NpgsqlDbType.TimestampTz, states.Select(s => s.LastSeenAt.ToUniversalTime()).ToArray()));
            upsert.Parameters.Add(Array(NpgsqlDbType.Integer, states.Select(s => s.SeenStreak).ToArray()));
            upsert.Parameters.Add(Array(NpgsqlDbType.Integer, states.Select(s => s.AbsentStreak).ToArray()));
            upsert.Parameters.Add(Array(NpgsqlDbType.Smallint, states.Select(s => s.AnnouncedLevel is { } level ? (short?)level : null).ToArray()));
            upsert.Parameters.Add(Array(NpgsqlDbType.TimestampTz, states.Select(s => s.AnnouncedAt?.ToUniversalTime()).ToArray()));
            await upsert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (message is not null)
        {
            await InsertMessageAsync(connection, transaction, message, cancellationToken).ConfigureAwait(false);
        }

        await using (var old = new NpgsqlCommand("DELETE FROM report.ops_alert_message WHERE sent_at < clock_timestamp() - $1", connection, transaction))
        {
            old.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Interval, Value = MessagesKept });
            await old.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Logs a message that is not a round's (a test, a binding's confirmation).</summary>
    public async Task LogAsync(OpsSentMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await InsertMessageAsync(connection, null, message, cancellationToken).ConfigureAwait(false);
    }

    private static async Task InsertMessageAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, OpsSentMessage message, CancellationToken cancellationToken)
    {
        await using var insert = new NpgsqlCommand(
            "INSERT INTO report.ops_alert_message (sent_at, purpose, loud, keys, body) VALUES (clock_timestamp(), $1, $2, $3, $4)", connection, transaction);
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)message.Purpose });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = message.Loud });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = message.Keys.ToArray() });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = message.Body });
        await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static NpgsqlParameter Array<T>(NpgsqlDbType type, T[] values) => new() { NpgsqlDbType = NpgsqlDbType.Array | type, Value = values };
}
