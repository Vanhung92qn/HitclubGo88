using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Slots;

/// <summary>A jackpot as it is shown: what its account holds, its seed before its first spin; and whether its game is open.</summary>
/// <param name="Seed">What the pool is brought back to once it pays: what a big slot's trial spin shows a pop paying (docs/THIET-KE-SLOT-LON.md Q12).</param>
public readonly record struct SlotPool(short GameId, long Stake, long Amount, bool Open, long Seed);

/// <summary>
/// The jackpots as players see them. For display only: a decision about money reads the account under its lock
/// (<see cref="SlotSpinStore"/>). Read failures throw: nothing is shown in place of what could not be read.
/// </summary>
public sealed class SlotPoolReader(NpgsqlDataSource dataSource)
{
    private static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(3);

    /// <summary>Every jackpot of the family, by game and ascending stake.</summary>
    public async Task<IReadOnlyList<SlotPool>> ReadAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT p.game_id, p.stake, greatest(coalesce(a.balance, 0), p.seed), {GameSwitchStore.IsOpen("p.game_id")}, p.seed
              FROM game.slot_pool AS p
              LEFT JOIN ledger.account AS a ON a.kind = $1 AND a.owner_id = p.id
             ORDER BY p.game_id, p.stake
            """,
            QuickStatement);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)AccountKind.SlotJackpot });
        var pools = new List<SlotPool>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            pools.Add(new SlotPool(reader.GetInt16(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetBoolean(3), reader.GetInt64(4)));
        }

        return pools;
    }
}
