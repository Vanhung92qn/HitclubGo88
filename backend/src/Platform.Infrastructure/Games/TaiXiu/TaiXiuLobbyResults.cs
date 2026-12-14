using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.TaiXiu.Classic;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.TaiXiu;

/// <summary>
/// The road a generation-B lobby icon draws of a game of the family that has no jackpot row of its own — Tài Xỉu MD5 (2100), the Hitclub
/// tile's <c>soiCauData</c> of gid 101 (configLobby.json, LobbySoiCauManager.ts:49-74; docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §3.10): the
/// dice totals of its newest SETTLED rounds, oldest first. Read-only, as the runtime role, one statement bounded by
/// <see cref="TaiXiuClassicJackpotHistoryStore.ReadStatement"/>.
/// </summary>
/// <remarks>
/// 🔴 Settled only, never a round merely closed — the rule of Tài Xỉu 100's row (TaiXiuClassicJackpotHistoryStore.ReadLobbyRowAsync): a
/// closed round has its dice, but the window shakes them for some seconds after its close and the icon draws a total as soon as it comes.
/// The dice are the ones shown (<c>game.round</c>): a round set by the admin shows what its players saw, never the dice drawn at its opening.
/// </remarks>
/// <param name="gameId">The game whose rounds are read.</param>
public sealed class TaiXiuLobbyResults(NpgsqlDataSource dataSource, short gameId)
{
    /// <summary>
    /// The dice totals of the newest <paramref name="results"/> settled rounds of the game, oldest first — fewer while it has fewer. Null
    /// while its switch is closed: no row then, as Tài Xỉu 100's.
    /// </summary>
    public async Task<int[]?> ReadAsync(int results, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(results, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT ARRAY(SELECT settled.total
                           FROM (SELECT r.sid, (r.die1 + r.die2 + r.die3)::integer AS total
                                   FROM game.round AS r
                                  WHERE r.game_id = $1 AND r.status = {(short)RoundStatus.Settled}
                                  ORDER BY r.sid DESC
                                  LIMIT $2) AS settled
                          ORDER BY settled.sid)
             WHERE {GameSwitchStore.IsOpen("$1")}
            """,
            TaiXiuClassicJackpotHistoryStore.ReadStatement);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = results });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? reader.GetFieldValue<int[]>(0) : null;
    }
}
