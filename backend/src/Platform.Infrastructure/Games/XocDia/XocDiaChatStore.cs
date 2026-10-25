using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.XocDia;

/// <summary>A chat line as the narrator tells it: its number, its room, its writer, its words, and when the database stamped it.</summary>
public sealed record XocDiaChatLine(long Id, short Room, long PlayerId, string Body, DateTimeOffset WrittenAt);

/// <summary>One read of the chat: the lines found, oldest first; the database's clock when it read them; its newest line's number.</summary>
public sealed record XocDiaChatRead(IReadOnlyList<XocDiaChatLine> Lines, DateTimeOffset SeenAt, long Newest);

/// <summary>A Xóc Đĩa version's chat in game.xocdia_chat (V025, its game since V027): written by the room's command, told by every host's narrator.</summary>
public interface IXocDiaChat
{
    /// <summary>The version whose lines these are: the lines' game_id (V027).</summary>
    short GameId { get; }

    /// <summary>Writes a line of <paramref name="playerId"/> in <paramref name="room"/>: 1 to 200 characters, as typed.</summary>
    Task PostAsync(short room, long playerId, string body, CancellationToken cancellationToken);

    /// <summary>The game's newest line's number (0 for none): where a narrator that starts begins, telling nothing written before it.</summary>
    Task<long> ReadNewestIdAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The lines of every room of the game a narrator has not read: those with a number above <paramref name="after"/> that are not among
    /// <paramref name="seen"/> — a line becomes visible when its INSERT commits, not in the order of the numbers, so one may
    /// appear below lines already read (Tài Xỉu's ITaiXiuChat.ReadUnseenAsync). The oldest <paramref name="limit"/> of them.
    /// </summary>
    Task<XocDiaChatRead> ReadUnseenAsync(long after, IReadOnlyList<long> seen, int limit, CancellationToken cancellationToken);
}

/// <summary>
/// Xóc Đĩa's chat, as Tài Xỉu's (TaiXiuChatStore) but a line per room: the runtime role writes a line once — its game, its
/// room, its writer, its words — and the database stamps it. No name is read: the client finds a line's writer by its uid.
/// The store is one version's (<paramref name="gameId"/>): every statement names its game, so it never writes, reads or counts
/// a line of the family's other version — room 0 of game 9 is not room 0 of game 14.
/// </summary>
/// <param name="gameId">The version's gid: the lines' game_id.</param>
public sealed class XocDiaChatStore(NpgsqlDataSource dataSource, short gameId) : IXocDiaChat
{
    /// <summary>One statement of the narrator's or of a writer's request: one row, or a page by its key.</summary>
    private static readonly TimeSpan Quick = TimeSpan.FromSeconds(2);

    public short GameId { get; } = gameId > 0 ? gameId : throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "A game id is positive.");

    // The clock and the newest number are a row of their own: there is one to carry them when nothing is unread. The newest
    // is the last entry of the game's part of ix_xocdia_chat_game (V027); the page is a range of it.
    private const string Unseen =
        """
        SELECT clock.at, newest.id, line.id, line.room, line.player_id, line.body, line.created_at
          FROM (SELECT clock_timestamp() AS at) AS clock
         CROSS JOIN (SELECT coalesce(max(c.id), 0) AS id FROM game.xocdia_chat AS c WHERE c.game_id = $4) AS newest
          LEFT JOIN LATERAL (
                SELECT c.id, c.room, c.player_id, c.body, c.created_at
                  FROM game.xocdia_chat AS c
                 WHERE c.game_id = $4 AND c.id > $1 AND c.id <> ALL ($2)
                 ORDER BY c.id
                 LIMIT $3) AS line ON true
         ORDER BY line.id
        """;

    public async Task PostAsync(short room, long playerId, string body, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(body);
        await using var command = dataSource.CreateCommand("INSERT INTO game.xocdia_chat (game_id, room, player_id, body) VALUES ($1, $2, $3, $4)", Quick);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = GameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = room });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = body });
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<long> ReadNewestIdAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT coalesce(max(c.id), 0) FROM game.xocdia_chat AS c WHERE c.game_id = $1", Quick);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = GameId });
        return (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    public async Task<XocDiaChatRead> ReadUnseenAsync(long after, IReadOnlyList<long> seen, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(seen);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        await using var command = dataSource.CreateCommand(Unseen, Quick);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = after });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = seen as long[] ?? [.. seen] });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = limit });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = GameId });
        var lines = new List<XocDiaChatLine>();
        var seenAt = default(DateTimeOffset);
        var newest = 0L;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            seenAt = reader.GetFieldValue<DateTimeOffset>(0);
            newest = reader.GetInt64(1);
            if (!await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false))
            {
                lines.Add(new XocDiaChatLine(
                    reader.GetInt64(2), reader.GetInt16(3), reader.GetInt64(4), reader.GetString(5), reader.GetFieldValue<DateTimeOffset>(6)));
            }
        }

        return new XocDiaChatRead(lines, seenAt, newest);
    }
}
