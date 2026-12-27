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

/// <summary>
/// What Plinko's own boards read (docs/cong/go88/HOP-DONG-PLINKO.md §13, §13.1): the spins of a game whose jackpot paid, newest
/// first, and a day's net winners. A spin of either kind is in both — the mini game a won "Thử Vận May" opened pops the jackpot
/// too, and stakes nothing, which is why the client's cell words a <c>totalBet</c> of 0. Read failures throw (CLAUDE.md rule 20).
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

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };
}
