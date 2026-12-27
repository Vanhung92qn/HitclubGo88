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

/// <summary>
/// What Plinko's own jackpot board reads (docs/cong/go88/HOP-DONG-PLINKO.md §13): the spins of a game whose jackpot paid,
/// newest first. A spin of either kind is here — the mini game a won "Thử Vận May" opened pops the jackpot too, and stakes
/// nothing, which is why the client's cell words a <c>totalBet</c> of 0. Read failures throw (CLAUDE.md rule 20).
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

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };
}
