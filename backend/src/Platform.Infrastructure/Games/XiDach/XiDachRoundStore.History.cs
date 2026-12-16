namespace Platform.Infrastructure.Games.XiDach;

/// <summary>
/// A page of a player's history: its settled rounds, newest first, everything of each (cards, bets, positions); the names of the players
/// they hold; and how many rounds the whole history holds (at most <see cref="XiDachRoundStore.MaxPlayerRounds"/>).
/// </summary>
public sealed record XiDachPlayerHistoryPage(int Total, IReadOnlyList<XiDachRoundRow> Rounds, IReadOnlyDictionary<long, string> Names);

/// <summary>A player of the day's top winners: what its wallet netted over the window's rounds, always above 0.</summary>
public sealed record XiDachDayWinner(long PlayerId, string DisplayName, long Net);

/// <summary>
/// The reads behind the history and top winners popups (docs/lich-su/HOP-DONG-XI-HOANG-GIA.md §10, docs/THIET-KE-XI-HOANG-GIA.md §9): read-only,
/// and only of SETTLED rounds — a round's cards leave the database here only once every hand of it has turned over.
/// </summary>
public sealed partial class XiDachRoundStore
{
    /// <summary>The rounds a player's history goes back to, newest first: as many as the other cc30 games'.</summary>
    public const int MaxPlayerRounds = 500;

    /// <summary>
    /// The page of a player's settled rounds that skips the newest <paramref name="skip"/> and holds at most <paramref name="take"/>, newest first,
    /// among its newest <see cref="MaxPlayerRounds"/> — each read whole, as the store reads a round, with the names of everybody in it.
    /// </summary>
    public Task<XiDachPlayerHistoryPage> ReadPlayerHistoryAsync(long playerId, int skip, int take, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        return PlainAsync(
            async (sql, token) =>
            {
                var total = 0;
                var ids = new List<long>();
                await using (var read = sql(
                    $"""
                    WITH mine AS (
                        SELECT p.round_id
                          FROM game.xidach_round_player AS p
                          JOIN game.xidach_round AS r ON r.id = p.round_id
                         WHERE p.player_id = $1 AND r.game_id = $2 AND r.status = {(short)XiDachRoundStatus.Settled}
                         ORDER BY p.round_id DESC
                         LIMIT $3)
                    SELECT (SELECT count(*) FROM mine)::integer, pg.round_id
                      FROM (SELECT 1) AS one
                      LEFT JOIN (SELECT m.round_id FROM mine AS m ORDER BY m.round_id DESC OFFSET $4 LIMIT $5) AS pg ON true
                     ORDER BY pg.round_id DESC
                    """))
                {
                    read.Parameters.Add(Bigint(playerId));
                    read.Parameters.Add(Smallint(GameId));
                    read.Parameters.Add(Integer(MaxPlayerRounds));
                    read.Parameters.Add(Integer(skip));
                    read.Parameters.Add(Integer(take));
                    await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                    while (await reader.ReadAsync(token).ConfigureAwait(false))
                    {
                        total = reader.GetInt32(0);
                        if (!reader.IsDBNull(1))
                        {
                            ids.Add(reader.GetInt64(1));
                        }
                    }
                }

                var rounds = new List<XiDachRoundRow>(ids.Count);
                foreach (var id in ids)
                {
                    var (round, _) = await ReadRoundAsync(sql, id, token).ConfigureAwait(false);
                    rounds.Add(round is { Status: XiDachRoundStatus.Settled }
                        ? round
                        : throw new InvalidOperationException($"Xi Dach round {id} was read as settled and then was not."));
                }

                var people = rounds.SelectMany(round => round.Positions.Select(position => position.PlayerId).Concat(round.Hands.Select(hand => hand.Key.PlayerId)))
                    .Distinct()
                    .ToArray();
                var names = new Dictionary<long, string>();
                if (people.Length > 0)
                {
                    await using var read = sql("SELECT id, display_name FROM identity.player WHERE id = ANY ($1)");
                    read.Parameters.Add(Bigints(people));
                    await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                    while (await reader.ReadAsync(token).ConfigureAwait(false))
                    {
                        names[reader.GetInt64(0)] = reader.GetString(1);
                    }
                }

                return new XiDachPlayerHistoryPage(total, rounds, names);
            },
            cancellationToken);
    }

    /// <summary>
    /// The players whose wallets netted above 0 over the rounds settled in [<paramref name="settledFrom"/>, <paramref name="settledUntil"/>), best first
    /// (ties by player id), at most <paramref name="count"/>: each position's money, what came back less what a double loss took and the stake (the
    /// settlement's net leg and the bets); test accounts and the crowd (kind 3) left out, as the other cc30 games' rankings. Found through
    /// V261's index of ended rounds.
    /// </summary>
    public Task<IReadOnlyList<XiDachDayWinner>> ReadTopWinnersAsync(
        DateTimeOffset settledFrom, DateTimeOffset settledUntil, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        return PlainAsync<IReadOnlyList<XiDachDayWinner>>(
            async (sql, token) =>
            {
                await using var read = sql(
                    """
                    SELECT w.player_id, pl.display_name, w.net
                      FROM (SELECT p.player_id, sum(p.returned - p.extra_paid - p.stake)::bigint AS net
                              FROM game.xidach_round AS r
                              JOIN game.xidach_round_player AS p ON p.round_id = r.id
                             WHERE r.game_id = $1 AND r.status IN (4, 5, 6) AND r.status = 4
                               AND coalesce(r.settled_at, r.voided_at, r.ends_at) >= $2
                               AND coalesce(r.settled_at, r.voided_at, r.ends_at) < $3
                               AND NOT EXISTS (SELECT FROM identity.player AS t
                                                WHERE t.id = p.player_id AND (t.is_test_account OR t.kind = 3 OR t.status = 3))
                             GROUP BY p.player_id
                            HAVING sum(p.returned - p.extra_paid - p.stake) > 0) AS w
                      JOIN identity.player AS pl ON pl.id = w.player_id
                     ORDER BY w.net DESC, w.player_id
                     LIMIT $4
                    """);
                read.Parameters.Add(Smallint(GameId));
                read.Parameters.Add(At(settledFrom));
                read.Parameters.Add(At(settledUntil));
                read.Parameters.Add(Integer(count));
                var winners = new List<XiDachDayWinner>(count);
                await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                while (await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    winners.Add(new XiDachDayWinner(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
                }

                return winners;
            },
            cancellationToken);
    }
}
