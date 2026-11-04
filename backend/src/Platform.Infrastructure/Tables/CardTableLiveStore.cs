using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Tables;

/// <summary>
/// What a game host writes for the admin's live view of its tables (docs/THIET-KE-ADMIN-GAME-BAI.md §7, V211): which of its
/// tables the admin's page watches now, and the round in play at each, as its record so far (every hand of it — the owner chose
/// to see them). Rows are written only for a watched table and deleted once nobody watches it or no round plays there.
/// </summary>
public sealed class CardTableLiveStore(NpgsqlDataSource dataSource)
{
    /// <summary>A watch older than this has ended: the admin's page asks again every few seconds while it is open.</summary>
    public static readonly TimeSpan WatchLasts = TimeSpan.FromSeconds(15);

    /// <summary>Those of <paramref name="tables"/> the admin's page watches now (on the database's clock).</summary>
    public async Task<IReadOnlyList<long>> WatchedAsync(long[] tables, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tables);
        if (tables.Length == 0)
        {
            return [];
        }

        await using var command = dataSource.CreateCommand(
            "SELECT w.table_id FROM game.card_table_watch AS w WHERE w.table_id = ANY($1) AND w.asked_at > clock_timestamp() - $2");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = tables });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Interval, Value = WatchLasts });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var watched = new List<long>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            watched.Add(reader.GetInt64(0));
        }

        return watched;
    }

    /// <summary>The round in play at a watched table, as its record so far: one row a table, replaced at each write.</summary>
    public async Task WriteAsync(long tableId, long roundId, short recordFormat, ReadOnlyMemory<byte> record, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            INSERT INTO game.card_table_live AS l (table_id, round_id, written_at, record_format, record)
            VALUES ($1, $2, clock_timestamp(), $3, $4)
            ON CONFLICT (table_id) DO UPDATE
                SET round_id = excluded.round_id, written_at = excluded.written_at, record_format = excluded.record_format, record = excluded.record
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = tableId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = recordFormat });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = record.ToArray() });
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Deletes the live rows of <paramref name="tables"/> but <paramref name="keep"/> — this host's tables it did not write
    /// now (nobody watches, or no round plays) — and those of every table that is no longer open, whoever wrote them.
    /// </summary>
    public async Task<int> ClearAsync(long[] tables, long[] keep, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tables);
        ArgumentNullException.ThrowIfNull(keep);
        await using var command = dataSource.CreateCommand(
            """
            DELETE FROM game.card_table_live AS l
             WHERE (l.table_id = ANY($1) AND NOT l.table_id = ANY($2))
                OR NOT EXISTS (SELECT 1 FROM game.card_table AS t WHERE t.id = l.table_id AND t.status = 1)
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = tables });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = keep });
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
