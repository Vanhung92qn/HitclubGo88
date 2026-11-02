using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Aviator;

/// <summary>
/// The reads behind Aviator's rate history, bet history and ranking. Read-only, as the runtime role, each one statement bounded by
/// <see cref="ReadStatement"/>. 🔴 A crash point leaves the database here only from a settled round: a voided one never flew to
/// its end, and a live one's would be a sure bet (CLAUDE.md rule 17).
/// </summary>
/// <param name="gameId">The game whose rounds are read.</param>
public sealed class AviatorHistoryStore(NpgsqlDataSource dataSource, short gameId)
{
    /// <summary>The time one read may take: what a game host gives one query (DatabaseWork.DatabaseBudget, 5 s).</summary>
    public static readonly TimeSpan ReadStatement = TimeSpan.FromSeconds(5);

    /// <summary>The most rates the client keeps (AviatorDataManager.ts:242).</summary>
    public const int MostResults = 100;

    /// <summary>The crowd's names: kind 3, never a test account, never one of Tài Xỉu's two pools (docs/THIET-KE-BOT-CHUNG.md §2.1).</summary>
    public async Task<IReadOnlyList<AviatorCrowdName>> ReadCrowdIdentitiesAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT p.id, p.display_name, p.created_at
              FROM identity.player AS p
             WHERE p.kind = 3
               AND NOT p.is_test_account
               AND NOT EXISTS (SELECT 1 FROM game.crowd_pool AS c WHERE c.player_id = p.id)
             ORDER BY p.id
            """,
            ReadStatement);
        var names = new List<AviatorCrowdName>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add(new AviatorCrowdName(reader.GetInt64(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2)));
        }

        return names;
    }

    /// <summary>The last settled rounds' crash points in whole hundredths, oldest first (<c>gr</c>).</summary>
    public async Task<IReadOnlyList<int>> ReadResultsAsync(int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT last.crash_rate
              FROM (SELECT r.gn, r.crash_rate
                      FROM game.aviator_round AS r
                     WHERE r.game_id = $1 AND r.status = {(short)AviatorRoundStatus.Settled}
                     ORDER BY r.gn DESC
                     LIMIT $2) AS last
             ORDER BY last.gn
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Integer(count));
        var results = new List<int>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(reader.GetInt32(0));
        }

        return results;
    }

    /// <summary>
    /// A page of a player's ended bets, newest first, with how many there are. A bet of a live round has no line yet: its round's crash
    /// point must not leave, and its fate is not known.
    /// </summary>
    public async Task<AviatorPlayerHistoryPage> ReadPlayerBetsAsync(long playerId, int skip, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        var ended = $"r.game_id = $1 AND b.player_id = $2 AND r.status IN ({(short)AviatorRoundStatus.Settled}, {(short)AviatorRoundStatus.Voided})";
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT (SELECT count(*) FROM game.aviator_bet AS b JOIN game.aviator_round AS r ON r.id = b.round_id WHERE {ended}),
                   page.gn, page.crash, page.status, page.stake, page.cash_rate, page.won
              FROM (SELECT 1) AS one
              LEFT JOIN LATERAL (
                   SELECT r.gn, CASE WHEN r.status = {(short)AviatorRoundStatus.Settled} THEN r.crash_rate END AS crash, b.status, b.stake, b.cash_rate, b.won
                     FROM game.aviator_bet AS b
                     JOIN game.aviator_round AS r ON r.id = b.round_id
                    WHERE {ended}
                    ORDER BY b.id DESC
                   OFFSET $3 LIMIT $4) AS page ON true
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Integer(skip));
        command.Parameters.Add(Integer(limit));
        long total = 0;
        var bets = new List<AviatorPlayerBet>(limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            total = reader.GetInt64(0);
            if (!reader.IsDBNull(1))
            {
                bets.Add(new AviatorPlayerBet(
                    reader.GetInt64(1),
                    reader.IsDBNull(2) ? null : reader.GetInt32(2),
                    (AviatorBetStatus)reader.GetInt16(3),
                    reader.GetInt64(4),
                    reader.IsDBNull(5) ? null : reader.GetInt32(5),
                    reader.IsDBNull(6) ? null : reader.GetInt64(6)));
            }
        }

        return new AviatorPlayerHistoryPage(total, bets);
    }

    /// <summary>The cash-out of the player's newest bet on the panel, when that bet was won: what a brag tells, from what it stored.</summary>
    public async Task<(int Rate, long Won)?> ReadNewestWinAsync(long playerId, int panel, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT b.status, b.cash_rate, b.won
              FROM game.aviator_bet AS b
              JOIN game.aviator_round AS r ON r.id = b.round_id
             WHERE r.game_id = $1 AND b.player_id = $2 AND b.eid = $3
             ORDER BY b.id DESC
             LIMIT 1
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)panel });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) && reader.GetInt16(0) == (short)AviatorBetStatus.CashedOut
            ? (reader.GetInt32(1), reader.GetInt64(2))
            : null;
    }

    /// <summary>
    /// The players whose net winnings over the rounds ended in the window are above 0, best first (ties by player id), at most
    /// <paramref name="count"/>; test accounts and the crowd (kind 3) left out, as in the other games'.
    /// </summary>
    public async Task<IReadOnlyList<AviatorWinner>> ReadTopWinnersAsync(DateTimeOffset from, DateTimeOffset until, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT w.player_id, pl.display_name, w.net
              FROM (SELECT b.player_id,
                           sum(CASE b.status WHEN {(short)AviatorBetStatus.CashedOut} THEN b.won - b.stake
                                             WHEN {(short)AviatorBetStatus.Lost} THEN -b.stake ELSE 0 END)::bigint AS net
                      FROM game.aviator_round AS r
                      JOIN game.aviator_bet AS b ON b.round_id = r.id
                     WHERE r.game_id = $1
                       AND r.gn >= coalesce((SELECT o.gn FROM game.aviator_round AS o
                                              WHERE o.game_id = $1 AND o.opens_at < $2 ORDER BY o.gn DESC LIMIT 1), 0)
                       AND r.status IN ({(short)AviatorRoundStatus.Settled}, {(short)AviatorRoundStatus.Voided})
                       AND coalesce(r.settled_at, r.voided_at) >= $2 AND coalesce(r.settled_at, r.voided_at) < $3
                       AND NOT EXISTS (SELECT FROM identity.player AS t WHERE t.id = b.player_id AND (t.is_test_account OR t.kind = 3))
                     GROUP BY b.player_id) AS w
              JOIN identity.player AS pl ON pl.id = w.player_id
             WHERE w.net > 0
             ORDER BY w.net DESC, w.player_id
             LIMIT $4
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = from.ToUniversalTime() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = until.ToUniversalTime() });
        command.Parameters.Add(Integer(count));
        var winners = new List<AviatorWinner>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            winners.Add(new AviatorWinner(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return winners;
    }

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };
}
