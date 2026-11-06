namespace Platform.Infrastructure.Games.CoUp;

/// <summary>The bots' settings of the game (V332): read by the host that drives the tables, often enough to follow an operator's change.</summary>
public sealed record CoUpBotSettings(
    bool Enabled,
    short Skill,
    int JoinMinMs,
    int JoinMaxMs,
    short RoundsMin,
    short RoundsMax,
    short RematchPercent,
    long? StakeMax)
{
    public static CoUpBotSettings Off { get; } = new(false, 2, 3000, 10000, 1, 5, 70, null);
}

/// <summary>A public table where one person sits alone and waits for an opponent (a bot may join it), since when.</summary>
public sealed record CoUpLoneTable(long TableId, long Stake, short Minutes, DateTimeOffset Since);

/// <summary>A bot's seat: its table's phase and since when, whether it confirmed or answered the next round (0 not yet, 1 yes, 2 no).</summary>
public sealed record CoUpBotSeat(long PlayerId, long TableId, CoUpPhase Phase, DateTimeOffset PhaseAt, bool Confirmed, short Rematch, int Seated);

/// <summary>What the bots' director reads each turn: the database's clock, the lone people, and every seat a bot holds.</summary>
public sealed record CoUpBotWork(DateTimeOffset Clock, IReadOnlyList<CoUpLoneTable> Lone, IReadOnlyList<CoUpBotSeat> Bots);

public sealed partial class CoUpStore
{
    /// <summary>The bots' settings; off when the row is missing.</summary>
    public Task<CoUpBotSettings> ReadBotSettingsAsync(CancellationToken cancellationToken) =>
        PlainAsync(
            async (sql, token) =>
            {
                await using var read = sql(
                    """
                    SELECT enabled, skill, join_min_ms, join_max_ms, rounds_min, rounds_max, rematch_percent, stake_max
                      FROM game.coup_bot_settings WHERE game_id = $1
                    """);
                read.Parameters.Add(Smallint(GameId));
                await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                return await reader.ReadAsync(token).ConfigureAwait(false)
                    ? new CoUpBotSettings(
                        reader.GetBoolean(0), reader.GetInt16(1), reader.GetInt32(2), reader.GetInt32(3), reader.GetInt16(4), reader.GetInt16(5),
                        reader.GetInt16(6), reader.IsDBNull(7) ? null : reader.GetInt64(7))
                    : CoUpBotSettings.Off;
            },
            cancellationToken);

    /// <summary>
    /// The public tables where one person (kind 1) sits alone in the waiting phase, and every open seat of a bot (kind 2) at the game's tables
    /// with its table's state — one read, on the database's clock.
    /// </summary>
    public Task<CoUpBotWork> ReadBotWorkAsync(CancellationToken cancellationToken) =>
        PlainAsync(
            async (sql, token) =>
            {
                var clock = await ReadClockAsync(sql, token).ConfigureAwait(false);
                var lone = new List<CoUpLoneTable>();
                await using (var read = sql(
                    """
                    SELECT t.id, t.stake, t.minutes, s.joined_at
                      FROM game.coup_table AS t
                      JOIN game.coup_seat AS s ON s.table_id = t.id AND s.left_at IS NULL
                      JOIN identity.player AS p ON p.id = s.player_id AND p.kind = 1
                     WHERE t.game_id = $1 AND t.kind = 1 AND t.phase = 0 AND t.closed_at IS NULL
                       AND NOT EXISTS (SELECT 1 FROM game.coup_seat AS o WHERE o.table_id = t.id AND o.left_at IS NULL AND o.id <> s.id)
                     ORDER BY t.id
                    """))
                {
                    read.Parameters.Add(Smallint(GameId));
                    await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                    while (await reader.ReadAsync(token).ConfigureAwait(false))
                    {
                        lone.Add(new CoUpLoneTable(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt16(2), reader.GetFieldValue<DateTimeOffset>(3)));
                    }
                }

                var bots = new List<CoUpBotSeat>();
                await using (var read = sql(
                    """
                    SELECT s.player_id, t.id, t.phase, t.phase_at, s.confirmed, s.rematch,
                           (SELECT count(*)::int FROM game.coup_seat AS o WHERE o.table_id = t.id AND o.left_at IS NULL)
                      FROM game.coup_seat AS s
                      JOIN game.coup_table AS t ON t.id = s.table_id
                      JOIN identity.player AS p ON p.id = s.player_id AND p.kind = 2
                     WHERE s.left_at IS NULL AND t.game_id = $1 AND t.closed_at IS NULL
                     ORDER BY s.player_id
                    """))
                {
                    read.Parameters.Add(Smallint(GameId));
                    await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                    while (await reader.ReadAsync(token).ConfigureAwait(false))
                    {
                        bots.Add(new CoUpBotSeat(
                            reader.GetInt64(0), reader.GetInt64(1), (CoUpPhase)reader.GetInt16(2), reader.GetFieldValue<DateTimeOffset>(3), reader.GetBoolean(4),
                            reader.GetInt16(5), reader.GetInt32(6)));
                    }
                }

                return new CoUpBotWork(clock, lone, bots);
            },
            cancellationToken);

    /// <summary>
    /// Bots of the reserve (kind 2) that sit nowhere at this game and hold at least <paramref name="least"/> in their main wallet — a few, in a
    /// random order (the database's), for the director to seat one. The wallet is read again, under its lock, when the round opens.
    /// </summary>
    public Task<IReadOnlyList<long>> ReadFreeBotsAsync(long least, int most, CancellationToken cancellationToken) =>
        PlainAsync<IReadOnlyList<long>>(
            async (sql, token) =>
            {
                await using var read = sql(
                    """
                    SELECT p.id
                      FROM identity.player AS p
                      JOIN ledger.account AS a ON a.owner_id = p.id AND a.kind = 1
                     WHERE p.kind = 2 AND a.balance >= $1
                       AND NOT EXISTS (SELECT 1 FROM game.coup_seat AS s
                                         JOIN game.coup_table AS t ON t.id = s.table_id
                                        WHERE s.player_id = p.id AND s.left_at IS NULL AND t.game_id = $2)
                     ORDER BY random()
                     LIMIT $3
                    """);
                read.Parameters.Add(Bigint(least));
                read.Parameters.Add(Smallint(GameId));
                read.Parameters.Add(Integer(most));
                var bots = new List<long>();
                await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                while (await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    bots.Add(reader.GetInt64(0));
                }

                return bots;
            },
            cancellationToken);
}
