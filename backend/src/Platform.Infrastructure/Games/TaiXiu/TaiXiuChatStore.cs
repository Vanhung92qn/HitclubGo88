using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Games.TaiXiu;

/// <summary>A Tài Xỉu game's chat in game.chat_message (V007): the lines of <paramref name="gameId"/>, its room alone.</summary>
public sealed class TaiXiuChatStore(NpgsqlDataSource dataSource, short gameId) : ITaiXiuChat
{
    public async Task PostAsync(long playerId, string body, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(body);
        await using var command = dataSource.CreateCommand("INSERT INTO game.chat_message (game_id, player_id, body) VALUES ($1, $2, $3)");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = body });
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<ChatRead> ReadNewestAsync(int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        // Names are joined now, never copied (T13): a renamed player's old lines show the new name. The clock is a row of
        // its own: there is one to carry it when the chat is empty.
        await using var command = dataSource.CreateCommand(
            """
            SELECT clock.at, line.id, line.player_id, line.display_name, line.body, line.created_at
              FROM (SELECT clock_timestamp() AS at) AS clock
              LEFT JOIN LATERAL (
                    SELECT m.id, m.player_id, p.display_name, m.body, m.created_at
                      FROM game.chat_message AS m
                      JOIN identity.player AS p ON p.id = m.player_id
                     WHERE m.game_id = $1
                     ORDER BY m.id DESC
                     LIMIT $2) AS line ON true
             ORDER BY line.id
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = count });
        var (lines, seenAt, _) = await ReadAsync(command, counted: false, cancellationToken).ConfigureAwait(false);
        return new ChatRead(lines, seenAt, 0);
    }

    public async Task<ChatRead> ReadUnseenAsync(long after, IReadOnlyList<long> seen, int limit, bool newest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(seen);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        await using var command = dataSource.CreateCommand(newest ? UnseenNewest : UnseenOldest);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = after });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = seen as long[] ?? [.. seen] });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = limit });
        var (lines, seenAt, unseen) = await ReadAsync(command, counted: true, cancellationToken).ConfigureAwait(false);
        return new ChatRead(lines, seenAt, checked((int)Math.Max(0, unseen - lines.Count)));
    }

    // The lines not seen above an id. The page is cut before the names are joined; the count of everything unseen is one
    // scan of the same index range, without them. Two statements for the two orders: an ORDER BY takes no parameter.
    private const string UnseenFrom =
        """
        SELECT clock.at, line.id, line.player_id, p.display_name, line.body, line.created_at,
               (SELECT count(*) FROM game.chat_message AS m WHERE m.game_id = $1 AND m.id > $2 AND m.id <> ALL ($3))
          FROM (SELECT clock_timestamp() AS at) AS clock
          LEFT JOIN LATERAL (
                SELECT m.id, m.player_id, m.body, m.created_at
                  FROM game.chat_message AS m
                 WHERE m.game_id = $1 AND m.id > $2 AND m.id <> ALL ($3)
                 ORDER BY m.id
        """;

    private const string UnseenPage =
        """
         LIMIT $4) AS line ON true
          LEFT JOIN identity.player AS p ON p.id = line.player_id
         ORDER BY line.id
        """;

    private const string UnseenOldest = UnseenFrom + " ASC" + UnseenPage;
    private const string UnseenNewest = UnseenFrom + " DESC" + UnseenPage;

    /// <summary>The rows of either read: the clock first, then a line's columns — null on the one row of an empty answer.</summary>
    private static async Task<(List<ChatLineRecord> Lines, DateTimeOffset SeenAt, long Unseen)> ReadAsync(
        NpgsqlCommand command, bool counted, CancellationToken cancellationToken)
    {
        var lines = new List<ChatLineRecord>();
        var seenAt = default(DateTimeOffset);
        var unseen = 0L;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            seenAt = reader.GetFieldValue<DateTimeOffset>(0);
            if (counted)
            {
                unseen = reader.GetInt64(6);
            }

            if (!await reader.IsDBNullAsync(1, cancellationToken).ConfigureAwait(false))
            {
                lines.Add(new ChatLineRecord(
                    reader.GetInt64(1), reader.GetInt64(2), reader.GetString(3), reader.GetString(4), reader.GetFieldValue<DateTimeOffset>(5)));
            }
        }

        return (lines, seenAt, unseen);
    }
}
