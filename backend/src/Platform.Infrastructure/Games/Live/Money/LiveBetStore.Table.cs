using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Live.Money;

/// <summary>The reads a live table is shown by (docs/THIET-KE-LIVE.md §6.1): nothing here writes.</summary>
public sealed partial class LiveBetStore
{
    /// <summary>
    /// A live table in one statement: its newest Dealer round (by number, as a round of ours is opened on), our newest round, our players'
    /// totals per gate on it, how many players bet on each gate, and how many have a position in it (its positions: one a player).
    /// </summary>
    public async Task<LiveTableRead> ReadTableAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $$"""
            SELECT d.session_id, d.phase, d.closes_at, d.dealer_name, d.result_raw, d.result_recorded_at,
                   r.id, r.game_id, r.session_id, r.status, r.opens_at, r.closes_at, r.dealer_closes_at, r.closed_at, r.settled_at, r.voided_at,
                   r.void_reason, r.result_raw,
                   coalesce(t.gates, '{}'), coalesce(t.amounts, '{}'), coalesce(t.players, '{}'),
                   (SELECT count(*)::integer FROM game.live_bet_player AS p WHERE p.round_id = r.id),
                   d.bet_open_at,
                   (SELECT max(n.session_id) FROM game.live_round AS n WHERE n.game_id = $1 AND n.phase = 2),
                   d.jackpot_amount, d.jackpot_amount_minor, d.jackpot_raw, d.is_jackpot, d.lightning, d.locked_at
              FROM (SELECT 1) AS one
              LEFT JOIN LATERAL (SELECT l.session_id, l.phase, LEAST(l.bet_close_at, l.first_seen_at + l.time_bet * interval '1 second') AS closes_at,
                                        l.dealer_name, l.result_raw, l.result_recorded_at, l.bet_open_at, l.jackpot_amount,
                                        l.jackpot_amount_minor, l.jackpot_raw, l.is_jackpot, l.lightning, l.locked_at
                                   FROM game.live_round AS l
                                  WHERE l.game_id = $1
                                  ORDER BY l.session_id DESC
                                  LIMIT 1) AS d ON true
              LEFT JOIN LATERAL (SELECT {{RoundColumns}}
                                   FROM game.live_bet_round AS r
                                  WHERE r.game_id = $2
                                  ORDER BY r.id DESC
                                  LIMIT 1) AS r ON true
              LEFT JOIN LATERAL (SELECT array_agg(x.gate ORDER BY x.gate) AS gates, array_agg(x.total ORDER BY x.gate) AS amounts,
                                        array_agg(x.players ORDER BY x.gate) AS players
                                   FROM (SELECT b.gate, sum(b.amount)::bigint AS total, count(DISTINCT b.player_id)::integer AS players
                                           FROM game.live_bet AS b
                                          WHERE b.round_id = r.id
                                          GROUP BY b.gate) AS x) AS t ON true
            """,
            QuickStatement);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = (int)gameId });
        command.Parameters.Add(Smallint(gameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Live game {gameId}: the table read returned no row.");
        }

        DateTimeOffset? MaybeAt(int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);
        string? MaybeText(int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

        var dealer = reader.IsDBNull(0)
            ? null
            : new LiveDealerRound(reader.GetInt64(0), reader.GetInt16(1) == 2, MaybeAt(2), MaybeText(3), MaybeText(4), MaybeAt(5), MaybeAt(22))
            {
                JackpotAmount = reader.IsDBNull(24) ? null : reader.GetInt64(24),
                JackpotMinor = reader.IsDBNull(25) ? null : reader.GetInt64(25),
                JackpotRaw = MaybeText(26),
                IsJackpot = !reader.IsDBNull(27) && reader.GetBoolean(27),
                Lightning = MaybeText(28),
                LockedAt = MaybeAt(29),
            };
        var round = reader.IsDBNull(6)
            ? null
            : new LiveBetRoundRecord(
                reader.GetInt64(6),
                reader.GetInt16(7),
                reader.GetInt64(8),
                (LiveBetRoundStatus)reader.GetInt16(9),
                reader.GetFieldValue<DateTimeOffset>(10),
                reader.GetFieldValue<DateTimeOffset>(11),
                reader.GetFieldValue<DateTimeOffset>(12),
                MaybeAt(13),
                MaybeAt(14),
                MaybeAt(15),
                reader.IsDBNull(16) ? null : (LiveVoidReason)reader.GetInt16(16),
                MaybeText(17));
        var gates = reader.GetFieldValue<short[]>(18);
        var amounts = reader.GetFieldValue<long[]>(19);
        var players = reader.GetFieldValue<int[]>(20);
        var totals = new Dictionary<short, long>(gates.Length);
        var playersByGate = new Dictionary<short, int>(gates.Length);
        for (var i = 0; i < gates.Length; i++)
        {
            totals[gates[i]] = amounts[i];
            playersByGate[gates[i]] = players[i];
        }

        // No round of ours yet: nobody in it.
        return new LiveTableRead(gameId, dealer, round, totals, reader.IsDBNull(21) ? 0 : reader.GetInt32(21), playersByGate)
        {
            NewestResult = reader.IsDBNull(23) ? null : reader.GetInt64(23),
        };
    }

    /// <summary>The last <paramref name="count"/> Dealer results of a table, newest first.</summary>
    public async Task<IReadOnlyList<LiveResult>> ReadResultsAsync(short gameId, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        await using var command = dataSource.CreateCommand(
            """
            SELECT l.session_id, l.result_raw, l.result_recorded_at, l.bet_open_at
              FROM game.live_round AS l
             WHERE l.game_id = $1 AND l.phase = 2
             ORDER BY l.session_id DESC
             LIMIT $2
            """,
            QuickStatement);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = (int)gameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = count });
        var results = new List<LiveResult>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new LiveResult(
                reader.GetInt64(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2),
                reader.IsDBNull(3) ? null : reader.GetFieldValue<DateTimeOffset>(3)));
        }

        return results;
    }
}
