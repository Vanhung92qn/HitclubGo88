using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Live.Money;

/// <summary>A live game's jackpot as its lobby icon shows it: the Sunwin jackpot of its newest Dealer round.</summary>
public sealed record LiveJackpotIcon(short GameId, long Amount);

/// <summary>
/// The lobby icons' jackpots of the live games with one (<see cref="LiveJackpotStore.Games"/>: Tài Xỉu 305, Xóc Đĩa 306) for
/// <c>/api100/gameapi/public/jackpot/all</c> (ClientConfigEndpoints.JackpotsAsync; the client reads it once at startup, BEConfigLoaderView.ts:
/// 461-471). Read, never decided: the amount is the Sunwin jackpot the feed recorded from 1955 (V388, <c>game.live_round.jackpot_amount</c>)
/// on the game's newest Dealer round that has one — the number the game's own table shows. A game whose switch is closed, or with no such
/// round yet, has no entry: never a 0 made up.
/// </summary>
public sealed class LiveJackpotIcons(NpgsqlDataSource dataSource)
{
    private static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    /// <summary>One entry a game with a jackpot, its switch open and an amount recorded; in game order.</summary>
    public async Task<IReadOnlyList<LiveJackpotIcon>> ReadIconPoolsAsync(CancellationToken cancellationToken)
    {
        // The newest round with an amount, on ix_live_round_recent (game, session newest first).
        await using var command = dataSource.CreateCommand(
            """
            SELECT g.game_id, d.jackpot_amount
              FROM unnest($1::smallint[]) AS g (game_id)
              JOIN game.game_switch AS sw ON sw.game_id = g.game_id AND sw.open
             CROSS JOIN LATERAL (SELECT l.jackpot_amount
                                   FROM game.live_round AS l
                                  WHERE l.game_id = g.game_id AND l.jackpot_amount > 0
                                  ORDER BY l.session_id DESC
                                  LIMIT 1) AS d
             ORDER BY g.game_id
            """,
            QuickStatement);
        command.Parameters.Add(new NpgsqlParameter
        {
            NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint,
            Value = LiveJackpotStore.Games.Order().ToArray(),
        });
        var icons = new List<LiveJackpotIcon>(LiveJackpotStore.Games.Count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            icons.Add(new LiveJackpotIcon(reader.GetInt16(0), reader.GetInt64(1)));
        }

        return icons;
    }
}
