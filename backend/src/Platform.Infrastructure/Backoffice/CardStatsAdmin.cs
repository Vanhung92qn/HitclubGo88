using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Backoffice;

/// <summary>A business day: its date and the instants it runs over, [Since, Until) — computed by the business calendar, never by SQL.</summary>
public readonly record struct CardStatsDay(DateOnly Day, DateTimeOffset Since, DateTimeOffset Until);

/// <summary>
/// One card game on one business day: the rounds that ended that day, settled or voided, and of the settled the rake and what
/// the people and the bots took.
/// </summary>
/// <param name="StagedRake">The rake of the settled rounds no person was dealt into (the bots' staged rounds).</param>
/// <param name="BotNet">What the bots took in the rounds a person was dealt into.</param>
/// <param name="People">Distinct people dealt into a settled round.</param>
/// <param name="Seats">Seats dealt in the settled rounds (each person or bot once per round).</param>
/// <param name="AverageSeconds">How long a settled round played, from the deal to the settlement, on average.</param>
/// <param name="PersonTurns">The turns people played in the settled rounds; <paramref name="PersonMachineTurns"/> of them the server played for them.</param>
/// <param name="HousePaid">What the house paid into the settled rounds (V761: Cào Rùa's bonus; 0 at every other game): the people's and the bots' nets and
/// the rake of a round sum to it. <paramref name="StagedHousePaid"/> of it into the rounds no person was dealt into.</param>
public sealed record CardDayStat(
    DateOnly Day,
    short GameId,
    long Settled,
    long WithPeople,
    long Voided,
    long Rake,
    long StagedRake,
    long PeopleNet,
    long BotNet,
    long People,
    long Seats,
    long AverageSeconds,
    long PersonTurns,
    long PersonMachineTurns,
    long HousePaid,
    long StagedHousePaid);

/// <summary>One card game at one stake over a range of days: its settled rounds, their rake, what the people and the bots took.</summary>
/// <param name="HousePaid">What the house paid into the settled rounds (V761: Cào Rùa's bonus; 0 at every other game).</param>
public sealed record CardStakeStat(short GameId, long Stake, long Settled, long WithPeople, long Rake, long PeopleNet, long BotNet, long People, long HousePaid);

/// <summary>A player's settled rounds of one card game over the range.</summary>
public sealed record CardPlayerGame(short GameId, long Rounds, long Won, long Net);

/// <summary>
/// A player of the card games over a range of days: the settled rounds they were dealt into — how many they won (net above 0)
/// and lost, what they took after the rake, the rake they paid, the turns the server played for them — by game too, their main
/// balance now, and the table they sit at now, if any.
/// </summary>
/// <param name="Kind">1 a player · 2 a bot · 3 the crowd (identity.player.kind).</param>
/// <param name="Label">identity.player.label: 4 marketing · 5 admin · 6 test · 7 vip; null for none.</param>
public sealed record CardPlayerStat(
    long PlayerId,
    string Username,
    string DisplayName,
    short Kind,
    short? Label,
    long Rounds,
    long Won,
    long Lost,
    long Net,
    long Rake,
    long Turns,
    long MachineTurns,
    DateTimeOffset LastPlayed,
    long Balance,
    short? SeatedGame,
    long? SeatedTable,
    IReadOnlyList<CardPlayerGame> Games);

/// <summary>
/// The card games' statistics and players (docs/THIET-KE-ADMIN-GAME-BAI.md, step 4), connected as backoffice_app and reading only
/// (V210). Every number is of rounds that ENDED in the range (a round counts on the day it ended), from the round's and its
/// seats' own settled columns — the same numbers the ledger posted, never computed again.
/// </summary>
public sealed class CardStatsAdmin(NpgsqlDataSource dataSource)
{
    public const int MostPlayers = 300;

    /// <summary>Every card game on every day of <paramref name="days"/> that has a round ending in it; one game when <paramref name="gameId"/> is set.</summary>
    public async Task<IReadOnlyList<CardDayStat>> DaysAsync(IReadOnlyList<CardStatsDay> days, short? gameId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(days);
        await using var command = dataSource.CreateCommand(
            """
            WITH bounds AS (SELECT u.day, u.since, u.until FROM unnest($1::date[], $2::timestamptz[], $3::timestamptz[]) AS u(day, since, until)),
            ended AS (SELECT b.day, r.id, r.game_id, r.status, r.rake, r.house_paid, r.held_at, r.ended_at,
                             EXISTS (SELECT 1 FROM game.card_round_seat AS o JOIN identity.player AS op ON op.id = o.player_id
                                      WHERE o.round_id = r.id AND op.kind <> 2) AS peopled
                        FROM bounds AS b
                        JOIN game.card_round AS r ON r.ended_at >= b.since AND r.ended_at < b.until
                       WHERE r.status IN (2, 3) AND ($4::smallint IS NULL OR r.game_id = $4)),
            rounds AS (SELECT e.day, e.game_id,
                              count(*) FILTER (WHERE e.status = 2) AS settled,
                              count(*) FILTER (WHERE e.status = 2 AND e.peopled) AS with_people,
                              count(*) FILTER (WHERE e.status = 3) AS voided,
                              coalesce(sum(e.rake) FILTER (WHERE e.status = 2), 0)::bigint AS rake,
                              coalesce(sum(e.rake) FILTER (WHERE e.status = 2 AND NOT e.peopled), 0)::bigint AS staged_rake,
                              coalesce(sum(e.house_paid) FILTER (WHERE e.status = 2), 0)::bigint AS house_paid,
                              coalesce(sum(e.house_paid) FILTER (WHERE e.status = 2 AND NOT e.peopled), 0)::bigint AS staged_house_paid,
                              coalesce(round(avg(extract(epoch FROM e.ended_at - e.held_at)) FILTER (WHERE e.status = 2)), 0)::bigint AS seconds
                         FROM ended AS e
                        GROUP BY 1, 2),
            seats AS (SELECT e.day, e.game_id,
                             coalesce(sum(rs.net) FILTER (WHERE p.kind <> 2), 0)::bigint AS people_net,
                             coalesce(sum(rs.net) FILTER (WHERE p.kind = 2 AND e.peopled), 0)::bigint AS bot_net,
                             count(DISTINCT rs.player_id) FILTER (WHERE p.kind <> 2) AS people,
                             count(*) AS seats,
                             coalesce(sum(rs.turns) FILTER (WHERE p.kind <> 2), 0)::bigint AS person_turns,
                             coalesce(sum(rs.machine_turns) FILTER (WHERE p.kind <> 2), 0)::bigint AS person_machine_turns
                        FROM ended AS e
                        JOIN game.card_round_seat AS rs ON rs.round_id = e.id
                        JOIN identity.player AS p ON p.id = rs.player_id
                       WHERE e.status = 2
                       GROUP BY 1, 2)
            SELECT r.day, r.game_id, r.settled, r.with_people, r.voided, r.rake, r.staged_rake,
                   coalesce(s.people_net, 0), coalesce(s.bot_net, 0), coalesce(s.people, 0), coalesce(s.seats, 0), r.seconds,
                   coalesce(s.person_turns, 0), coalesce(s.person_machine_turns, 0), r.house_paid, r.staged_house_paid
              FROM rounds AS r
              LEFT JOIN seats AS s ON s.day = r.day AND s.game_id = r.game_id
             ORDER BY r.day, r.game_id
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Date, Value = days.Select(d => d.Day).ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.TimestampTz, Value = days.Select(d => d.Since.ToUniversalTime()).ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.TimestampTz, Value = days.Select(d => d.Until.ToUniversalTime()).ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (object?)gameId ?? DBNull.Value });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<CardDayStat>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new CardDayStat(
                reader.GetFieldValue<DateOnly>(0),
                reader.GetInt16(1),
                reader.GetInt64(2),
                reader.GetInt64(3),
                reader.GetInt64(4),
                reader.GetInt64(5),
                reader.GetInt64(6),
                reader.GetInt64(7),
                reader.GetInt64(8),
                reader.GetInt64(9),
                reader.GetInt64(10),
                reader.GetInt64(11),
                reader.GetInt64(12),
                reader.GetInt64(13),
                reader.GetInt64(14),
                reader.GetInt64(15)));
        }

        return rows;
    }

    /// <summary>Every card game and stake with a settled round ending in [<paramref name="since"/>, <paramref name="until"/>).</summary>
    public async Task<IReadOnlyList<CardStakeStat>> StakesAsync(DateTimeOffset since, DateTimeOffset until, short? gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            WITH ended AS (SELECT r.id, r.game_id, r.stake, r.rake, r.house_paid,
                                  EXISTS (SELECT 1 FROM game.card_round_seat AS o JOIN identity.player AS op ON op.id = o.player_id
                                           WHERE o.round_id = r.id AND op.kind <> 2) AS peopled
                             FROM game.card_round AS r
                            WHERE r.status = 2 AND r.ended_at >= $1 AND r.ended_at < $2 AND ($3::smallint IS NULL OR r.game_id = $3)),
            rounds AS (SELECT e.game_id, e.stake, count(*) AS settled, count(*) FILTER (WHERE e.peopled) AS with_people,
                              coalesce(sum(e.rake), 0)::bigint AS rake, coalesce(sum(e.house_paid), 0)::bigint AS house_paid
                         FROM ended AS e
                        GROUP BY 1, 2),
            seats AS (SELECT e.game_id, e.stake,
                             coalesce(sum(rs.net) FILTER (WHERE p.kind <> 2), 0)::bigint AS people_net,
                             coalesce(sum(rs.net) FILTER (WHERE p.kind = 2 AND e.peopled), 0)::bigint AS bot_net,
                             count(DISTINCT rs.player_id) FILTER (WHERE p.kind <> 2) AS people
                        FROM ended AS e
                        JOIN game.card_round_seat AS rs ON rs.round_id = e.id
                        JOIN identity.player AS p ON p.id = rs.player_id
                       GROUP BY 1, 2)
            SELECT r.game_id, r.stake, r.settled, r.with_people, r.rake, coalesce(s.people_net, 0), coalesce(s.bot_net, 0), coalesce(s.people, 0),
                   r.house_paid
              FROM rounds AS r
              LEFT JOIN seats AS s ON s.game_id = r.game_id AND s.stake = r.stake
             ORDER BY r.game_id, r.stake
            """);
        command.Parameters.Add(Instant(since));
        command.Parameters.Add(Instant(until));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (object?)gameId ?? DBNull.Value });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<CardStakeStat>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new CardStakeStat(
                reader.GetInt16(0),
                reader.GetInt64(1),
                reader.GetInt64(2),
                reader.GetInt64(3),
                reader.GetInt64(4),
                reader.GetInt64(5),
                reader.GetInt64(6),
                reader.GetInt64(7),
                reader.GetInt64(8)));
        }

        return rows;
    }

    /// <summary>
    /// The players dealt into a settled round ending in [<paramref name="since"/>, <paramref name="until"/>), most rounds first,
    /// at most <see cref="MostPlayers"/>: people only unless <paramref name="bots"/>; those whose id, username or display name
    /// holds <paramref name="search"/> (ignoring case) when it is set.
    /// </summary>
    public async Task<IReadOnlyList<CardPlayerStat>> PlayersAsync(DateTimeOffset since, DateTimeOffset until, short? gameId, string? search, bool bots, CancellationToken cancellationToken)
    {
        var term = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);

        var players = new List<CardPlayerStat>();
        await using (var read = new NpgsqlCommand(
            """
            WITH seats AS (SELECT rs.player_id, rs.net, rs.rake, rs.turns, rs.machine_turns, r.ended_at
                             FROM game.card_round AS r
                             JOIN game.card_round_seat AS rs ON rs.round_id = r.id
                            WHERE r.status = 2 AND r.ended_at >= $1 AND r.ended_at < $2 AND ($3::smallint IS NULL OR r.game_id = $3))
            SELECT p.id, p.username, p.display_name, p.kind, p.label,
                   count(*), count(*) FILTER (WHERE s.net > 0), count(*) FILTER (WHERE s.net < 0),
                   sum(s.net)::bigint, sum(s.rake)::bigint, sum(s.turns)::bigint, sum(s.machine_turns)::bigint, max(s.ended_at),
                   coalesce(a.balance, 0)::bigint,
                   now_at.game_id, now_at.table_id
              FROM seats AS s
              JOIN identity.player AS p ON p.id = s.player_id
              LEFT JOIN ledger.account AS a ON a.owner_id = p.id AND a.kind = 1
              LEFT JOIN LATERAL (SELECT t.game_id, cs.table_id
                                   FROM game.card_seat AS cs
                                   JOIN game.card_table AS t ON t.id = cs.table_id
                                  WHERE cs.player_id = p.id AND cs.left_at IS NULL
                                  ORDER BY cs.seated_at DESC
                                  LIMIT 1) AS now_at ON true
             WHERE ($4 OR p.kind <> 2)
               AND ($5::text IS NULL OR p.id::text = $5 OR strpos(lower(p.username), lower($5)) > 0 OR strpos(lower(p.display_name), lower($5)) > 0)
             GROUP BY p.id, p.username, p.display_name, p.kind, p.label, a.balance, now_at.game_id, now_at.table_id
             ORDER BY count(*) DESC, p.id
             LIMIT $6
            """,
            connection,
            transaction))
        {
            read.Parameters.Add(Instant(since));
            read.Parameters.Add(Instant(until));
            read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (object?)gameId ?? DBNull.Value });
            read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = bots });
            read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)term ?? DBNull.Value });
            read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = MostPlayers });
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                players.Add(new CardPlayerStat(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetInt16(3),
                    reader.IsDBNull(4) ? null : reader.GetInt16(4),
                    reader.GetInt64(5),
                    reader.GetInt64(6),
                    reader.GetInt64(7),
                    reader.GetInt64(8),
                    reader.GetInt64(9),
                    reader.GetInt64(10),
                    reader.GetInt64(11),
                    reader.GetFieldValue<DateTimeOffset>(12),
                    reader.GetInt64(13),
                    reader.IsDBNull(14) ? null : reader.GetInt16(14),
                    reader.IsDBNull(15) ? null : reader.GetInt64(15),
                    []));
            }
        }

        var games = new Dictionary<long, List<CardPlayerGame>>();
        if (players.Count > 0)
        {
            await using var read = new NpgsqlCommand(
                """
                SELECT rs.player_id, r.game_id, count(*), count(*) FILTER (WHERE rs.net > 0), sum(rs.net)::bigint
                  FROM game.card_round AS r
                  JOIN game.card_round_seat AS rs ON rs.round_id = r.id
                 WHERE r.status = 2 AND r.ended_at >= $1 AND r.ended_at < $2 AND ($3::smallint IS NULL OR r.game_id = $3)
                   AND rs.player_id = ANY($4)
                 GROUP BY 1, 2
                 ORDER BY 1, 2
                """,
                connection,
                transaction);
            read.Parameters.Add(Instant(since));
            read.Parameters.Add(Instant(until));
            read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (object?)gameId ?? DBNull.Value });
            read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = players.Select(p => p.PlayerId).ToArray() });
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var playerId = reader.GetInt64(0);
                if (!games.TryGetValue(playerId, out var list))
                {
                    games[playerId] = list = [];
                }

                list.Add(new CardPlayerGame(reader.GetInt16(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4)));
            }
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return [.. players.Select(p => p with { Games = games.TryGetValue(p.PlayerId, out var list) ? list : [] })];
    }

    private static NpgsqlParameter Instant(DateTimeOffset at) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = at.ToUniversalTime() };
}
