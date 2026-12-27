using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Live.Chat;

/// <summary>What a line of a live room is.</summary>
public enum LivestreamChatKind : short
{
    /// <summary>A player's line, kept (V386).</summary>
    Line = 1,

    /// <summary>A tip, kept — written in the tip's own transaction (LiveTipStore); its money is the tip's.</summary>
    Tip = 2,

    /// <summary>A line of the host's own (a lane's bot): told from its memory to its sockets, never kept.</summary>
    Told = 3,

    /// <summary>The room's own word, nobody's: told from the host's memory as <see cref="Told"/>, without a name.</summary>
    Notice = 4,
}

/// <summary>
/// One line of a live game's room as the pages show it (docs/THIET-KE-LIVE.md §6.6): who said it, what, and when. A tip's line carries
/// the tip's amount and dealer, read from its tip (game.live_tip). <see cref="Id"/> is null for a line the host told from its memory.
/// </summary>
public sealed record LivestreamChatLine(
    long? Id,
    short GameId,
    LivestreamChatKind Kind,
    string SenderName,
    string? Text,
    long? TipAmount,
    string? DealerName,
    DateTimeOffset At)
{
    /// <summary>
    /// Where a line of the host's own comes from — its host, process and running number (docs/THIET-KE-QUAN-LY-BOT.md §7.2) — so the
    /// room's tail kept across a deploy holds it once whichever hosts write it; null for a player's line (it is in game.live_chat). Not
    /// <see cref="Id"/>: that is the database's id, the pump's cursor.
    /// </summary>
    public string? Origin { get; init; }

    /// <summary>
    /// The player who said it or tipped (game.live_chat.player_id); null for a line of the host's own, a bot's. A page whose wire tells it
    /// marks its own lines by it (the generation-B chat's <c>memberId</c>, step C5b of docs/cong/THIET-KE-C5-DOI-B.md §2.8).
    /// </summary>
    public long? PlayerId { get; init; }
}

/// <summary>A read of the lines after a cursor: the lines, and the database's clock when it read them.</summary>
public sealed record LivestreamChatRead(IReadOnlyList<LivestreamChatLine> Lines, DateTimeOffset SeenAt);

/// <summary>
/// The live tables' own chat in the database (V386): a room a game, its players' lines and its tips, seven days kept. No money: a tip's
/// line points at its tip. Read by every host after its cursor, and by a page that comes, its room's newest lines.
/// </summary>
public sealed class LivestreamChatStore(NpgsqlDataSource dataSource)
{
    /// <summary>The longest line kept (V386): a room's own rule is never above it.</summary>
    public const int MostText = 200;

    /// <summary>How long a line is kept: then the worker's sweep deletes it (the owner, 2026-11-13).</summary>
    public static readonly TimeSpan Kept = TimeSpan.FromDays(7);

    private static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    // A tip's line reads its amount and dealer from its tip; a player's line has neither. Its player last: who it is, never shown.
    private const string Columns = "c.id, c.game_id, c.kind, c.sender_name, c.text, t.amount, t.dealer_name, c.said_at, c.player_id";

    private const string Joined = "FROM game.live_chat AS c LEFT JOIN game.live_tip AS t ON t.id = c.tip_id";

    /// <summary>Keeps a player's line in its game's room; its id.</summary>
    public async Task<long> SayAsync(short gameId, long playerId, string senderName, string text, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "INSERT INTO game.live_chat (game_id, kind, player_id, sender_name, text) VALUES ($1, 1, $2, $3, $4) RETURNING id",
            QuickStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Text(senderName));
        command.Parameters.Add(Text(text));
        return (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>The newest line's id, or 0: where a host that just began reads on from (what came before is history).</summary>
    public async Task<long> NewestIdAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT coalesce(max(id), 0) FROM game.live_chat", QuickStatement);
        return (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>
    /// The lines of every room above <paramref name="after"/> but those in <paramref name="seen"/>, by id, at most <paramref name="limit"/>:
    /// a line becomes visible when its transaction commits, not in the order of the ids (a tip's line commits with its tip), so a reader
    /// keeps looking under what it read (LiveChat.LateCommits of Tài Xỉu, the same way).
    /// </summary>
    public async Task<LivestreamChatRead> ReadAfterAsync(long after, IReadOnlyList<long> seen, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(seen);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT clock.at, line.*
              FROM (SELECT clock_timestamp() AS at) AS clock
              LEFT JOIN LATERAL (SELECT {Columns} {Joined}
                                  WHERE c.id > $1 AND c.id <> ALL ($2)
                                  ORDER BY c.id
                                  LIMIT $3) AS line ON true
             ORDER BY line.id
            """,
            QuickStatement);
        command.Parameters.Add(Bigint(after));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = seen as long[] ?? [.. seen] });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = limit });
        var lines = new List<LivestreamChatLine>();
        DateTimeOffset seenAt = default;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            seenAt = reader.GetFieldValue<DateTimeOffset>(0);
            if (!reader.IsDBNull(1))
            {
                lines.Add(LineOf(reader, 1));
            }
        }

        return new LivestreamChatRead(lines, seenAt);
    }

    /// <summary>A room's newest <paramref name="count"/> kept lines, oldest first: its history.</summary>
    public async Task<IReadOnlyList<LivestreamChatLine>> ReadRecentAsync(short gameId, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        await using var command = dataSource.CreateCommand(
            $"SELECT * FROM (SELECT {Columns} {Joined} WHERE c.game_id = $1 ORDER BY c.id DESC LIMIT $2) AS newest ORDER BY newest.id",
            QuickStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = count });
        var lines = new List<LivestreamChatLine>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            lines.Add(LineOf(reader, 0));
        }

        return lines;
    }

    /// <summary>Deletes the lines said before <paramref name="before"/>: how many.</summary>
    public async Task<int> SweepAsync(DateTimeOffset before, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("DELETE FROM game.live_chat WHERE said_at < $1", TimeSpan.FromSeconds(30));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = before });
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static LivestreamChatLine LineOf(NpgsqlDataReader reader, int at) => new(
        reader.GetInt64(at),
        reader.GetInt16(at + 1),
        (LivestreamChatKind)reader.GetInt16(at + 2),
        reader.GetString(at + 3),
        reader.IsDBNull(at + 4) ? null : reader.GetString(at + 4),
        reader.IsDBNull(at + 5) ? null : reader.GetInt64(at + 5),
        reader.IsDBNull(at + 6) ? null : reader.GetString(at + 6),
        reader.GetFieldValue<DateTimeOffset>(at + 7))
    {
        PlayerId = reader.GetInt64(at + 8),
    };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };
}
