using Games.Slots.Cc30;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Slots.Cc30;

/// <summary>A pool the lobby's icon of its game shows, as it is shown; its bet level orders the game's entries.</summary>
public readonly record struct Cc30SlotIconPool(short GameId, int BetLevel, long Amount);

/// <summary>
/// The cc30 slot pools the lobby's icons show (game.cc30_slot_pool). For display only. Read failures throw: nothing is shown in place of
/// what could not be read. No game of this line plays them: a pool shows only while its game's switch is open, and no cc30 slot has a
/// switch (docs/KE-HOACH-DON-SUNWIN.md, step 4 removes the pools with this reader).
/// </summary>
public sealed class Cc30SlotPoolReader(NpgsqlDataSource dataSource)
{
    private static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(3);

    /// <summary>
    /// What the lobby's icons show of the family: each open game's GRAND of every bet level, one entry a bet level as the mini slots' are
    /// one a stake. The client sorts a game's entries by their bet and an icon of one label shows the first (BEConfigLoaderView.ts:462-519;
    /// FullScreenGameItemView.ts:174-186): the GRAND of the smallest bet. A closed game shows none, as a closed mini slot and Trên Dưới.
    /// </summary>
    public async Task<IReadOnlyList<Cc30SlotIconPool>> ReadIconPoolsAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT p.game_id, p.bet_level, greatest(coalesce(a.balance, 0), p.seed)
              FROM game.cc30_slot_pool AS p
              LEFT JOIN ledger.account AS a ON a.kind = $1 AND a.owner_id = p.id
             WHERE p.tier = $2 AND EXISTS (SELECT 1 FROM game.game_switch AS sw WHERE sw.game_id = p.game_id AND sw.open)
             ORDER BY p.game_id, p.bet_level
            """,
            QuickStatement);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)AccountKind.Cc30SlotJackpot });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)JackpotTier.Grand });
        var pools = new List<Cc30SlotIconPool>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            pools.Add(new Cc30SlotIconPool(reader.GetInt16(0), reader.GetInt16(1), reader.GetInt64(2)));
        }

        return pools;
    }
}
