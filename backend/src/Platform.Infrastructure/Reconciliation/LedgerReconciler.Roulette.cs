using System.Globalization;
using Games.Roulette;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Roulette;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// Roulette (docs/THIET-KE-ROULETTE.md §4.11), every version of the family: its rounds keep their money in their own escrow
// (roulette_round_escrow, owner = round id) and every ledger transaction of a round references it (RouletteRound, round id). The
// checks of Baccarat's (LedgerReconciler.Baccarat.cs) with Roulette's tables and kinds, read on LIVE bets — a bet a cancel took
// back has no more money in the round — and two more for what a cancel does: its records agree with each other, and a gate's
// total, which only Roulette ever lowers, is its live bets.
public sealed class RouletteReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "Roulette";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.RouletteRound], [AccountKind.RouletteRoundEscrow]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.RouletteEndedRoundEscrowIsEmpty, RouletteEndedRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.RouletteLiveRoundEscrowHoldsItsBets, RouletteLiveRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.RoulettePositionsEqualTheirBets, RoulettePositionsSql),
        new SqlCheck(ReconciliationCheck.RouletteCancelsEqualTheirBets, RouletteCancelsSql),
        new SqlCheck(ReconciliationCheck.RouletteGateTotalsEqualTheBets, RouletteGateTotalsSql),
        new SqlCheck(ReconciliationCheck.RouletteRoundPaidEachPlayerItsReturn, RouletteRoundPaidSql),
        new SqlCheck(ReconciliationCheck.RouletteGameKeepsItsSchedule, RouletteScheduleSql),
        new CollectedCheck(
            ReconciliationCheck.RouletteRoundGotWhatItsNumberSays,
            (run, cancellationToken) => CollectRouletteResettledAsync(run.Connection, run.Transaction, run.Violations, cancellationToken)),
    ];

    /// <summary>How far back rounds are settled again: as Lô Đề's draws, what this one run reads stays small.</summary>
    private static readonly TimeSpan RouletteResettleWindow = TimeSpan.FromDays(2);

    /// <summary>
    /// <see cref="ReconciliationCheck.RouletteRoundGotWhatItsNumberSays"/>: every round settled within the window is settled AGAIN by the family's rules
    /// (<see cref="RoundRules.Settle"/>) from its stored number and live bets, and each player's stored return compared with what the rules give. A round the rules
    /// refuse to read is a violation too.
    /// </summary>
    /// <returns>The rounds it settled again: the rows of its line in the run's timing.</returns>
    private static async Task<int> CollectRouletteResettledAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ICollection<ReconciliationViolation> violations,
        CancellationToken cancellationToken)
    {
        var rounds = new List<(long Id, int Number, Dictionary<long, long> Stored, List<PlacedBet> Bets)>();
        await using (var command = new NpgsqlCommand(
            $$"""
            SELECT r.id, r.result, p.player_id,
                   CASE WHEN p.stake = 0 THEN coalesce(p.returned, 0) ELSE coalesce(p.returned, -1) END,
                   b.id, b.gate, b.amount
              FROM game.roulette_round AS r
              JOIN game.roulette_round_player AS p ON p.round_id = r.id
              LEFT JOIN game.roulette_bet AS b ON b.round_id = r.id AND b.player_id = p.player_id AND b.cancelled_by IS NULL
             WHERE r.status = {{(short)RouletteRoundStatus.Settled}} AND r.settled_at > now() - $1 * interval '1 millisecond'
             ORDER BY r.id, p.player_id, b.id
            """,
            connection,
            transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)RouletteResettleWindow.TotalMilliseconds });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var id = reader.GetInt64(0);
                if (rounds.Count == 0 || rounds[^1].Id != id)
                {
                    rounds.Add((id, reader.GetInt16(1), [], []));
                }

                var player = reader.GetInt64(2);
                rounds[^1].Stored[player] = reader.GetInt64(3);
                if (!reader.IsDBNull(4))
                {
                    rounds[^1].Bets.Add(new PlacedBet(reader.GetInt64(4), player, reader.GetInt16(5), reader.GetInt64(6)));
                }
            }
        }

        long broken = 0;
        var listed = 0;
        foreach (var round in rounds)
        {
            string? detail = null;
            try
            {
                var given = RoundRules.Settle(round.Bets, round.Number).Players.ToDictionary(player => player.PlayerId, player => player.Returned);
                var wrong = round.Stored.Where(stored => given.GetValueOrDefault(stored.Key) != stored.Value).ToList();
                if (wrong.Count > 0)
                {
                    detail = string.Create(
                        CultureInfo.InvariantCulture,
                        $"Roulette round {round.Id} on {round.Number}: {wrong.Count} players store another return than the number gives, the first is player "
                        + $"{wrong[0].Key} — {wrong[0].Value} stored, {given.GetValueOrDefault(wrong[0].Key)} by the number");
                }
            }
            catch (ArgumentException unreadable)
            {
                detail = string.Create(CultureInfo.InvariantCulture, $"Roulette round {round.Id} cannot be settled again from what it stores: {unreadable.Message}");
            }

            if (detail is null)
            {
                continue;
            }

            broken++;
            if (listed < MaxListedPerCheck)
            {
                violations.Add(new ReconciliationViolation(ReconciliationCheck.RouletteRoundGotWhatItsNumberSays, round.Id, detail));
                listed++;
            }
        }

        if (broken > listed)
        {
            violations.Add(new ReconciliationViolation(
                ReconciliationCheck.RouletteRoundGotWhatItsNumberSays,
                null,
                $"{broken - listed} more violations of {ReconciliationCheck.RouletteRoundGotWhatItsNumberSays} are not listed"));
        }

        return rounds.Count;
    }

    // A Roulette round settled or refunded has emptied its escrow.
    private static readonly string RouletteEndedRoundEscrowSql = $$"""
        SELECT r.id,
               format('Roulette round %s (#%s, status %s) has ended, but its escrow holds %s', r.id, r.gn, r.status, a.balance),
               count(*) OVER ()
          FROM game.roulette_round AS r
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.RouletteRoundEscrow}} AND a.owner_id = r.id
         WHERE r.status IN ({{(short)RouletteRoundStatus.Settled}}, {{(short)RouletteRoundStatus.Voided}}) AND a.balance <> 0
         ORDER BY r.id
         LIMIT $1
        """;

    // A live Roulette round's escrow holds exactly its live bets, and its positions hold them too: the three records of its stakes.
    private static readonly string RouletteLiveRoundEscrowSql = $$"""
        SELECT r.id,
               format('Roulette round %s (#%s, status %s): its escrow holds %s, its live bets sum to %s, its positions to %s',
                      r.id, r.gn, r.status, coalesce(a.balance, 0), b.total, p.total),
               count(*) OVER ()
          FROM game.roulette_round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.RouletteRoundEscrow}} AND a.owner_id = r.id
         CROSS JOIN LATERAL (SELECT coalesce(sum(bet.amount), 0) AS total FROM game.roulette_bet AS bet WHERE bet.round_id = r.id AND bet.cancelled_by IS NULL) AS b
         CROSS JOIN LATERAL (SELECT coalesce(sum(pos.stake), 0) AS total FROM game.roulette_round_player AS pos WHERE pos.round_id = r.id) AS p
         WHERE r.status IN ({{(short)RouletteRoundStatus.Open}}, {{(short)RouletteRoundStatus.Closed}}, {{(short)RouletteRoundStatus.Voiding}})
           AND (coalesce(a.balance, 0) <> b.total OR b.total <> p.total)
         ORDER BY r.id
         LIMIT $1
        """;

    // Every position's stake is the sum of its player's live bets in the round, both ways.
    private const string RoulettePositionsSql = """
        SELECT coalesce(p.round_id, b.round_id),
               format('Roulette round %s: %s players hold a position that is not the sum of their live bets, the first is player %s',
                      coalesce(p.round_id, b.round_id), count(*), min(coalesce(p.player_id, b.player_id))),
               count(*) OVER ()
          FROM game.roulette_round_player AS p
          FULL JOIN (SELECT bet.round_id, bet.player_id, sum(bet.amount) AS amount
                       FROM game.roulette_bet AS bet
                      WHERE bet.cancelled_by IS NULL
                      GROUP BY bet.round_id, bet.player_id) AS b
                 ON b.round_id = p.round_id AND b.player_id = p.player_id
         WHERE coalesce(p.stake, 0) <> coalesce(b.amount, 0)
         GROUP BY coalesce(p.round_id, b.round_id)
         ORDER BY 1
         LIMIT $1
        """;

    // What a position says was cancelled = what its cancels gave back = the bets they marked; and each cancel is its own bets.
    private const string RouletteCancelsSql = """
        SELECT p.round_id,
               format('Roulette round %s, player %s: the position says %s was cancelled, its cancels gave back %s, the bets they marked sum to %s',
                      p.round_id, p.player_id, p.cancelled, coalesce(c.amount, 0), coalesce(b.amount, 0)),
               count(*) OVER ()
          FROM game.roulette_round_player AS p
          LEFT JOIN (SELECT x.round_id, x.player_id, sum(x.amount) AS amount
                       FROM game.roulette_cancel AS x
                      GROUP BY x.round_id, x.player_id) AS c
                 ON c.round_id = p.round_id AND c.player_id = p.player_id
          LEFT JOIN (SELECT bet.round_id, bet.player_id, sum(bet.amount) AS amount
                       FROM game.roulette_bet AS bet
                      WHERE bet.cancelled_by IS NOT NULL
                      GROUP BY bet.round_id, bet.player_id) AS b
                 ON b.round_id = p.round_id AND b.player_id = p.player_id
         WHERE p.cancelled <> coalesce(c.amount, 0) OR p.cancelled <> coalesce(b.amount, 0)
            OR EXISTS (SELECT 1
                         FROM game.roulette_cancel AS one
                        WHERE one.round_id = p.round_id AND one.player_id = p.player_id
                          AND one.amount <> (SELECT coalesce(sum(own.amount), 0) FROM game.roulette_bet AS own WHERE own.cancelled_by = one.id))
         ORDER BY p.round_id, p.player_id
         LIMIT $1
        """;

    // Every gate total is the sum of the gate's live bets, both ways (a total a cancel emptied stays at 0).
    private const string RouletteGateTotalsSql = """
        SELECT coalesce(g.round_id, b.round_id),
               format('Roulette round %s: gate %s says %s, its live bets sum to %s',
                      coalesce(g.round_id, b.round_id), coalesce(g.gate, b.gate), coalesce(g.stake, 0), coalesce(b.amount, 0)),
               count(*) OVER ()
          FROM game.roulette_round_gate AS g
          FULL JOIN (SELECT bet.round_id, bet.gate, sum(bet.amount) AS amount
                       FROM game.roulette_bet AS bet
                      WHERE bet.cancelled_by IS NULL
                      GROUP BY bet.round_id, bet.gate) AS b
                 ON b.round_id = g.round_id AND b.gate = g.gate
         WHERE coalesce(g.stake, 0) <> coalesce(b.amount, 0)
         ORDER BY 1
         LIMIT $1
        """;

    // What the ledger did to each player's MAIN account in a round, against its rows: debited all they ever bet, credited what
    // they cancelled — and what the round stored for them: a settled round its return (every player left with a stake has one),
    // a refunded round the stake, a live round nothing yet. A loser is credited nothing, and has no entry for it.
    private static readonly string RouletteRoundPaidSql = $$"""
        SELECT r.id,
               format('Roulette round %s (#%s, status %s): %s players were not moved as their position says, the first is player %s',
                      r.id, r.gn, r.status, count(*), min(p.player_id)),
               count(*) OVER ()
          FROM game.roulette_round AS r
          JOIN game.roulette_round_player AS p ON p.round_id = r.id
          LEFT JOIN (SELECT t.reference_id AS round_id, a.owner_id AS player_id,
                            sum(e.amount) FILTER (WHERE e.amount > 0) AS credited,
                            sum(-e.amount) FILTER (WHERE e.amount < 0) AS debited
                       FROM ledger.transaction AS t
                       JOIN ledger.entry AS e ON e.transaction_id = t.id
                       JOIN ledger.account AS a ON a.id = e.account_id
                      WHERE t.reference_kind = {{LedgerReferenceKind.RouletteRound}}
                        AND a.kind = {{(short)AccountKind.PlayerMain}}
                      GROUP BY t.reference_id, a.owner_id) AS moved
                 ON moved.round_id = r.id AND moved.player_id = p.player_id
         WHERE coalesce(moved.debited, 0) <> p.stake + p.cancelled
            OR (r.status = {{(short)RouletteRoundStatus.Settled}}
                AND ((p.stake > 0 AND p.returned IS NULL) OR coalesce(moved.credited, 0) <> p.cancelled + coalesce(p.returned, 0)))
            OR (r.status = {{(short)RouletteRoundStatus.Voided}} AND coalesce(moved.credited, 0) <> p.cancelled + p.stake)
            OR (r.status NOT IN ({{(short)RouletteRoundStatus.Settled}}, {{(short)RouletteRoundStatus.Voided}})
                AND (p.returned IS NOT NULL OR coalesce(moved.credited, 0) <> p.cancelled))
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;

    // A Roulette round still live past its settlement time and the grace: nobody settles or refunds it, its stakes sit in its
    // escrow and the game stands still (one round live at a time). now(): the snapshot's own time.
    private static readonly string RouletteScheduleSql = $$"""
        SELECT r.id,
               format('Roulette round %s (#%s) is still live (status %s) %s after it was due to settle: the game stands still',
                      r.id, r.gn, r.status, date_trunc('second', now() - r.settles_at)),
               count(*) OVER ()
          FROM game.roulette_round AS r
         WHERE r.status IN ({{(short)RouletteRoundStatus.Open}}, {{(short)RouletteRoundStatus.Closed}}, {{(short)RouletteRoundStatus.Voiding}})
           AND now() > r.settles_at + {{ScheduleGraceMilliseconds}} * interval '1 millisecond'
         ORDER BY r.id
         LIMIT $1
        """;
}
