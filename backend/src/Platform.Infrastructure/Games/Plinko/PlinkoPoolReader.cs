using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Plinko;

/// <summary>A Plinko jackpot as it is shown: what its account holds, its seed before its first spin; and whether its game is open.</summary>
public readonly record struct PlinkoPool(short GameId, long Stake, long Amount, bool Open, long Seed);

/// <summary>
/// The jackpots as players see them — the <c>Js</c> of the subscribe frame and of 1304. For display only: a decision about
/// money reads the account under its lock (<see cref="PlinkoSpinStore"/>). Read failures throw: nothing is shown in place of
/// what could not be read (CLAUDE.md rule 20).
/// </summary>
public sealed class PlinkoPoolReader(NpgsqlDataSource dataSource)
{
    private static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(3);

    /// <summary>Every jackpot of the game, by ascending bet level.</summary>
    public async Task<IReadOnlyList<PlinkoPool>> ReadAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT p.game_id, p.stake, greatest(coalesce(a.balance, 0), p.seed), {GameSwitchStore.IsOpen("p.game_id")}, p.seed
              FROM game.plinko_pool AS p
              LEFT JOIN ledger.account AS a ON a.kind = $1 AND a.owner_id = p.id
             WHERE p.game_id = $2
             ORDER BY p.stake
            """,
            QuickStatement);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)AccountKind.PlinkoJackpot });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        var pools = new List<PlinkoPool>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            pools.Add(new PlinkoPool(reader.GetInt16(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetBoolean(3), reader.GetInt64(4)));
        }

        return pools;
    }
}
