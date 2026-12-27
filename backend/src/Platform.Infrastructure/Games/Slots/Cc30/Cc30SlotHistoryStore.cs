using Games.Slots.Cc30;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Slots.Cc30;

/// <summary>A finished session as a player's history lists it (docs/THIET-KE-SLOT-CC30.md §8, H).</summary>
/// <param name="Option">The free option chosen (<c>fo</c>): 1, 2; 0 for a session that chose none.</param>
/// <param name="BonusWon">What its mini game paid, pools and boosts with it.</param>
/// <param name="JackpotWon">What its pops paid: the pools and the boosts on top of them.</param>
/// <param name="ExtraLevel">The session's extra level: Santa's bought free game is 1 (its history row tells it, <c>metaData.eb</c>).</param>
/// <param name="FreeSpins">The free spins it played (its <c>fg</c> steps): what lights a row's "Free" dot.</param>
/// <param name="FreeWon">What those free spins paid, their pools aside (the steps after them, a respin, a tumble, are their own).</param>
/// <param name="GambleFollows">
/// The session this one gambled the win of, for a session that is a gamble round (one step of
/// <see cref="PlayCommand.GambleSpin"/>); null for every other session. It is the player's session before this one, which is
/// what the round staked off under their account lock (<see cref="Cc30SlotSessionStore.GambleAsync"/>).
/// </param>
public sealed record Cc30SessionLine(
    Guid PublicId, DateTimeOffset OpenedAt, long TotalBet, long Won, int Option, long BonusWon, long JackpotWon, int ExtraLevel = 0, int FreeSpins = 0, long FreeWon = 0, long Coin = 0, Guid? GambleFollows = null);

/// <summary>A page of a player's finished sessions, newest first, and how many there are.</summary>
public sealed record Cc30SessionPage(long Total, IReadOnlyList<Cc30SessionLine> Lines);

/// <summary>One of a player's sessions with every step as the store kept it, in order (<see cref="Cc30SlotPlayed"/>, the frames' source).</summary>
public sealed record Cc30SessionRecord(Guid PublicId, short GameId, long TotalBet, long Won, bool Finished, IReadOnlyList<Cc30SlotPlayed> Steps);

/// <summary>A pop as a game's jackpot history lists it: when, whose, at what bet, how much — the pool and the boost on top.</summary>
public sealed record Cc30PopLine(DateTimeOffset At, string DisplayName, long TotalBet, long Amount, JackpotTier Tier);

/// <summary>A page of a game's pops, newest first, and how many there are.</summary>
public sealed record Cc30PopPage(long Total, IReadOnlyList<Cc30PopLine> Lines);

/// <summary>
/// What the cc30 slot family's history calls read (docs/HOP-DONG-SLOT-CC30.md §13): a player's finished sessions, one of them with its
/// steps, and a game's pops. Reads only, as the runtime role. What a compaction took (sessions over 30 days, V281) is gone from a
/// player's sessions; its pops stay in the game's (game.cc30_slot_pop_kept, V509).
/// </summary>
public sealed class Cc30SlotHistoryStore(NpgsqlDataSource dataSource)
{
    /// <summary>The longest a history read may take: one player's rows, or one game's pops, by their indexes.</summary>
    private static readonly TimeSpan Quick = TimeSpan.FromSeconds(5);

    /// <summary>The player's finished sessions of the game, newest first: <paramref name="size"/> of them after the first <paramref name="from"/>.</summary>
    public async Task<Cc30SessionPage> SessionsAsync(long playerId, short gameId, int from, int size, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(from);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);
        await using var command = dataSource.CreateCommand(
            """
            SELECT s.public_id, s.opened_at, s.total_bet, s.won,
                   coalesce((SELECT t.argument FROM game.cc30_slot_step AS t WHERE t.session_id = s.id AND t.command = 2 LIMIT 1), 0),
                   coalesce((SELECT sum(t.won + t.jackpot_won + t.boost) FROM game.cc30_slot_step AS t WHERE t.session_id = s.id AND t.command = 4), 0)::bigint,
                   coalesce((SELECT sum(t.jackpot_won + t.boost) FROM game.cc30_slot_step AS t WHERE t.session_id = s.id), 0)::bigint,
                   count(*) OVER (), s.extra_level,
                   (SELECT count(*) FROM game.cc30_slot_step AS t WHERE t.session_id = s.id AND t.command = 3)::integer,
                   coalesce((SELECT sum(t.won) FROM game.cc30_slot_step AS t WHERE t.session_id = s.id AND t.command = 3), 0)::bigint,
                   s.coin,
                   CASE WHEN EXISTS (SELECT 1 FROM game.cc30_slot_step AS t WHERE t.session_id = s.id AND t.command = 6)
                        THEN (SELECT p.public_id
                                FROM game.cc30_slot_session AS p
                               WHERE p.player_id = s.player_id AND p.game_id = s.game_id AND p.id < s.id
                               ORDER BY p.id DESC
                               LIMIT 1)
                   END
              FROM game.cc30_slot_session AS s
             WHERE s.player_id = $1 AND s.game_id = $2 AND s.status = 2
             ORDER BY s.id DESC
             OFFSET $3 LIMIT $4
            """,
            Quick);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Integer(from));
        command.Parameters.Add(Integer(size));
        var lines = new List<Cc30SessionLine>();
        long total = 0;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                lines.Add(new Cc30SessionLine(
                    reader.GetGuid(0), reader.GetFieldValue<DateTimeOffset>(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetInt32(4), reader.GetInt64(5), reader.GetInt64(6), reader.GetInt16(8), reader.GetInt32(9), reader.GetInt64(10), reader.GetInt64(11),
                    reader.IsDBNull(12) ? null : reader.GetGuid(12)));
                total = reader.GetInt64(7);
            }
        }

        // A page past the end has no row to count the rest with: count them on their own.
        if (lines.Count == 0 && from > 0)
        {
            total = await CountAsync(
                "SELECT count(*) FROM game.cc30_slot_session AS s WHERE s.player_id = $1 AND s.game_id = $2 AND s.status = 2",
                cancellationToken,
                Bigint(playerId),
                Smallint(gameId)).ConfigureAwait(false);
        }

        return new Cc30SessionPage(total, lines);
    }

    /// <summary>The player's session of the game by its public id, every step in order; null for one that is not theirs, or not there.</summary>
    public async Task<Cc30SessionRecord?> SessionAsync(long playerId, short gameId, Guid publicId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT t.session_id, s.public_id, s.game_id, s.bet_level, s.extra_level, t.version, t.command_id, t.command, t.shown::text,
                   t.won, t.jackpot_tier, t.jackpot_won, t.boost,
                   sum(t.won + t.jackpot_won + t.boost) OVER (ORDER BY t.version)::bigint,
                   (t.version = s.version AND s.status = 2),
                   s.total_bet, s.won, s.status = 2
              FROM game.cc30_slot_session AS s
              JOIN game.cc30_slot_step AS t ON t.session_id = s.id
             WHERE s.public_id = $1 AND s.player_id = $2 AND s.game_id = $3
             ORDER BY t.version
            """,
            Quick);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = publicId });
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(gameId));
        var steps = new List<Cc30SlotPlayed>();
        (long TotalBet, long Won, bool Finished) session = default;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            steps.Add(new Cc30SlotPlayed(
                reader.GetInt64(0),
                reader.GetGuid(1),
                reader.GetInt16(2),
                reader.GetInt16(3),
                reader.GetInt16(4),
                reader.GetInt32(5),
                reader.GetString(6),
                (PlayCommand)reader.GetInt16(7),
                reader.GetString(8),
                reader.GetInt64(9),
                reader.IsDBNull(10) ? null : (JackpotTier)reader.GetInt16(10),
                reader.GetInt64(11),
                reader.GetInt64(12),
                reader.GetInt64(13),
                reader.GetBoolean(14)));
            session = (reader.GetInt64(15), reader.GetInt64(16), reader.GetBoolean(17));
        }

        return steps.Count == 0 ? null : new Cc30SessionRecord(publicId, gameId, session.TotalBet, session.Won, session.Finished, steps);
    }

    /// <summary>
    /// The game's pops of these tiers, newest first: <paramref name="size"/> of them after the first <paramref name="from"/>. The steps
    /// P7b took left their pops in game.cc30_slot_pop_kept (V509), picked by the same condition as here (a jackpot tier): each
    /// statement reads both as one, so a pop the compaction moves between them is counted and shown exactly once.
    /// </summary>
    public async Task<Cc30PopPage> PopsAsync(short gameId, IReadOnlyCollection<JackpotTier> tiers, int from, int size, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tiers);
        ArgumentOutOfRangeException.ThrowIfNegative(from);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);
        var wanted = tiers.Select(tier => (short)tier).Distinct().ToArray();
        await using var command = dataSource.CreateCommand(
            """
            SELECT pop.created_at, p.display_name, pop.total_bet, pop.jackpot_won + pop.boost, pop.jackpot_tier, count(*) OVER ()
              FROM (SELECT t.created_at, t.session_id, t.version, s.player_id, s.total_bet, t.jackpot_won, t.boost, t.jackpot_tier
                      FROM game.cc30_slot_step AS t
                      JOIN game.cc30_slot_session AS s ON s.id = t.session_id
                     WHERE s.game_id = $1 AND t.jackpot_tier IS NOT NULL AND t.jackpot_tier = ANY ($2)
                    UNION ALL
                    SELECT k.created_at, k.session_id, k.version, k.player_id, k.total_bet, k.jackpot_won, k.boost, k.jackpot_tier
                      FROM game.cc30_slot_pop_kept AS k
                     WHERE k.game_id = $1 AND k.jackpot_tier = ANY ($2)) AS pop
              JOIN identity.player AS p ON p.id = pop.player_id
             ORDER BY pop.created_at DESC, pop.session_id DESC, pop.version DESC
             OFFSET $3 LIMIT $4
            """,
            Quick);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = wanted });
        command.Parameters.Add(Integer(from));
        command.Parameters.Add(Integer(size));
        var lines = new List<Cc30PopLine>();
        long total = 0;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                lines.Add(new Cc30PopLine(reader.GetFieldValue<DateTimeOffset>(0), reader.GetString(1), reader.GetInt64(2), reader.GetInt64(3), (JackpotTier)reader.GetInt16(4)));
                total = reader.GetInt64(5);
            }
        }

        if (lines.Count == 0 && from > 0)
        {
            total = await CountAsync(
                """
                SELECT (SELECT count(*) FROM game.cc30_slot_step AS t JOIN game.cc30_slot_session AS s ON s.id = t.session_id
                         WHERE s.game_id = $1 AND t.jackpot_tier IS NOT NULL AND t.jackpot_tier = ANY ($2))
                     + (SELECT count(*) FROM game.cc30_slot_pop_kept AS k WHERE k.game_id = $1 AND k.jackpot_tier = ANY ($2))
                """,
                cancellationToken,
                Smallint(gameId),
                new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = wanted }).ConfigureAwait(false);
        }

        return new Cc30PopPage(total, lines);
    }

    private async Task<long> CountAsync(string sql, CancellationToken cancellationToken, params NpgsqlParameter[] parameters)
    {
        await using var command = dataSource.CreateCommand(sql, Quick);
        command.Parameters.AddRange(parameters);
        return (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };
}
