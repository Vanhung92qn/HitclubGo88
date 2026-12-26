using Npgsql;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Ranking;

/// <summary>A real player's net winnings over a period: display name, never the login name.</summary>
public sealed record NetWinner(long PlayerId, string DisplayName, long Net);

/// <summary>
/// The net winners of the games whose own stores rank nobody — Xóc Đĩa's and the card games' — over a business period, as their rankings show
/// them (docs/cong/go88/HOP-DONG-XOC-DIA.md): each real player's settled rounds summed, above 0, the most first, ties by the
/// lower id. Test accounts, the crowd and bots are in nobody's ranking. Reads only.
/// </summary>
public sealed class NetWinnersStore(NpgsqlDataSource dataSource)
{
    private static readonly TimeSpan Statement = TimeSpan.FromSeconds(5);

    private const string RealPlayer = "NOT EXISTS (SELECT FROM identity.player AS t WHERE t.id = p.player_id AND (t.is_test_account OR t.kind = 3 OR t.status = 3))";

    /// <summary>
    /// Xóc Đĩa's, of the rounds of <paramref name="gameId"/> settled in [<paramref name="from"/>, <paramref name="until"/>), whatever the room.
    /// The rounds by ix_xocdia_round_ended (V024), their positions by the primary key.
    /// </summary>
    public Task<IReadOnlyList<NetWinner>> ReadXocDiaAsync(short gameId, DateTimeOffset from, DateTimeOffset until, int count, CancellationToken cancellationToken) =>
        ReadAsync(
            $"""
            SELECT p.player_id, sum(p.returned - p.stake)::bigint AS net
              FROM game.xocdia_round AS r
              JOIN game.xocdia_round_player AS p ON p.round_id = r.id
             WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) >= $2 AND coalesce(r.settled_at, r.voided_at) < $3
               AND r.status = 3 AND r.game_id = $1
               AND {RealPlayer}
             GROUP BY p.player_id
            """,
            gameId, from, until, count, cancellationToken);

    /// <summary>
    /// A card game's, of its rounds settled in [<paramref name="from"/>, <paramref name="until"/>), whatever the table: what each seat won or
    /// lost, the rake taken. The rounds by ix_card_round_ended (V016), their seats by the primary key.
    /// </summary>
    public Task<IReadOnlyList<NetWinner>> ReadCardsAsync(short gameId, DateTimeOffset from, DateTimeOffset until, int count, CancellationToken cancellationToken) =>
        ReadAsync(
            $"""
            SELECT p.player_id, sum(p.net)::bigint AS net
              FROM game.card_round AS r
              JOIN game.card_round_seat AS p ON p.round_id = r.id
             WHERE r.status IN (2, 3) AND r.ended_at >= $2 AND r.ended_at < $3
               AND r.status = 2 AND r.game_id = $1 AND p.actor_kind = 1
               AND {RealPlayer}
             GROUP BY p.player_id
            """,
            gameId, from, until, count, cancellationToken);

    private async Task<IReadOnlyList<NetWinner>> ReadAsync(
        string netsSql, short gameId, DateTimeOffset from, DateTimeOffset until, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT w.player_id, pl.display_name, w.net
              FROM ({netsSql}) AS w
              JOIN identity.player AS pl ON pl.id = w.player_id
             WHERE w.net > 0
             ORDER BY w.net DESC, w.player_id
             LIMIT $4
            """,
            Statement);
        command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = gameId });
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = from.ToUniversalTime() });
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = until.ToUniversalTime() });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = count });
        var winners = new List<NetWinner>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            winners.Add(new NetWinner(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return winners;
    }
}
