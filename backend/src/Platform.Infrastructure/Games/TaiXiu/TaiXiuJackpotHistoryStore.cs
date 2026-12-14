using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.TaiXiu;

/// <summary>A share of a pop as the history shows it: the name the round showed, what it matched on the popped side, what it won.</summary>
public sealed record TaiXiuJackpotWinnerLine(string DisplayName, long Stake, long Won);

/// <summary>
/// One pop of Tài Xỉu's jackpot, of a round that ended: its session, the side that popped (1 Tài, 2 Xỉu), what popped, when it was
/// decided, what every name matched on that side together (every share's stake, not only the shares shown) and its largest shares.
/// </summary>
public sealed record TaiXiuJackpotPopLine(long Sid, short Gate, long Amount, DateTimeOffset At, long Matched, IReadOnlyList<TaiXiuJackpotWinnerLine> Winners);

/// <summary>A page of the history, newest first, and how many pops of rounds that ended each side has had.</summary>
public sealed record TaiXiuJackpotPage(IReadOnlyList<TaiXiuJackpotPopLine> Pops, long TaiPops, long XiuPops);

/// <summary>
/// Tài Xỉu's row of a lobby: the pool as the game has told it (<see cref="TaiXiuJackpotHistoryStore.ReadShownPoolAsync"/>) and the dice
/// totals of its newest settled rounds, oldest first.
/// </summary>
public sealed record TaiXiuLobbyRow(long Amount, IReadOnlyList<int> Totals);

/// <summary>
/// Tài Xỉu's jackpot as it may be shown away from its round (docs/THIET-KE-HU.md §13.8): the history of its pops (generation B's 1013) and
/// the pool the lobby's list shows. Read-only, as the runtime role, each one statement bounded by <see cref="ReadStatement"/> — on the
/// pattern of Sun Rồng's history store.
/// </summary>
/// <remarks>
/// 🔴 No read here can carry a result before its time. The close decides a pop and lays its dice, and puts the pool back at its seed, in
/// one transaction; the client shows the dice only once its shake is over (docs/cong/go88/HOP-DONG-TAI-XIU.md §4) and the round is settled
/// some seconds later. Until the round is settled, its pop is in no history, and the lobby's pool is what it popped, never the seed it
/// left.
/// </remarks>
public sealed class TaiXiuJackpotHistoryStore(NpgsqlDataSource dataSource)
{
    /// <summary>The time one read may take: what a game host gives one query (DatabaseWork.DatabaseBudget, 5 s).</summary>
    public static readonly TimeSpan ReadStatement = TimeSpan.FromSeconds(5);

    /// <summary>The shares of a pop the history shows at most: the client draws 20 and its "Xem thêm" the rest (ILSH:47-61, 90-100).</summary>
    public const int WinnersShown = 100;

    /// <summary>
    /// The pool as the game has told it, for the lobby's list: until the round of the newest pop is settled, what it popped; otherwise the
    /// pool. One statement, one snapshot. Null when the game has no pool.
    /// </summary>
    public async Task<long?> ReadShownPoolAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {ShownAmount}
              FROM game.jackpot_pool AS j
             WHERE j.game_id = $1
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(TaiXiuRoundStore.GameId));
        var amount = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return amount is null or DBNull ? null : (long)amount;
    }

    /// <summary>
    /// The generation-B lobby's row of Tài Xỉu (its 10000; docs/cong/go88/HOP-DONG-TAI-XIU.md §1): the pool as the game has told it, as
    /// <see cref="ReadShownPoolAsync"/> reads it, and the dice totals of the newest <paramref name="results"/> SETTLED rounds, oldest
    /// first. One statement, one snapshot. Null when the game has no pool or is closed by its switch.
    /// </summary>
    /// <remarks>
    /// 🔴 Settled only, never a round merely closed: a closed round has its dice, but the client shakes them for some seconds after its 1003
    /// and the lobby's icon draws a total as soon as it comes — a closed round's would show the result before the bowl opens
    /// (RoundDriver.RevealMargin; lead, 2026-12-14). The round is settled after the shake, as the history of its pops waits for.
    /// </remarks>
    public async Task<TaiXiuLobbyRow?> ReadLobbyRowAsync(int results, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(results, 1);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {ShownAmount},
                   ARRAY(SELECT settled.total
                           FROM (SELECT r.sid, (r.die1 + r.die2 + r.die3)::integer AS total
                                   FROM game.round AS r
                                  WHERE r.game_id = j.game_id AND r.status = {(short)RoundStatus.Settled}
                                  ORDER BY r.sid DESC
                                  LIMIT $2) AS settled
                          ORDER BY settled.sid)
              FROM game.jackpot_pool AS j
             WHERE j.game_id = $1 AND {GameSwitchStore.IsOpen("j.game_id")}
            """,
            ReadStatement);
        command.Parameters.Add(Smallint(TaiXiuRoundStore.GameId));
        command.Parameters.Add(Integer(results));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new TaiXiuLobbyRow(reader.GetInt64(0), reader.GetFieldValue<int[]>(1))
            : null;
    }

    /// <summary>
    /// A page of the pops of rounds that ended, newest first — <paramref name="skip"/> pops skipped, then at most <paramref name="limit"/> —,
    /// each with its <see cref="WinnersShown"/> largest shares (ties: the lower player id), and how many such pops each side has had. A
    /// round compacted away (P7b) ended long ago.
    /// </summary>
    public async Task<TaiXiuJackpotPage> ReadPopsAsync(int skip, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        var ended = $"""
            SELECT p.id, p.gn, p.amount, p.gate, coalesce(p.decided_at, p.asked_at) AS at
              FROM game.jackpot_pop AS p
             WHERE p.game_id = $1 AND p.status = 2
               AND NOT EXISTS (SELECT 1 FROM game.round AS r
                                WHERE r.id = p.round_id AND r.game_id = p.game_id AND r.status <> {(short)RoundStatus.Settled})
            """;
        var pops = new List<(long Id, long Sid, long Amount, short Gate, DateTimeOffset At, long Matched)>(limit);
        long tai = 0;
        long xiu = 0;
        await using (var command = dataSource.CreateCommand(
            $"""
            WITH ended AS ({ended})
            SELECT (SELECT count(*) FROM ended WHERE ended.gate = 1), (SELECT count(*) FROM ended WHERE ended.gate = 2),
                   page.id, page.gn, page.amount, page.gate, page.at,
                   (SELECT coalesce(sum(s.stake), 0)::bigint FROM game.jackpot_share AS s WHERE s.pop_id = page.id)
              FROM (SELECT 1) AS one
              LEFT JOIN LATERAL (SELECT * FROM ended ORDER BY ended.id DESC OFFSET $2 LIMIT $3) AS page ON true
            """,
            ReadStatement))
        {
            command.Parameters.Add(Smallint(TaiXiuRoundStore.GameId));
            command.Parameters.Add(Integer(skip));
            command.Parameters.Add(Integer(limit));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                tai = reader.GetInt64(0);
                xiu = reader.GetInt64(1);
                if (!reader.IsDBNull(2))
                {
                    var amount = reader.IsDBNull(4)
                        ? throw new InvalidOperationException($"Tài Xỉu's pop {reader.GetInt64(2)} popped and has no amount.")
                        : reader.GetInt64(4);
                    pops.Add((reader.GetInt64(2), reader.GetInt64(3), amount, reader.GetInt16(5), reader.GetFieldValue<DateTimeOffset>(6), reader.GetInt64(7)));
                }
            }
        }

        if (pops.Count == 0)
        {
            return new TaiXiuJackpotPage([], tai, xiu);
        }

        var winners = pops.ToDictionary(pop => pop.Id, _ => new List<TaiXiuJackpotWinnerLine>());
        await using (var command = dataSource.CreateCommand(
            """
            SELECT ranked.pop_id, ranked.display_name, ranked.stake, ranked.won
              FROM (SELECT s.pop_id, s.display_name, s.stake, s.won,
                           row_number() OVER (PARTITION BY s.pop_id ORDER BY s.won DESC, s.player_id) AS place
                      FROM game.jackpot_share AS s
                     WHERE s.pop_id = ANY ($1)) AS ranked
             WHERE ranked.place <= $2
             ORDER BY ranked.pop_id, ranked.place
            """,
            ReadStatement))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = pops.Select(pop => pop.Id).ToArray() });
            command.Parameters.Add(Integer(WinnersShown));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                winners[reader.GetInt64(0)].Add(new TaiXiuJackpotWinnerLine(reader.GetString(1), reader.GetInt64(2), reader.GetInt64(3)));
            }
        }

        return new TaiXiuJackpotPage(
            [.. pops.Select(pop => new TaiXiuJackpotPopLine(pop.Sid, pop.Gate, pop.Amount, pop.At, pop.Matched, winners[pop.Id]))], tai, xiu);
    }

    /// <summary>
    /// The pool of <c>j</c> (a row of game.jackpot_pool) as the game has told it: until the round of its newest pop is settled, what it
    /// popped; otherwise the pool.
    /// </summary>
    private static readonly string ShownAmount =
        $"""
        coalesce((SELECT p.amount
                    FROM game.jackpot_pop AS p
                    JOIN game.round AS r ON r.id = p.round_id AND r.game_id = p.game_id
                   WHERE p.game_id = j.game_id AND p.status = 2 AND r.status <> {(short)RoundStatus.Settled}
                   ORDER BY p.id DESC
                   LIMIT 1),
                 j.amount)
        """;

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };
}
