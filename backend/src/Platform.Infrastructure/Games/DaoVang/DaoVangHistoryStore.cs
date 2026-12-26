using Games.DaoVang;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.DaoVang;

/// <summary>
/// A line of the bet history: one session that ended (docs/cong/go88/HOP-DONG-DAO-VANG.md §10). An open session is no line — it
/// has no outcome yet, and the client's cell prints the factor or "BOM".
/// </summary>
/// <param name="Blown">It hit a bomb: the stake is lost.</param>
/// <param name="AutoTaken">The game took the money when the clock ran out.</param>
public sealed record DaoVangSessionLine(
    long SessionId,
    long Stake,
    int Mines,
    int Gold,
    long Paid,
    bool Blown,
    bool AutoTaken,
    DateTimeOffset StartedAt)
{
    /// <summary>What the session left the player with, less its stake.</summary>
    public long Net => Paid - Stake;

    /// <summary>The factor it ended at, in hundredths; 0 for a bomb, which the cell prints as "BOM".</summary>
    public long Factor => Blown || Gold == 0 ? 0 : Paytable.FactorOf(Mines, Gold);
}

/// <summary>A player's net winnings of Đào Vàng over a business day: the sessions that ended in it; always above 0.</summary>
public sealed record DaoVangDayWinner(long PlayerId, string DisplayName, long Net);

/// <summary>What the history and ranking popups read of Đào Vàng. 🔴 No unbroken rock is ever named here.</summary>
public sealed class DaoVangHistoryStore(NpgsqlDataSource dataSource)
{
    private static readonly TimeSpan Statement = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The player's sessions that ended, the newest first, and how many there are (<c>game_id=vgmn_230</c>). Both reads go
    /// through ix_daovang_session_player (player_id, id DESC, V880).
    /// </summary>
    public async Task<(IReadOnlyList<DaoVangSessionLine> Items, long Count)> ReadPlayerSessionsAsync(
        long playerId,
        int limit,
        int skip,
        CancellationToken cancellationToken)
    {
        long count;
        await using (var total = dataSource.CreateCommand(
            $"SELECT count(*) FROM game.daovang_session AS s WHERE s.player_id = $1 AND s.status <> {(short)SessionStatus.Open}", Statement))
        {
            total.Parameters.Add(Bigint(playerId));
            count = (long)(await total.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        var lines = new List<DaoVangSessionLine>(limit);
        await using var page = dataSource.CreateCommand(
            $"""
            SELECT s.id, s.stake, s.mines, s.gold, s.held, s.status, s.auto_taken, s.started_at
              FROM game.daovang_session AS s
             WHERE s.player_id = $1 AND s.status <> {(short)SessionStatus.Open}
             ORDER BY s.id DESC
             LIMIT $2 OFFSET $3
            """,
            Statement);
        page.Parameters.Add(Bigint(playerId));
        page.Parameters.Add(Integer(limit));
        page.Parameters.Add(Integer(skip));
        await using var reader = await page.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            lines.Add(new DaoVangSessionLine(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetInt16(2),
                reader.GetInt16(3),
                reader.GetInt64(4),
                (SessionStatus)reader.GetInt16(5) == SessionStatus.Blown,
                reader.GetBoolean(6),
                reader.GetFieldValue<DateTimeOffset>(7)));
        }

        return (lines, count);
    }

    /// <summary>
    /// The winners of the sessions that ended in [<paramref name="from"/>, <paramref name="until"/>) — the bounds of a business
    /// day, as the caller has them from BusinessCalendar (CLAUDE.md rule 14) —, the most first, ties by the lower player id:
    /// each player's net of those sessions, above 0 only. An open session is not counted: it has no outcome yet.
    /// </summary>
    public async Task<IReadOnlyList<DaoVangDayWinner>> ReadDayWinnersAsync(
        DateTimeOffset from,
        DateTimeOffset until,
        int limit,
        CancellationToken cancellationToken)
    {
        var winners = new List<DaoVangDayWinner>(limit);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT w.player_id, p.display_name, w.net
              FROM (SELECT s.player_id,
                           sum(CASE WHEN s.status = {(short)SessionStatus.Taken} THEN s.held ELSE 0 END - s.stake)::bigint AS net
                      FROM game.daovang_session AS s
                     WHERE s.status <> {(short)SessionStatus.Open} AND s.ended_at >= $1 AND s.ended_at < $2
                     GROUP BY s.player_id) AS w
              JOIN identity.player AS p ON p.id = w.player_id
             WHERE w.net > 0
             ORDER BY w.net DESC, w.player_id
             LIMIT $3
            """,
            Statement);
        command.Parameters.Add(Timestamp(from));
        command.Parameters.Add(Timestamp(until));
        command.Parameters.Add(Integer(limit));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            winners.Add(new DaoVangDayWinner(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return winners;
    }

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };
}
