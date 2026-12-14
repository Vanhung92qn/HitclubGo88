using Games.TaiXiu;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Crowd;
using Games.TaiXiu.Classic;

namespace Platform.Infrastructure.Games.TaiXiu;

/// <summary>
/// Tài Xỉu's daily ranking from the settled rounds' positions (game.round_player) and the big names' entries in them
/// (game.crowd_chunk, P7d), of one game of the family: Tài Xỉu 100 (Sunwin's lobby, the generation-B ranking of 100), or Tài Xỉu MD5
/// 2100 (the generation-B ranking of 101; it has no crowd, so no big names).
/// </summary>
/// <param name="gameId">The game whose rounds are read.</param>
public sealed class TaiXiuRankingStore(NpgsqlDataSource dataSource, short gameId) : ITaiXiuRanking
{
    /// <summary>Tài Xỉu 100's: what the container builds when it is asked for <see cref="ITaiXiuRanking"/>.</summary>
    public TaiXiuRankingStore(NpgsqlDataSource dataSource)
        : this(dataSource, TaiXiuClassicGame.GameId)
    {
    }

    public async Task<RankingDelta> ReadNetWinningsAsync(
        DateTimeOffset settledFrom, DateTimeOffset settledUntil, long afterSid, int maxRounds, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(afterSid);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxRounds, 1);
        // Settled rounds only: their money has moved, and a voided one paid nobody anything (E9). Losers too: a player's net
        // of the day is the sum over its rounds, and the caller ranks the sums. The oldest $5 rounds by session number:
        // rounds end in that order (uq_round_live, V006), so a caller that asks above the last one it was handed misses
        // none. `read` is one row, joined to every player's and alone when the rounds had no bet: the caller still learns
        // how far it read. Names are joined now, never copied to a table (T13).
        // Measured over a year of rounds (480,000; PostgreSQL 18): a day read from its start finds its rounds by
        // ix_round_settled (V008), a read above the day's last round by uq_round_sid — and touches those rounds' rows only.
        // Test accounts — the end-to-end harness's players on production (identity.player.is_test_account, V011; review
        // P5.6, C-10) — are in nobody's sums: their positions are left out where the sums are made, so `read` still counts
        // a round only they played. A caller that never heard of the round would ask for it again at every read. The crowd
        // (kind 3, P7c: pools betting the house's money for the crowd of a side) is in nobody's sums either.
        //
        // But the big names (P7d; owner, 2026-10-16: the virtual big players race the real ones on the day's top, ranked
        // together by money): the same rounds' big entries — each a pool's chunk shown as ONE share under one big name (V026)
        // — are read entry by entry, in the same statement, so in the same snapshot: a round settling between two statements
        // would be added to one half of the read and not the other. An entry counts once its bet landed in its round as it
        // was written, for the share's amount: a chunk whose bet never landed is shown nowhere, and one that is not its bet's
        // amount leaves its round's session detail unshown (CrowdDisplay.Expand). Its side is its bet's and its refund its
        // bet's — a big chunk has one share — and with the round's dice and rake that is exactly the row the round's session
        // detail (1007) shows. What the row won or lost is worked out below by the one function both follow
        // (CrowdDisplay.ShareNet), never in SQL. An ordinary chunk's names never count. The round's entries are found by
        // ix_crowd_chunk_big (V026), their bets by uq_bet_request.
        await using var command = dataSource.CreateCommand(
            """
            WITH added AS (
                SELECT r.id, r.sid, r.rake_bp, r.die1, r.die2, r.die3
                  FROM game.round AS r
                 WHERE r.game_id = $1 AND r.status = 3 AND r.settled_at >= $2 AND r.settled_at < $3 AND r.sid > $4
                 ORDER BY r.sid
                 LIMIT $5)
            SELECT read.last_sid, read.rounds, w.player_id, pl.display_name, w.net,
                   w.side, w.amount, w.refund, w.die1, w.die2, w.die3, w.rake_bp
              FROM (SELECT max(sid) AS last_sid, count(*)::integer AS rounds FROM added) AS read
              LEFT JOIN (SELECT p.player_id, sum(p.refund + p.payout - p.stake)::bigint AS net,
                                NULL::smallint AS side, NULL::bigint AS amount, NULL::bigint AS refund,
                                NULL::smallint AS die1, NULL::smallint AS die2, NULL::smallint AS die3, NULL::integer AS rake_bp
                           FROM added AS a
                           JOIN game.round_player AS p ON p.round_id = a.id
                          WHERE NOT EXISTS (SELECT FROM identity.player AS t
                                             WHERE t.id = p.player_id AND (t.is_test_account OR t.kind = 3 OR t.status = 3))
                          GROUP BY p.player_id
                         UNION ALL
                         SELECT c.identity_ids[1], NULL, b.side, c.amounts[1], b.refund, a.die1, a.die2, a.die3, a.rake_bp
                           FROM added AS a
                           JOIN game.crowd_chunk AS c ON c.round_id = a.id AND c.big
                           JOIN game.bet AS b
                             ON b.request_id = c.request_id AND b.round_id = c.round_id AND b.amount = c.amounts[1]) AS w ON true
              LEFT JOIN identity.player AS pl ON pl.id = w.player_id
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = settledFrom.ToUniversalTime() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = settledUntil.ToUniversalTime() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = afterSid });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = maxRounds });
        var players = new List<PlayerNet>();
        var bigNames = new Dictionary<long, (string DisplayName, long Net)>();
        var lastSid = afterSid;
        var rounds = 0;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!reader.IsDBNull(0))
            {
                lastSid = reader.GetInt64(0);
            }

            rounds = reader.GetInt32(1);
            if (reader.IsDBNull(2))
            {
                continue;
            }

            var id = reader.GetInt64(2);
            var displayName = reader.GetString(3);
            if (!reader.IsDBNull(4))
            {
                players.Add(new PlayerNet(id, displayName, reader.GetInt64(4)));
                continue;
            }

            // A big entry: its row of the round's session detail, and what that row won or lost.
            var refund = reader.IsDBNull(7)
                ? throw new InvalidOperationException($"A settled round holds a bet without its refund: the big entry of player {id}.")
                : reader.GetInt64(7);
            var won = (Side)reader.GetInt16(5) == new Dice(reader.GetInt16(8), reader.GetInt16(9), reader.GetInt16(10)).Winner;
            var net = CrowdDisplay.ShareNet(reader.GetInt64(6), refund, won, reader.GetInt32(11));
            bigNames[id] = (displayName, (bigNames.TryGetValue(id, out var known) ? known.Net : 0) + net);
        }

        players.AddRange(bigNames.Select(big => new PlayerNet(big.Key, big.Value.DisplayName, big.Value.Net)));
        return new RankingDelta(players, lastSid, rounds);
    }
}
