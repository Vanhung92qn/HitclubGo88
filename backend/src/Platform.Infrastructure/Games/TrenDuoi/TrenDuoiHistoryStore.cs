using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Games.TrenDuoi;

/// <summary>A line of a player's history: one card shown (docs/HOP-DONG-TREN-DUOI.md §8.1).</summary>
public sealed record TrenDuoiStepLine(long SessionId, int Number, int Direction, int Card, long CreditBefore, long CreditAfter, DateTimeOffset At);

/// <summary>A line of the ranking: one session that came out ahead, or won a jackpot (docs/HOP-DONG-TREN-DUOI.md §8.2).</summary>
public sealed record TrenDuoiBoardLine(long Stake, string DisplayName, long Won, bool Jackpot, DateTimeOffset At);

/// <summary>What the two popups read: <c>fetchUpdownBettingHistory</c> and <c>fetchSpinBoard</c>. 🔴 Only cards already shown.</summary>
public sealed class TrenDuoiHistoryStore(NpgsqlDataSource dataSource)
{
    /// <summary>
    /// The three jackpots the lobby's icon shows, smallest stake first — the ones the client itself picks of five, the first,
    /// the second and the fourth (MiniGameNodeController.ts:875). Read once a boot.
    /// </summary>
    public async Task<IReadOnlyList<TrenDuoiPool>> ReadIconPoolsAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT j.stake, coalesce(nullif(a.balance, 0), j.seed)
              FROM game.trenduoi_jackpot AS j
              LEFT JOIN ledger.account AS a ON a.kind = 40 AND a.owner_id = 206000000000 + j.stake
             WHERE j.stake IN (1000, 10000, 100000) AND EXISTS (SELECT 1 FROM game.game_switch AS sw WHERE sw.game_id = 206 AND sw.open)
             ORDER BY j.stake
            """);
        var pools = new List<TrenDuoiPool>(3);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            pools.Add(new TrenDuoiPool(reader.GetInt64(0), reader.GetInt64(1)));
        }

        return pools;
    }

    /// <summary>The player's steps, the newest first, and how many there are.</summary>
    public async Task<(IReadOnlyList<TrenDuoiStepLine> Items, long Count)> ReadPlayerStepsAsync(long playerId, int limit, int skip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        long count;
        await using (var total = new NpgsqlCommand(
            "SELECT count(*) FROM game.trenduoi_step AS t JOIN game.trenduoi_session AS s ON s.id = t.session_id WHERE s.player_id = $1",
            connection))
        {
            total.Parameters.Add(Bigint(playerId));
            count = (long)(await total.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        var lines = new List<TrenDuoiStepLine>(limit);
        await using var page = new NpgsqlCommand(
            """
            SELECT t.session_id, t.step, t.direction, t.card, t.credit_before, t.credit_after, t.at
              FROM game.trenduoi_session AS s
              JOIN game.trenduoi_step AS t ON t.session_id = s.id
             WHERE s.player_id = $1
             ORDER BY t.session_id DESC, t.step DESC
             LIMIT $2 OFFSET $3
            """,
            connection);
        page.Parameters.Add(Bigint(playerId));
        page.Parameters.Add(Integer(limit));
        page.Parameters.Add(Integer(skip));
        await using var reader = await page.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            lines.Add(new TrenDuoiStepLine(
                reader.GetInt64(0), reader.GetInt32(1), reader.GetInt16(2), reader.GetInt16(3), reader.GetInt64(4), reader.GetInt64(5), reader.GetFieldValue<DateTimeOffset>(6)));
        }

        return (lines, count);
    }

    /// <summary>
    /// The ranking (docs/THIET-KE-TREN-DUOI.md §10): sessions stopped ahead of their stake or that won a jackpot, what they
    /// won in all, the most first. People only: no name is made up here.
    /// </summary>
    public async Task<(IReadOnlyList<TrenDuoiBoardLine> Items, long Count)> ReadBoardAsync(int limit, int skip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        const string Won =
            """
             FROM game.trenduoi_session AS s
             JOIN identity.player AS p ON p.id = s.player_id
            WHERE (s.status = 2 AND s.credit > s.stake) OR s.jackpot_won IS NOT NULL
            """;
        long count;
        await using (var total = new NpgsqlCommand("SELECT count(*)" + Won, connection))
        {
            count = (long)(await total.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        var lines = new List<TrenDuoiBoardLine>(limit);
        await using var page = new NpgsqlCommand(
            $"""
            SELECT s.stake, p.display_name,
                   CASE WHEN s.status = 2 THEN s.credit ELSE 0 END + coalesce(s.jackpot_won, 0) AS won,
                   s.jackpot_won IS NOT NULL, coalesce(s.ended_at, s.last_step_at)
             {Won}
             ORDER BY won DESC, s.id DESC
             LIMIT $1 OFFSET $2
            """,
            connection);
        page.Parameters.Add(Integer(limit));
        page.Parameters.Add(Integer(skip));
        await using var reader = await page.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            lines.Add(new TrenDuoiBoardLine(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2), reader.GetBoolean(3), reader.GetFieldValue<DateTimeOffset>(4)));
        }

        return (lines, count);
    }

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };
}
