using System.Globalization;
using Games.Keno.TwentyOfEighty;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Keno.TwentyOfEighty;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// Keno 2415 (docs/cong/go88/HOP-DONG-KENO.md; the money path of KenoTwentyOfEightyRoundStore): its rounds keep their money in their own escrow
// (keno_twenty_of_eighty_round_escrow, owner = round id) and every ledger transaction of a round references it (KenoTwentyOfEightyRound, round
// id).
public sealed class KenoTwentyOfEightyReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "KenoTwentyOfEighty";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } =
        new([LedgerReferenceKind.KenoTwentyOfEightyRound], [AccountKind.KenoTwentyOfEightyRoundEscrow]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.KenoTwentyOfEightyEndedRoundEscrowIsEmpty, EndedRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.KenoTwentyOfEightyLiveRoundEscrowHoldsItsBets, LiveRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.KenoTwentyOfEightyPositionsEqualTheirBets, PositionsSql),
        new SqlCheck(ReconciliationCheck.KenoTwentyOfEightyRoundPaidEachPlayerItsReturn, RoundPaidSql),
        new SqlCheck(ReconciliationCheck.KenoTwentyOfEightyGameKeepsItsSchedule, ScheduleSql),
        new CollectedCheck(
            ReconciliationCheck.KenoTwentyOfEightyRoundGotWhatItsBallsSay,
            (run, cancellationToken) => CollectResettledAsync(run.Connection, run.Transaction, run.Violations, cancellationToken)),
    ];

    /// <summary>How far back rounds are settled again: what this one run reads stays small.</summary>
    private static readonly TimeSpan ResettleWindow = TimeSpan.FromDays(2);

    /// <summary>
    /// <see cref="ReconciliationCheck.KenoTwentyOfEightyRoundGotWhatItsBallsSay"/>: every round settled within the window is settled AGAIN by the
    /// version's rules (<see cref="TwentyOfEightyRules.Settle"/>) from its stored balls and bets — each bet at the rate it was taken at —, and
    /// each player's stored return compared with what the rules give. A round the rules refuse to read — balls that are not twenty different of
    /// the eighty — is a violation too.
    /// </summary>
    /// <returns>The rounds it settled again: the rows of its line in the run's timing.</returns>
    private static async Task<int> CollectResettledAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ICollection<ReconciliationViolation> violations,
        CancellationToken cancellationToken)
    {
        var rounds = new Dictionary<long, (short[] Balls, Dictionary<long, long> Stored, List<TwentyOfEightyPlacedBet> Bets)>();
        var window = new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)ResettleWindow.TotalMilliseconds };
        await using (var command = new NpgsqlCommand(
            $"""
            SELECT r.id, r.balls, p.player_id, coalesce(p.returned, -1)
              FROM game.keno_twenty_of_eighty_round AS r
              JOIN game.keno_twenty_of_eighty_round_player AS p ON p.round_id = r.id
             WHERE r.status = {(short)KenoTwentyOfEightyRoundStatus.Settled} AND r.settled_at > now() - $1 * interval '1 millisecond'
             ORDER BY r.id, p.player_id
            """,
            connection,
            transaction))
        {
            command.Parameters.Add(window);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var id = reader.GetInt64(0);
                if (!rounds.TryGetValue(id, out var round))
                {
                    rounds[id] = round = (reader.IsDBNull(1) ? [] : reader.GetFieldValue<short[]>(1), [], []);
                }

                round.Stored[reader.GetInt64(2)] = reader.GetInt64(3);
            }
        }

        if (rounds.Count == 0)
        {
            return 0;
        }

        await using (var command = new NpgsqlCommand(
            """
            SELECT b.round_id, b.player_id, b.bet_type, b.amount, b.rate
              FROM game.keno_twenty_of_eighty_bet AS b
             WHERE b.round_id = ANY ($1)
             ORDER BY b.round_id, b.id
            """,
            connection,
            transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = rounds.Keys.ToArray() });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rounds[reader.GetInt64(0)].Bets.Add(new TwentyOfEightyPlacedBet(
                    reader.GetInt64(1), (TwentyOfEightyBetType)reader.GetInt16(2), reader.GetInt64(3), reader.GetInt16(4)));
            }
        }

        long broken = 0;
        var listed = 0;
        foreach (var (id, round) in rounds.OrderBy(pair => pair.Key))
        {
            string? detail = null;
            try
            {
                var balls = TwentyOfEightyDraw.FromOrder(round.Balls.Select(ball => (int)ball));
                var given = TwentyOfEightyRules.Settle(balls, round.Bets).ReturnedByPlayer;
                var wrong = round.Stored.Where(stored => given.GetValueOrDefault(stored.Key, -1) != stored.Value).ToList();
                if (wrong.Count > 0)
                {
                    detail = string.Create(
                        CultureInfo.InvariantCulture,
                        $"Keno 2415 round {id}: {wrong.Count} players store another return than its balls give, the first is player "
                        + $"{wrong[0].Key} — {wrong[0].Value} stored, {given.GetValueOrDefault(wrong[0].Key, -1)} by the balls");
                }
            }
            catch (ArgumentException unreadable)
            {
                detail = string.Create(CultureInfo.InvariantCulture, $"Keno 2415 round {id} cannot be settled again from what it stores: {unreadable.Message}");
            }

            if (detail is null)
            {
                continue;
            }

            broken++;
            if (listed < MaxListedPerCheck)
            {
                violations.Add(new ReconciliationViolation(ReconciliationCheck.KenoTwentyOfEightyRoundGotWhatItsBallsSay, id, detail));
                listed++;
            }
        }

        if (broken > listed)
        {
            violations.Add(new ReconciliationViolation(
                ReconciliationCheck.KenoTwentyOfEightyRoundGotWhatItsBallsSay,
                null,
                $"{broken - listed} more violations of {ReconciliationCheck.KenoTwentyOfEightyRoundGotWhatItsBallsSay} are not listed"));
        }

        return rounds.Count;
    }

    // A round settled or refunded has emptied its escrow.
    private static readonly string EndedRoundEscrowSql = $$"""
        SELECT r.id,
               format('Keno 2415 round %s (#%s, status %s) has ended, but its escrow holds %s', r.id, r.counter, r.status, a.balance),
               count(*) OVER ()
          FROM game.keno_twenty_of_eighty_round AS r
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.KenoTwentyOfEightyRoundEscrow}} AND a.owner_id = r.id
         WHERE r.status IN ({{(short)KenoTwentyOfEightyRoundStatus.Settled}}, {{(short)KenoTwentyOfEightyRoundStatus.Voided}}) AND a.balance <> 0
         ORDER BY r.id
         LIMIT $1
        """;

    // A live round's escrow holds exactly its bets, and its positions hold them too: the three records of its stakes.
    private static readonly string LiveRoundEscrowSql = $$"""
        SELECT r.id,
               format('Keno 2415 round %s (#%s, status %s): its escrow holds %s, its bets sum to %s, its positions to %s',
                      r.id, r.counter, r.status, coalesce(a.balance, 0), b.total, p.total),
               count(*) OVER ()
          FROM game.keno_twenty_of_eighty_round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.KenoTwentyOfEightyRoundEscrow}} AND a.owner_id = r.id
         CROSS JOIN LATERAL (SELECT coalesce(sum(bet.amount), 0) AS total FROM game.keno_twenty_of_eighty_bet AS bet WHERE bet.round_id = r.id) AS b
         CROSS JOIN LATERAL (SELECT coalesce(sum(pos.stake), 0) AS total FROM game.keno_twenty_of_eighty_round_player AS pos WHERE pos.round_id = r.id) AS p
         WHERE r.status IN ({{(short)KenoTwentyOfEightyRoundStatus.Open}}, {{(short)KenoTwentyOfEightyRoundStatus.Closed}}, {{(short)KenoTwentyOfEightyRoundStatus.Voiding}})
           AND (coalesce(a.balance, 0) <> b.total OR b.total <> p.total)
         ORDER BY r.id
         LIMIT $1
        """;

    // Every position's stake is the sum of its player's bets in the round, both ways.
    private const string PositionsSql = """
        SELECT coalesce(p.round_id, s.round_id),
               format('Keno 2415 round %s: %s players hold a position that is not the sum of their bets, the first is player %s',
                      coalesce(p.round_id, s.round_id), count(*), min(coalesce(p.player_id, s.player_id))),
               count(*) OVER ()
          FROM game.keno_twenty_of_eighty_round_player AS p
          FULL JOIN (SELECT bet.round_id, bet.player_id, sum(bet.amount) AS amount
                       FROM game.keno_twenty_of_eighty_bet AS bet
                      GROUP BY bet.round_id, bet.player_id) AS s
                 ON s.round_id = p.round_id AND s.player_id = p.player_id
         WHERE coalesce(p.stake, 0) <> coalesce(s.amount, 0)
         GROUP BY coalesce(p.round_id, s.round_id)
         ORDER BY 1
         LIMIT $1
        """;

    // What the ledger did to each player's MAIN account in a round, against its rows: debited all they staked, and credited what the round
    // stored for them — a settled round its return (every player of it has one), a refunded round the stake, a live round nothing yet. A loser
    // is credited nothing, and has no entry for it.
    //
    // And the other way (the lead's review of Bát Môn, 2026-12-17: the same hole here): every entry of a round's transaction made in the
    // window (HouseFundWindowOpens, LedgerReconciler.Window.cs) is on the main account of one of its players, on its own escrow or on the
    // house's capital — the only accounts its bets, settlement and refund move (KenoTwentyOfEightyRoundStore). The first half reads the
    // players' main accounts alone: an entry paying someone with no position in the round, or any other account, or a transaction naming no
    // round, passes it. Listed by the transaction, under its round's reference.
    private static readonly string RoundPaidSql = $$"""
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (SELECT r.id AS subject,
                       format('Keno 2415 round %s (#%s, status %s): %s players were not moved as their position says, the first is player %s',
                              r.id, r.counter, r.status, count(*), min(p.player_id)) AS detail
                  FROM game.keno_twenty_of_eighty_round AS r
                  JOIN game.keno_twenty_of_eighty_round_player AS p ON p.round_id = r.id
                  LEFT JOIN (SELECT t.reference_id AS round_id, a.owner_id AS player_id,
                                    sum(e.amount) FILTER (WHERE e.amount > 0) AS credited,
                                    sum(-e.amount) FILTER (WHERE e.amount < 0) AS debited
                               FROM ledger.transaction AS t
                               JOIN ledger.entry AS e ON e.transaction_id = t.id
                               JOIN ledger.account AS a ON a.id = e.account_id
                              WHERE t.reference_kind = {{LedgerReferenceKind.KenoTwentyOfEightyRound}}
                                AND a.kind = {{(short)AccountKind.PlayerMain}}
                              GROUP BY t.reference_id, a.owner_id) AS moved
                         ON moved.round_id = r.id AND moved.player_id = p.player_id
                 WHERE coalesce(moved.debited, 0) <> p.stake
                    OR (r.status = {{(short)KenoTwentyOfEightyRoundStatus.Settled}} AND (p.returned IS NULL OR coalesce(moved.credited, 0) <> p.returned))
                    OR (r.status = {{(short)KenoTwentyOfEightyRoundStatus.Voided}} AND coalesce(moved.credited, 0) <> p.stake)
                    OR (r.status NOT IN ({{(short)KenoTwentyOfEightyRoundStatus.Settled}}, {{(short)KenoTwentyOfEightyRoundStatus.Voided}})
                        AND (p.returned IS NOT NULL OR coalesce(moved.credited, 0) <> 0))
                 GROUP BY r.id
                UNION ALL
                SELECT t.reference_id,
                       format('Keno 2415 round %s%s: ledger transaction %s moves %s accounts that are none of its players'' main accounts, its escrow or the house''s capital, the first is account %s (kind %s, owner %s) by %s',
                              t.reference_id, CASE WHEN r.id IS NULL THEN ' (no such round)' ELSE '' END, t.id, count(*),
                              (array_agg(a.id ORDER BY a.id))[1], (array_agg(a.kind ORDER BY a.id))[1],
                              (array_agg(a.owner_id ORDER BY a.id))[1], (array_agg(e.amount ORDER BY a.id))[1])
                  FROM ledger.transaction AS t
                  JOIN ledger.entry AS e ON e.transaction_id = t.id
                  JOIN ledger.account AS a ON a.id = e.account_id
                  LEFT JOIN game.keno_twenty_of_eighty_round AS r ON r.id = t.reference_id
                 WHERE t.reference_kind = {{LedgerReferenceKind.KenoTwentyOfEightyRound}} AND t.created_at >= {{HouseFundWindowOpens}}
                   AND (r.id IS NULL
                        OR NOT (a.kind = {{(short)AccountKind.HouseCapital}}
                                OR (a.kind = {{(short)AccountKind.KenoTwentyOfEightyRoundEscrow}} AND a.owner_id = r.id)
                                OR (a.kind = {{(short)AccountKind.PlayerMain}}
                                    AND EXISTS (SELECT 1
                                                  FROM game.keno_twenty_of_eighty_round_player AS p
                                                 WHERE p.round_id = r.id AND p.player_id = a.owner_id))))
                 GROUP BY t.reference_id, r.id, t.id) AS v
         ORDER BY v.subject
         LIMIT $1
        """;

    // No round is still live past its settlement time and the grace: its stakes would sit in its escrow.
    private static readonly string ScheduleSql = $$"""
        SELECT r.id,
               format('Keno 2415 round %s (#%s) is still live (status %s) %s after it was due to settle: the game stands still',
                      r.id, r.counter, r.status, date_trunc('second', now() - r.settles_at)),
               count(*) OVER ()
          FROM game.keno_twenty_of_eighty_round AS r
         WHERE r.status IN ({{(short)KenoTwentyOfEightyRoundStatus.Open}}, {{(short)KenoTwentyOfEightyRoundStatus.Closed}}, {{(short)KenoTwentyOfEightyRoundStatus.Voiding}})
           AND now() > r.settles_at + {{ScheduleGraceMilliseconds}} * interval '1 millisecond'
         ORDER BY r.id
         LIMIT $1
        """;
}
