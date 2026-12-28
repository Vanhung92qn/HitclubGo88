using Npgsql;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Live.Money;

/// <summary>A player's winnings of a business period at one live game (<see cref="LiveWinnersReader.ReadAsync"/>).</summary>
public sealed record LiveWinner(long PlayerId, string DisplayName, long Amount);

/// <summary>
/// Who won most at a Live game (<see cref="ReadAsync"/>) and who took most of its Dealer's jackpot (<see cref="ReadJackpotsAsync"/>), read only:
/// the live tables' own rankings, through <see cref="LiveBetStore.ReadTopWinnersAsync"/>, and the generation-B ranking over REST
/// (docs/cong/go88/HOP-DONG-LIVE.md §5), which holds no store that moves money. It needs what the runtime role holds: SELECT on game.live_*.
/// </summary>
public sealed class LiveWinnersReader(NpgsqlDataSource dataSource)
{
    /// <summary>The most winners a ranking reads.</summary>
    public const int MostWinners = 100;

    /// <summary>
    /// The players who won most at <paramref name="gameId"/> over [<paramref name="from"/>, <paramref name="until"/>) — the caller's business
    /// day or week — most first, at most <paramref name="count"/> (1 … <see cref="MostWinners"/>): what came back less what was put on it, over our
    /// rounds SETTLED in that time (a refunded round moves nothing), plus their shares of a jackpot pop on those rounds (paid into their main
    /// accounts in the same rounds, <c>game.live_jackpot_share</c>). Only those who came out ahead. Test accounts and the crowd are left out,
    /// as from the tippers' ranking (the owner, Q1 of live-core-3). Rounds read on the game's index (<c>ix_live_bet_round_game</c>): the rounds
    /// P7b keeps, at most a month of them.
    /// </summary>
    public async Task<IReadOnlyList<LiveWinner>> ReadAsync(
        short gameId, DateTimeOffset from, DateTimeOffset until, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, MostWinners);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH rounds AS (SELECT r.id
                              FROM game.live_bet_round AS r
                             WHERE r.game_id = $1 AND r.status = {(short)LiveBetRoundStatus.Settled}
                               AND r.settled_at >= $2 AND r.settled_at < $3),
            nets AS (SELECT p.player_id, p.returned - p.stake AS net
                       FROM rounds AS r JOIN game.live_bet_player AS p ON p.round_id = r.id
                     UNION ALL
                     SELECT s.person_id, s.won
                       FROM rounds AS r
                       JOIN game.live_jackpot_pop AS j ON j.round_id = r.id AND j.reason = 0 AND j.paid > 0
                       JOIN game.live_jackpot_share AS s ON s.game_id = j.game_id AND s.session_id = j.session_id AND s.wallet)
            SELECT w.player_id, pl.display_name, w.amount
              FROM (SELECT n.player_id, sum(n.net)::bigint AS amount
                      FROM nets AS n
                     WHERE NOT EXISTS (SELECT FROM identity.player AS p WHERE p.id = n.player_id AND (p.is_test_account OR p.kind = 3 OR p.status = 3))
                     GROUP BY n.player_id
                    HAVING sum(n.net) > 0) AS w
              JOIN identity.player AS pl ON pl.id = w.player_id
             ORDER BY w.amount DESC, w.player_id
             LIMIT $4
            """,
            LiveBetStore.QuickStatement);
        command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = gameId });
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = from.ToUniversalTime() });
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = until.ToUniversalTime() });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = count });
        return await WinnersAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The names that took the most of <paramref name="gameId"/>'s jackpot at our table over [<paramref name="from"/>, <paramref name="until"/>)
    /// — a Dealer's jackpot shared among its bettors (<c>game.live_jackpot_pop</c>, reason 0), by when the pop was decided —, most first, at most
    /// <paramref name="count"/> (1 … <see cref="MostWinners"/>): each name's shares summed, the players' and the virtual table's alike, as the
    /// table's own history lists them; test accounts left out. A game pops a few times a week.
    /// </summary>
    public async Task<IReadOnlyList<LiveWinner>> ReadJackpotsAsync(
        short gameId, DateTimeOffset from, DateTimeOffset until, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, MostWinners);
        await using var command = dataSource.CreateCommand(
            """
            SELECT s.person_id, (array_agg(s.name ORDER BY s.session_id DESC))[1], sum(s.won)::bigint AS won
              FROM game.live_jackpot_pop AS p
              JOIN game.live_jackpot_share AS s ON s.game_id = p.game_id AND s.session_id = p.session_id
             WHERE p.game_id = $1 AND p.reason = 0 AND p.decided_at >= $2 AND p.decided_at < $3
               AND NOT (s.wallet AND EXISTS (SELECT FROM identity.player AS t WHERE t.id = s.person_id AND t.is_test_account))
             GROUP BY s.wallet, s.person_id
            HAVING sum(s.won) > 0
             ORDER BY won DESC, s.person_id
             LIMIT $4
            """,
            LiveBetStore.QuickStatement);
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = gameId });
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = from.ToUniversalTime() });
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = until.ToUniversalTime() });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = count });
        return await WinnersAsync(command, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<LiveWinner>> WinnersAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        var winners = new List<LiveWinner>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            winners.Add(new LiveWinner(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return winners;
    }
}
