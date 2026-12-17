using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// One card game at a glance, now and since an instant (the business day's start): its switch, its bots, its open tables, the
/// rounds playing now (and since when the oldest of them plays), who sits, and since the instant the rounds that ended — settled,
/// with a person in them, voided — the rake, what the people and the bots took, and how many people played. A quarantined round
/// waits for an operator whenever it began.
/// </summary>
/// <param name="BotsOn">The game's bots are on; null when the game has no row of bot settings (it has no bots).</param>
/// <param name="StagedRake">The rake of the settled rounds no person was dealt into: what goes from the bots' wallets to the house.</param>
/// <param name="BotNet">What the bots took in the rounds a person was dealt into.</param>
/// <param name="HousePaid">What the house paid into the settled rounds (V761: Cào Rùa's bonus; 0 at every other game), in a seat's net:
/// <paramref name="PeopleNet"/>, <paramref name="BotNet"/> and the rake of the rounds a person was dealt into sum to it less
/// <paramref name="StagedHousePaid"/>, the part paid into the rounds no person was dealt into.</param>
public sealed record CardGameGlance(
    short GameId,
    bool Open,
    bool? BotsOn,
    long Tables,
    long InPlay,
    DateTimeOffset? OldestInPlaySince,
    long PeopleSeated,
    long BotsSeated,
    long Settled,
    long WithPeople,
    long Voided,
    long Quarantined,
    long Rake,
    long StagedRake,
    long PeopleNet,
    long BotNet,
    long People,
    long HousePaid,
    long StagedHousePaid);

/// <summary>A seat taken now at an open table: who, a bot or not, its label, since when, its main balance, dealt into the round on.</summary>
/// <param name="Kind">1 a player · 2 a bot · 3 the crowd (identity.player.kind).</param>
/// <param name="Label">identity.player.label: 4 marketing · 5 admin · 6 test · 7 vip; null for none.</param>
public sealed record CardTableSeat(int Seat, long PlayerId, string Username, string DisplayName, short Kind, short? Label, DateTimeOffset SeatedAt, long Balance, bool Dealt);

/// <summary>A round playing now at a table: since when, how many seats it dealt, what each holds.</summary>
public sealed record CardLiveRound(long RoundId, DateTimeOffset HeldAt, short Dealt, long Hold);

/// <summary>
/// An open table: its game, stake and size, its server, since when it is open, whether an operator asked it to close, the round
/// it plays now (null between rounds), when its last round ended, how many it settled, and who sits there.
/// </summary>
public sealed record CardOpenTable(
    long TableId,
    short GameId,
    long Stake,
    short Seats,
    short HostSlot,
    DateTimeOffset OpenedAt,
    DateTimeOffset? CloseRequestedAt,
    CardLiveRound? Round,
    DateTimeOffset? LastRoundEnded,
    long RoundsSettled,
    IReadOnlyList<CardTableSeat> Players);

/// <summary>
/// The admin's own section for the card games (docs/THIET-KE-ADMIN-GAME-BAI.md), connected as backoffice_app and reading only
/// (V210): every card game at a glance, and every open table — who sits where, and the round it plays now.
/// </summary>
public sealed class CardTablesAdmin(NpgsqlDataSource dataSource)
{
    /// <summary>Every card game (game.card_game), by game: now, and since <paramref name="since"/> for what ended.</summary>
    public async Task<IReadOnlyList<CardGameGlance>> GlanceAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            WITH open_tables AS (SELECT t.game_id, count(*) AS tables FROM game.card_table AS t WHERE t.status = 1 GROUP BY 1),
            playing AS (SELECT r.game_id, count(*) AS rounds, min(r.held_at) AS oldest FROM game.card_round AS r WHERE r.status = 1 GROUP BY 1),
            seated AS (SELECT t.game_id, count(*) FILTER (WHERE p.kind = 2) AS bots, count(*) FILTER (WHERE p.kind <> 2) AS people
                         FROM game.card_seat AS s
                         JOIN game.card_table AS t ON t.id = s.table_id
                         JOIN identity.player AS p ON p.id = s.player_id
                        WHERE s.left_at IS NULL
                        GROUP BY 1),
            ended AS (SELECT r.id, r.game_id, r.status, r.rake, r.house_paid,
                             EXISTS (SELECT 1
                                       FROM game.card_round_seat AS o
                                       JOIN identity.player AS op ON op.id = o.player_id
                                      WHERE o.round_id = r.id AND op.kind <> 2) AS peopled
                        FROM game.card_round AS r
                       WHERE r.status IN (2, 3) AND r.ended_at >= $1),
            ended_rounds AS (SELECT e.game_id,
                                    count(*) FILTER (WHERE e.status = 2) AS settled,
                                    count(*) FILTER (WHERE e.status = 2 AND e.peopled) AS with_people,
                                    count(*) FILTER (WHERE e.status = 3) AS voided,
                                    coalesce(sum(e.rake) FILTER (WHERE e.status = 2), 0)::bigint AS rake,
                                    coalesce(sum(e.rake) FILTER (WHERE e.status = 2 AND NOT e.peopled), 0)::bigint AS staged_rake,
                                    coalesce(sum(e.house_paid) FILTER (WHERE e.status = 2), 0)::bigint AS house_paid,
                                    coalesce(sum(e.house_paid) FILTER (WHERE e.status = 2 AND NOT e.peopled), 0)::bigint AS staged_house_paid
                               FROM ended AS e
                              GROUP BY 1),
            ended_seats AS (SELECT e.game_id,
                                   coalesce(sum(rs.net) FILTER (WHERE p.kind <> 2), 0)::bigint AS people_net,
                                   coalesce(sum(rs.net) FILTER (WHERE p.kind = 2 AND e.peopled), 0)::bigint AS bot_net,
                                   count(DISTINCT rs.player_id) FILTER (WHERE p.kind <> 2) AS people
                              FROM ended AS e
                              JOIN game.card_round_seat AS rs ON rs.round_id = e.id
                              JOIN identity.player AS p ON p.id = rs.player_id
                             WHERE e.status = 2
                             GROUP BY 1),
            quarantined AS (SELECT r.game_id, count(*) AS rounds FROM game.card_round AS r WHERE r.status = 4 GROUP BY 1)
            SELECT g.game_id, coalesce(sw.open, false), b.enabled, coalesce(ot.tables, 0), coalesce(pl.rounds, 0), pl.oldest,
                   coalesce(se.people, 0), coalesce(se.bots, 0),
                   coalesce(er.settled, 0), coalesce(er.with_people, 0), coalesce(er.voided, 0), coalesce(q.rounds, 0),
                   coalesce(er.rake, 0), coalesce(er.staged_rake, 0), coalesce(es.people_net, 0), coalesce(es.bot_net, 0), coalesce(es.people, 0),
                   coalesce(er.house_paid, 0), coalesce(er.staged_house_paid, 0)
              FROM game.card_game AS g
              LEFT JOIN game.game_switch AS sw ON sw.game_id = g.game_id
              LEFT JOIN game.card_bot_settings AS b ON b.game_id = g.game_id
              LEFT JOIN open_tables AS ot ON ot.game_id = g.game_id
              LEFT JOIN playing AS pl ON pl.game_id = g.game_id
              LEFT JOIN seated AS se ON se.game_id = g.game_id
              LEFT JOIN ended_rounds AS er ON er.game_id = g.game_id
              LEFT JOIN ended_seats AS es ON es.game_id = g.game_id
              LEFT JOIN quarantined AS q ON q.game_id = g.game_id
             ORDER BY g.game_id
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = since.ToUniversalTime() });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<CardGameGlance>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new CardGameGlance(
                reader.GetInt16(0),
                reader.GetBoolean(1),
                reader.IsDBNull(2) ? null : reader.GetBoolean(2),
                reader.GetInt64(3),
                reader.GetInt64(4),
                reader.IsDBNull(5) ? null : reader.GetFieldValue<DateTimeOffset>(5),
                reader.GetInt64(6),
                reader.GetInt64(7),
                reader.GetInt64(8),
                reader.GetInt64(9),
                reader.GetInt64(10),
                reader.GetInt64(11),
                reader.GetInt64(12),
                reader.GetInt64(13),
                reader.GetInt64(14),
                reader.GetInt64(15),
                reader.GetInt64(16),
                reader.GetInt64(17),
                reader.GetInt64(18)));
        }

        return rows;
    }

    /// <summary>Every open table, by game, stake and table: the round it plays now, and every seat taken there.</summary>
    public async Task<IReadOnlyList<CardOpenTable>> OpenTablesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);

        // One snapshot for the tables and their seats: a seat is never shown at a table the same read did not list.
        var seats = new Dictionary<long, List<CardTableSeat>>();
        await using (var read = new NpgsqlCommand(
            """
            SELECT s.table_id, s.seat, p.id, p.username, p.display_name, p.kind, p.label, s.seated_at, coalesce(a.balance, 0)::bigint,
                   r.id IS NOT NULL AND EXISTS (SELECT 1 FROM game.card_round_seat AS rs WHERE rs.round_id = r.id AND rs.player_id = p.id)
              FROM game.card_seat AS s
              JOIN game.card_table AS t ON t.id = s.table_id
              JOIN identity.player AS p ON p.id = s.player_id
              LEFT JOIN ledger.account AS a ON a.owner_id = p.id AND a.kind = 1
              LEFT JOIN game.card_round AS r ON r.table_id = t.id AND r.status = 1
             WHERE s.left_at IS NULL AND t.status = 1
             ORDER BY s.table_id, s.seat
            """,
            connection,
            transaction))
        {
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var tableId = reader.GetInt64(0);
                if (!seats.TryGetValue(tableId, out var list))
                {
                    seats[tableId] = list = [];
                }

                list.Add(new CardTableSeat(
                    reader.GetInt16(1),
                    reader.GetInt64(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetInt16(5),
                    reader.IsDBNull(6) ? null : reader.GetInt16(6),
                    reader.GetFieldValue<DateTimeOffset>(7),
                    reader.GetInt64(8),
                    reader.GetBoolean(9)));
            }
        }

        var tables = new List<CardOpenTable>();
        await using (var read = new NpgsqlCommand(
            """
            SELECT t.id, t.game_id, t.stake, t.seats, t.host_slot, t.opened_at, t.close_requested_at, r.id, r.held_at, r.dealt, r.hold,
                   (SELECT max(x.ended_at) FROM game.card_round AS x WHERE x.table_id = t.id AND x.status IN (2, 3)),
                   (SELECT count(*) FROM game.card_round AS x WHERE x.table_id = t.id AND x.status = 2)
              FROM game.card_table AS t
              LEFT JOIN game.card_round AS r ON r.table_id = t.id AND r.status = 1
             WHERE t.status = 1
             ORDER BY t.game_id, t.stake, t.id
            """,
            connection,
            transaction))
        {
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var tableId = reader.GetInt64(0);
                tables.Add(new CardOpenTable(
                    tableId,
                    reader.GetInt16(1),
                    reader.GetInt64(2),
                    reader.GetInt16(3),
                    reader.GetInt16(4),
                    reader.GetFieldValue<DateTimeOffset>(5),
                    reader.IsDBNull(6) ? null : reader.GetFieldValue<DateTimeOffset>(6),
                    reader.IsDBNull(7) ? null : new CardLiveRound(reader.GetInt64(7), reader.GetFieldValue<DateTimeOffset>(8), reader.GetInt16(9), reader.GetInt64(10)),
                    reader.IsDBNull(11) ? null : reader.GetFieldValue<DateTimeOffset>(11),
                    reader.GetInt64(12),
                    seats.TryGetValue(tableId, out var list) ? list : []));
            }
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return tables;
    }
}
