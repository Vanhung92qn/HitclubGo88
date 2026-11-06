using System.Collections.Immutable;

namespace Platform.Infrastructure.Games.Poker;

/// <summary>A game's bot settings (<c>game.poker_bot_settings</c>, V312; docs/THIET-KE-POKER-AOF.md §10).</summary>
public sealed record PokerBotSettings(
    bool Enabled,
    short Skill,
    short WaitingPerGroup,
    int JoinMinMs,
    int JoinMaxMs,
    int ThinkMinMs,
    int ThinkMaxMs,
    short HandsMin,
    short HandsMax);

/// <summary>A bot's sitting, as the bots' director sees it: where, since when, how many hands it was dealt, and whether it is in one now.</summary>
public sealed record PokerBotSitting(long SeatId, long TableId, long PlayerId, DateTimeOffset SatAt, int Hands, bool SittingOut, bool LeaveAfterHand, bool InHand);

/// <summary>An open table, as the bots' director sees it: its group, the people who play there and every sitting.</summary>
public sealed record PokerBotTable(long TableId, short Level, short Capacity, int People, int Seated, bool InHand);

/// <summary>What the bots' director reads every few seconds: the open tables, the bots sitting, and every player sitting anywhere now.</summary>
public sealed record PokerBotLook(ImmutableArray<PokerBotTable> Tables, ImmutableArray<PokerBotSitting> Bots, ImmutableHashSet<long> Sitting);

public sealed partial class PokerTableStore
{
    /// <summary>The game's bot settings; null when the game has no row (no bot then).</summary>
    public Task<PokerBotSettings?> ReadBotSettingsAsync(CancellationToken cancellationToken) =>
        PlainAsync<PokerBotSettings?>(
            async (sql, token) =>
            {
                await using var read = sql(
                    """
                    SELECT enabled, skill, waiting_per_group, join_min_ms, join_max_ms, think_min_ms, think_max_ms, hands_min, hands_max
                      FROM game.poker_bot_settings
                     WHERE game_id = $1
                    """);
                read.Parameters.Add(Smallint(GameId));
                await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                return await reader.ReadAsync(token).ConfigureAwait(false)
                    ? new PokerBotSettings(
                        reader.GetBoolean(0), reader.GetInt16(1), reader.GetInt16(2), reader.GetInt32(3), reader.GetInt32(4), reader.GetInt32(5),
                        reader.GetInt32(6), reader.GetInt16(7), reader.GetInt16(8))
                    : null;
            },
            cancellationToken);

    /// <summary>
    /// The game's open tables (a person: a sitting that is not a machine's, bought in and not sitting out), its bots' sittings, and every
    /// player sitting now at a table of the family or at a card table (game.card_seat) — a bot sits at one table of the platform at a time.
    /// </summary>
    public Task<PokerBotLook> ReadBotLookAsync(CancellationToken cancellationToken) =>
        PlainAsync(
            async (sql, token) =>
            {
                var tables = ImmutableArray.CreateBuilder<PokerBotTable>();
                await using (var read = sql(
                    """
                    SELECT t.id, t.level, t.capacity,
                           count(s.id) FILTER (WHERE NOT s.machine AND s.bought_in AND s.sitting_out_since IS NULL),
                           count(s.id),
                           EXISTS (SELECT 1 FROM game.poker_hand AS h WHERE h.table_id = t.id AND h.status IN (1, 2))
                      FROM game.poker_table AS t
                      LEFT JOIN game.poker_seat AS s ON s.table_id = t.id AND s.left_at IS NULL
                     WHERE t.game_id = $1 AND t.status = 1
                     GROUP BY t.id
                     ORDER BY t.id
                    """))
                {
                    read.Parameters.Add(Smallint(GameId));
                    await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                    while (await reader.ReadAsync(token).ConfigureAwait(false))
                    {
                        tables.Add(new PokerBotTable(
                            reader.GetInt64(0), reader.GetInt16(1), reader.GetInt16(2), (int)reader.GetInt64(3), (int)reader.GetInt64(4), reader.GetBoolean(5)));
                    }
                }

                var bots = ImmutableArray.CreateBuilder<PokerBotSitting>();
                await using (var read = sql(
                    """
                    SELECT s.id, s.table_id, s.player_id, s.sat_at,
                           (SELECT count(*) FROM game.poker_hand_seat AS hs WHERE hs.seat_id = s.id),
                           s.sitting_out_since IS NOT NULL, s.leave_after_hand,
                           EXISTS (SELECT 1 FROM game.poker_hand_seat AS hs JOIN game.poker_hand AS h ON h.id = hs.hand_id
                                    WHERE hs.seat_id = s.id AND h.status IN (1, 2))
                      FROM game.poker_seat AS s
                     WHERE s.game_id = $1 AND s.left_at IS NULL AND s.machine
                     ORDER BY s.id
                    """))
                {
                    read.Parameters.Add(Smallint(GameId));
                    await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                    while (await reader.ReadAsync(token).ConfigureAwait(false))
                    {
                        bots.Add(new PokerBotSitting(
                            reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetFieldValue<DateTimeOffset>(3), (int)reader.GetInt64(4),
                            reader.GetBoolean(5), reader.GetBoolean(6), reader.GetBoolean(7)));
                    }
                }

                var sitting = ImmutableHashSet.CreateBuilder<long>();
                await using (var read = sql(
                    """
                    SELECT player_id FROM game.poker_seat WHERE left_at IS NULL
                    UNION
                    SELECT player_id FROM game.card_seat WHERE left_at IS NULL
                    """))
                {
                    await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                    while (await reader.ReadAsync(token).ConfigureAwait(false))
                    {
                        sitting.Add(reader.GetInt64(0));
                    }
                }

                return new PokerBotLook(tables.ToImmutable(), bots.ToImmutable(), sitting.ToImmutable());
            },
            cancellationToken);
}
