using Games.Slots.Cc30;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Slots.Cc30;

/// <summary>A pool as it is shown: what its account holds, its seed before its first spin.</summary>
public readonly record struct Cc30SlotPoolAmount(int BetLevel, JackpotTier Tier, long Amount);

/// <summary>
/// The jackpots of a cc30 slot version as players see them (the join's <c>jp</c>, the channel's <c>jud</c>). For display only: a
/// decision about money reads the account under its lock (<see cref="Cc30SlotSessionStore"/>). Read failures throw: nothing is
/// shown in place of what could not be read.
/// </summary>
public sealed class Cc30SlotPoolReader(NpgsqlDataSource dataSource)
{
    private static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(3);

    /// <summary>Every pool of the game, by bet level and tier.</summary>
    public async Task<IReadOnlyList<Cc30SlotPoolAmount>> ReadAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT p.bet_level, p.tier, greatest(coalesce(a.balance, 0), p.seed)
              FROM game.cc30_slot_pool AS p
              LEFT JOIN ledger.account AS a ON a.kind = $2 AND a.owner_id = p.id
             WHERE p.game_id = $1
             ORDER BY p.bet_level, p.tier
            """,
            QuickStatement);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)AccountKind.Cc30SlotJackpot });
        var pools = new List<Cc30SlotPoolAmount>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            pools.Add(new Cc30SlotPoolAmount(reader.GetInt16(0), (JackpotTier)reader.GetInt16(1), reader.GetInt64(2)));
        }

        return pools;
    }
}
