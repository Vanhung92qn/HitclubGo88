using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.XocDia;

/// <summary>
/// The road a generation-B lobby icon draws of a Xóc Đĩa version: the Xóc Đĩa tile's <c>soiCauData</c> (configLobby.json, both clients;
/// LobbySoiCauManager.ts:49-61, 119-135, which reads each mark's parity alone: Chẵn or Lẻ). The white count of the newest SETTLED rounds of
/// ONE room, oldest first — the <c>rt</c> that room's own road is drawn from (XocDiaSevenGatesNarrator.ReadHistoryAsync), so a player who
/// enters the room sees the same marks. And the version's jackpot, for the tile's label and the jackpot table's lines. Read-only, as the
/// runtime role, one statement each bounded by <see cref="XocDiaRoundStore.QuickStatement"/>.
/// </summary>
/// <remarks>
/// Settled only, never a round merely closed or one voided: a closed round has its coins, but the room opens the bowl after its close.
/// The coins are the ones shown: a round set by the admin shows what its players saw.
/// </remarks>
/// <param name="gameId">The version whose rounds are read; its switch decides whether there is a road.</param>
/// <param name="room">The room (table) whose road the tile shows.</param>
public sealed class XocDiaLobbyResults(NpgsqlDataSource dataSource, short gameId, short room)
{
    /// <summary>
    /// The white counts (0 to 4) of the newest <paramref name="results"/> settled rounds of the room, oldest first — fewer while it has
    /// fewer. Null while the version's switch is closed: no row then.
    /// </summary>
    public async Task<int[]?> ReadAsync(int results, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(results, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT ARRAY(SELECT settled.whites
                           FROM (SELECT r.gn, (r.coin1 + r.coin2 + r.coin3 + r.coin4)::integer AS whites
                                   FROM game.xocdia_round AS r
                                  WHERE r.game_id = $1 AND r.room = $2 AND r.status = {(short)XocDiaRoundStatus.Settled}
                                  ORDER BY r.gn DESC
                                  LIMIT $3) AS settled
                          ORDER BY settled.gn)
             WHERE {GameSwitchStore.IsOpen("$1")}
            """,
            XocDiaRoundStore.QuickStatement);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = room });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = results });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? reader.GetFieldValue<int[]>(0) : null;
    }

    /// <summary>
    /// The version's jackpot pool as its room has told it: the pool, unless a round neither settled nor voided popped it — 🔴 the pop is
    /// decided as bets close, the pool back at its seed, and the room tells it with the bowl's 907 alone — then what that round popped. Its
    /// switch read in the same statement. Null while the version is closed or has no pool.
    /// </summary>
    public async Task<long?> ReadJackpotAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT coalesce((SELECT p.amount
                               FROM game.jackpot_pop AS p
                               JOIN game.xocdia_round AS r ON r.id = p.round_id AND r.game_id = p.game_id
                              WHERE p.game_id = j.game_id AND p.status = {(short)JackpotPopStatus.Popped}
                                AND r.status NOT IN ({(short)XocDiaRoundStatus.Settled}, {(short)XocDiaRoundStatus.Voided})
                              ORDER BY p.id DESC
                              LIMIT 1),
                            j.amount)
              FROM game.jackpot_pool AS j
             WHERE j.game_id = $1 AND {GameSwitchStore.IsOpen("j.game_id")}
            """,
            XocDiaRoundStore.QuickStatement);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        var amount = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return amount is null or DBNull ? null : (long)amount;
    }
}
