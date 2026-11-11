namespace Platform.Infrastructure.Games.CoUp;

public sealed partial class CoUpStore
{
    /// <summary>
    /// The admin's void orders (docs/THIET-KE-CO-UP.md §11.1, step D4; Q22), run by the host that drives the tables: each pending order's round
    /// voided — both players' ten stakes back, once (<see cref="VoidAsync"/>: its key <c>coup:void:&lt;round&gt;</c>, its round moved 1|2 → 4
    /// conditionally) — and the order closed once its round is no longer live: done when the round stands voided, not done when it was settled
    /// first or is not there. An order whose round is still live after a failed try waits for the next turn.
    /// </summary>
    /// <returns>How many orders were closed.</returns>
    public async Task<int> RunVoidOrdersAsync(CancellationToken cancellationToken)
    {
        var pending = await PlainAsync<IReadOnlyList<(long Id, long RoundId)>>(
                async (sql, token) =>
                {
                    await using var read = sql("SELECT id, round_id FROM game.coup_void_order WHERE game_id = $1 AND status = 1 ORDER BY id LIMIT 20");
                    read.Parameters.Add(Smallint(GameId));
                    var orders = new List<(long, long)>();
                    await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                    while (await reader.ReadAsync(token).ConfigureAwait(false))
                    {
                        orders.Add((reader.GetInt64(0), reader.GetInt64(1)));
                    }

                    return orders;
                },
                cancellationToken)
            .ConfigureAwait(false);

        var closed = 0;
        foreach (var (id, roundId) in pending)
        {
            await VoidAsync(roundId, cancellationToken).ConfigureAwait(false);
            closed += await PlainAsync(
                    async (sql, token) =>
                    {
                        await using var close = sql(
                            """
                            UPDATE game.coup_void_order AS o
                               SET status = CASE WHEN r.status = 4 THEN 2 ELSE 3 END,
                                   done_at = clock_timestamp(),
                                   reason = CASE WHEN r.status = 4 THEN NULL WHEN r.status = 3 THEN 'settled before the void' ELSE 'no such round' END
                              FROM (SELECT $2::bigint AS id) AS k
                              LEFT JOIN game.coup_round AS r ON r.id = k.id AND r.game_id = $3
                             WHERE o.id = $1 AND o.status = 1 AND (r.id IS NULL OR r.status IN (3, 4))
                            """);
                        close.Parameters.Add(Bigint(id));
                        close.Parameters.Add(Bigint(roundId));
                        close.Parameters.Add(Smallint(GameId));
                        return await close.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }

        return closed;
    }
}
