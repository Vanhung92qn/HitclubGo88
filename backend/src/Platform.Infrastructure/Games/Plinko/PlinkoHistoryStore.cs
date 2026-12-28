using Games.Plinko;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Plinko;

/// <summary>
/// A Plinko pop as its jackpot board shows it (go88 T648/LSHPlinkoItem.ts:26-45, hitclub T649/LSHPlinkoItem.ts:26-45).
/// </summary>
/// <param name="SpinId">The spin that popped: the board's <c>#sessionId</c>.</param>
/// <param name="Stake">The bet level it played: the board's "mức cược".</param>
/// <param name="TotalBet">What the spin staked in all; 0 on the mini game a won "Thử Vận May" opened, which the board words.</param>
public sealed record PlinkoPopLine(long SpinId, long Stake, long TotalBet, string DisplayName, long JackpotWon, DateTimeOffset At);

/// <summary>A player's net of a day's Plinko spins, above 0.</summary>
public sealed record PlinkoDayWinner(long PlayerId, string DisplayName, long Net);

/// <summary>A line of a player's own Plinko history: a paid spin, the mini game a won "Thử Vận May" opened, or a "Thử Vận May" that lost.</summary>
/// <param name="SpinId">The spin as its frame named it (<c>sid</c>); null for a try that lost, which opened none.</param>
/// <param name="Stake">The bet level it was played, or tried, at.</param>
/// <param name="TotalBet">What it staked; 0 for a try, won or lost.</param>
/// <param name="Steps">Where each ball of a paid spin fell, in steps from the middle bin; none for a try.</param>
/// <param name="Wheel">The lucky wheel the paid spin earned, or null.</param>
/// <param name="Mini">The mini game it opened, whole, or null.</param>
public sealed record PlinkoBetLine(
    long? SpinId,
    DateTimeOffset At,
    long Stake,
    long TotalBet,
    IReadOnlyList<int> Steps,
    WheelSlice? Wheel,
    MiniGameVisit? Mini,
    long BinsWon,
    long WheelWon,
    long MiniWon,
    long JackpotWon)
{
    /// <summary>All it paid.</summary>
    public long Won => BinsWon + WheelWon + MiniWon + JackpotWon;
}

/// <summary>
/// What Plinko's own popups read (docs/cong/go88/HOP-DONG-PLINKO.md §12.1, §13, §13.1): a player's own lines, the spins of a game whose jackpot
/// paid, newest first, and a day's net winners. A spin of either kind is in all three — the mini game a won "Thử Vận May" opened pops the
/// jackpot too, and stakes nothing, which is why the client's cells word a stake of 0. Read failures throw (CLAUDE.md rule 20).
/// </summary>
public sealed class PlinkoHistoryStore(NpgsqlDataSource dataSource)
{
    private static readonly TimeSpan Statement = TimeSpan.FromSeconds(10);

    /// <summary>The game's pops, newest first, and how many it has in all.</summary>
    public async Task<(IReadOnlyList<PlinkoPopLine> Items, long Count)> ReadPopLinesAsync(
        short gameId, int limit, int skip, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        ArgumentOutOfRangeException.ThrowIfNegative(skip);

        long count;
        await using (var counted = dataSource.CreateCommand(
            "SELECT count(*) FROM game.plinko_spin AS s WHERE s.game_id = $1 AND s.jackpot_won > 0", Statement))
        {
            counted.Parameters.Add(Smallint(gameId));
            count = (long)(await counted.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        var items = new List<PlinkoPopLine>(limit);

        // Spelled as ix_plinko_spin_pops is (V890): the game, its popped spins, the newest first.
        await using var command = dataSource.CreateCommand(
            """
            SELECT s.id, s.stake, s.total_bet, p.display_name, s.jackpot_won, s.created_at
              FROM game.plinko_spin AS s
              JOIN identity.player AS p ON p.id = s.player_id
             WHERE s.game_id = $1 AND s.jackpot_won > 0
             ORDER BY s.id DESC
             LIMIT $2 OFFSET $3
            """,
            Statement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Integer(limit));
        command.Parameters.Add(Integer(skip));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new PlinkoPopLine(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetInt64(2),
                reader.GetString(3),
                reader.GetInt64(4),
                reader.GetFieldValue<DateTimeOffset>(5)));
        }

        return (items, count);
    }

    /// <summary>
    /// A page of the player's own lines, newest first, and how many there are in all: its spins of either kind, and among them by time its
    /// "Thử Vận May" that lost (<c>game.plinko_try</c>: a won one is the spin it opened), as the client's cell has a line for one.
    /// </summary>
    public async Task<(IReadOnlyList<PlinkoBetLine> Items, long Count)> ReadPlayerBetsAsync(
        long playerId, short gameId, int skip, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        ArgumentOutOfRangeException.ThrowIfNegative(skip);

        long count;
        await using (var counted = dataSource.CreateCommand(
            """
            SELECT (SELECT count(*) FROM game.plinko_spin AS s WHERE s.player_id = $1 AND s.game_id = $2)
                 + (SELECT count(*) FROM game.plinko_try AS t WHERE t.player_id = $1 AND t.game_id = $2 AND NOT t.won)
            """,
            Statement))
        {
            counted.Parameters.Add(Bigint(playerId));
            counted.Parameters.Add(Smallint(gameId));
            count = (long)(await counted.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        // The page is cut on the lines' instants alone; the bins and the mini games are read for its own lines.
        await using var command = dataSource.CreateCommand(
            """
            SELECT l.spin_id, l.at, l.stake, s.total_bet, s.steps, s.wheel_bp, s.mini::text, s.bins_won, s.wheel_won, s.mini_won, s.jackpot_won
              FROM (SELECT s.id AS spin_id, s.created_at AS at, s.stake
                      FROM game.plinko_spin AS s
                     WHERE s.player_id = $1 AND s.game_id = $2
                     UNION ALL
                    SELECT NULL, t.created_at, t.stake
                      FROM game.plinko_try AS t
                     WHERE t.player_id = $1 AND t.game_id = $2 AND NOT t.won
                     ORDER BY at DESC, spin_id DESC NULLS LAST
                     LIMIT $3 OFFSET $4) AS l
              LEFT JOIN game.plinko_spin AS s ON s.id = l.spin_id
             ORDER BY l.at DESC, l.spin_id DESC NULLS LAST
            """,
            Statement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Integer(limit));
        command.Parameters.Add(Integer(skip));
        var items = new List<PlinkoBetLine>(limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var (at, stake) = (reader.GetFieldValue<DateTimeOffset>(1), reader.GetInt64(2));
            items.Add(reader.IsDBNull(0)
                ? new PlinkoBetLine(null, at, stake, 0, [], null, null, 0, 0, 0, 0)
                : new PlinkoBetLine(
                    reader.GetInt64(0),
                    at,
                    stake,
                    reader.GetInt64(3),
                    [.. reader.GetFieldValue<short[]>(4).Select(step => (int)step)],
                    reader.IsDBNull(5) ? null : LuckyWheel.SliceOf(reader.GetInt32(5), mainGame: true),
                    reader.IsDBNull(6) ? null : PlinkoMiniJson.Rebuild(PlinkoMiniJson.Read(reader.GetString(6)), stake),
                    reader.GetInt64(7),
                    reader.GetInt64(8),
                    reader.GetInt64(9),
                    reader.GetInt64(10)));
        }

        return (items, count);
    }

    /// <summary>
    /// The winners of the spins in [<paramref name="from"/>, <paramref name="until"/>) — the bounds of a business day, as the caller
    /// has them from BusinessCalendar (CLAUDE.md rule 14) —, the most first, ties by the lower player id: each player's net of those
    /// spins, all a spin paid (the bins, the wheel, the mini game, the jackpot) less what it staked, above 0 only.
    /// </summary>
    public async Task<IReadOnlyList<PlinkoDayWinner>> ReadDayWinnersAsync(
        short gameId, DateTimeOffset from, DateTimeOffset until, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        var winners = new List<PlinkoDayWinner>(limit);
        await using var command = dataSource.CreateCommand(
            """
            SELECT w.player_id, p.display_name, w.net
              FROM (SELECT s.player_id,
                           sum(s.bins_won + s.wheel_won + s.mini_won + s.jackpot_won - s.total_bet)::bigint AS net
                      FROM game.plinko_spin AS s
                     WHERE s.game_id = $1 AND s.created_at >= $2 AND s.created_at < $3
                     GROUP BY s.player_id) AS w
              JOIN identity.player AS p ON p.id = w.player_id
             WHERE w.net > 0
             ORDER BY w.net DESC, w.player_id
             LIMIT $4
            """,
            Statement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Timestamp(from));
        command.Parameters.Add(Timestamp(until));
        command.Parameters.Add(Integer(limit));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            winners.Add(new PlinkoDayWinner(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return winners;
    }

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };
}
