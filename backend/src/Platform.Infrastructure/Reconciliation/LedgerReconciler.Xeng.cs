using System.Globalization;
using Games.Xeng;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Xeng;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// Xèng (docs/THIET-KE-XENG.md §4.9), every version of the family: its rounds keep their money in their own escrow
// (xeng_round_escrow, owner = round id) and every ledger transaction of a round references it (XengRound, round id). Roulette's
// checks (LedgerReconciler.Roulette.cs) on Xèng's tables, without the cancels Xèng does not have: a bet stays in its round, a gate
// total and a position only grow.
public sealed class XengReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "Xeng";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.XengRound], [AccountKind.XengRoundEscrow]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.XengEndedRoundEscrowIsEmpty, XengEndedRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.XengLiveRoundEscrowHoldsItsBets, XengLiveRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.XengPositionsEqualTheirBets, XengPositionsSql),
        new SqlCheck(ReconciliationCheck.XengGateTotalsEqualTheBets, XengGateTotalsSql),
        new SqlCheck(ReconciliationCheck.XengRoundPaidEachPlayerItsReturn, XengRoundPaidSql),
        new SqlCheck(ReconciliationCheck.XengGameKeepsItsSchedule, XengScheduleSql),
        new CollectedCheck(
            ReconciliationCheck.XengRoundGotWhatItsResultSays,
            (run, cancellationToken) => CollectXengResettledAsync(run.Connection, run.Transaction, run.Violations, cancellationToken)),
    ];

    /// <summary>How far back rounds are settled again: as Roulette's, what this one run reads stays small.</summary>
    private static readonly TimeSpan XengResettleWindow = TimeSpan.FromDays(2);

    /// <summary>
    /// <see cref="ReconciliationCheck.XengRoundGotWhatItsResultSays"/>: every round settled within the window is settled AGAIN by the family's rules
    /// (<see cref="RoundRules.Settle"/>) from its stored score and cells and its bets, and each player's stored return compared with what the rules give. A round
    /// the rules refuse to read is a violation too.
    /// </summary>
    /// <returns>The rounds it settled again: the rows of its line in the run's timing.</returns>
    private static async Task<int> CollectXengResettledAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ICollection<ReconciliationViolation> violations,
        CancellationToken cancellationToken)
    {
        var rounds = new List<(long Id, int Score, int[] Cells, Dictionary<long, long> Stored, List<PlacedBet> Bets)>();
        await using (var command = new NpgsqlCommand(
            $$"""
            SELECT r.id, r.score, r.cells, p.player_id, coalesce(p.returned, -1), b.id, b.gate, b.amount
              FROM game.xeng_round AS r
              JOIN game.xeng_round_player AS p ON p.round_id = r.id
              LEFT JOIN game.xeng_bet AS b ON b.round_id = r.id AND b.player_id = p.player_id
             WHERE r.status = {{(short)XengRoundStatus.Settled}} AND r.settled_at > now() - $1 * interval '1 millisecond'
             ORDER BY r.id, p.player_id, b.id
            """,
            connection,
            transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)XengResettleWindow.TotalMilliseconds });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var id = reader.GetInt64(0);
                if (rounds.Count == 0 || rounds[^1].Id != id)
                {
                    // A settled round always has its result (V250); a row without one is told below, as a round the rules cannot read.
                    rounds.Add((
                        id,
                        reader.IsDBNull(1) ? 0 : reader.GetInt16(1),
                        reader.IsDBNull(2) ? [] : [.. reader.GetFieldValue<short?[]>(2).Select(cell => cell ?? 0)],
                        [],
                        []));
                }

                var player = reader.GetInt64(3);
                rounds[^1].Stored[player] = reader.GetInt64(4);
                if (!reader.IsDBNull(5))
                {
                    rounds[^1].Bets.Add(new PlacedBet(reader.GetInt64(5), player, reader.GetInt16(6), reader.GetInt64(7)));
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
                var result = RoundResult.Of(round.Score, round.Cells);
                // Read player by player; the rules take the bets in placement order.
                var given = RoundRules.Settle([.. round.Bets.OrderBy(bet => bet.BetId)], result)
                    .Players.ToDictionary(player => player.PlayerId, player => player.Returned);
                var wrong = round.Stored.Where(stored => !given.TryGetValue(stored.Key, out var returned) || returned != stored.Value).ToList();
                if (wrong.Count > 0)
                {
                    detail = string.Create(
                        CultureInfo.InvariantCulture,
                        $"Xeng round {round.Id} on score {round.Score}, cells {string.Join(',', round.Cells)}: {wrong.Count} players store another return than the result "
                        + $"gives, the first is player {wrong[0].Key} — {wrong[0].Value} stored, {given.GetValueOrDefault(wrong[0].Key)} by the result");
                }
            }
            catch (ArgumentException unreadable)
            {
                detail = string.Create(CultureInfo.InvariantCulture, $"Xeng round {round.Id} cannot be settled again from what it stores: {unreadable.Message}");
            }

            if (detail is null)
            {
                continue;
            }

            broken++;
            if (listed < MaxListedPerCheck)
            {
                violations.Add(new ReconciliationViolation(ReconciliationCheck.XengRoundGotWhatItsResultSays, round.Id, detail));
                listed++;
            }
        }

        if (broken > listed)
        {
            violations.Add(new ReconciliationViolation(
                ReconciliationCheck.XengRoundGotWhatItsResultSays,
                null,
                $"{broken - listed} more violations of {ReconciliationCheck.XengRoundGotWhatItsResultSays} are not listed"));
        }

        return rounds.Count;
    }

    // A Xèng round settled or refunded has emptied its escrow.
    private static readonly string XengEndedRoundEscrowSql = $$"""
        SELECT r.id,
               format('Xeng round %s (#%s, status %s) has ended, but its escrow holds %s', r.id, r.gn, r.status, a.balance),
               count(*) OVER ()
          FROM game.xeng_round AS r
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.XengRoundEscrow}} AND a.owner_id = r.id
         WHERE r.status IN ({{(short)XengRoundStatus.Settled}}, {{(short)XengRoundStatus.Voided}}) AND a.balance <> 0
         ORDER BY r.id
         LIMIT $1
        """;

    // A live Xèng round's escrow holds exactly its bets, and its positions hold them too: the three records of its stakes.
    private static readonly string XengLiveRoundEscrowSql = $$"""
        SELECT r.id,
               format('Xeng round %s (#%s, status %s): its escrow holds %s, its bets sum to %s, its positions to %s',
                      r.id, r.gn, r.status, coalesce(a.balance, 0), b.total, p.total),
               count(*) OVER ()
          FROM game.xeng_round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.XengRoundEscrow}} AND a.owner_id = r.id
         CROSS JOIN LATERAL (SELECT coalesce(sum(bet.amount), 0) AS total FROM game.xeng_bet AS bet WHERE bet.round_id = r.id) AS b
         CROSS JOIN LATERAL (SELECT coalesce(sum(pos.stake), 0) AS total FROM game.xeng_round_player AS pos WHERE pos.round_id = r.id) AS p
         WHERE r.status IN ({{(short)XengRoundStatus.Open}}, {{(short)XengRoundStatus.Closed}}, {{(short)XengRoundStatus.Voiding}})
           AND (coalesce(a.balance, 0) <> b.total OR b.total <> p.total)
         ORDER BY r.id
         LIMIT $1
        """;

    // Every position's stake is the sum of its player's bets in the round, both ways.
    private const string XengPositionsSql = """
        SELECT coalesce(p.round_id, b.round_id),
               format('Xeng round %s: %s players hold a position that is not the sum of their bets, the first is player %s',
                      coalesce(p.round_id, b.round_id), count(*), min(coalesce(p.player_id, b.player_id))),
               count(*) OVER ()
          FROM game.xeng_round_player AS p
          FULL JOIN (SELECT bet.round_id, bet.player_id, sum(bet.amount) AS amount
                       FROM game.xeng_bet AS bet
                      GROUP BY bet.round_id, bet.player_id) AS b
                 ON b.round_id = p.round_id AND b.player_id = p.player_id
         WHERE coalesce(p.stake, 0) <> coalesce(b.amount, 0)
         GROUP BY coalesce(p.round_id, b.round_id)
         ORDER BY 1
         LIMIT $1
        """;

    // Every gate total is the sum of the gate's bets, both ways.
    private const string XengGateTotalsSql = """
        SELECT coalesce(g.round_id, b.round_id),
               format('Xeng round %s: gate %s says %s, its bets sum to %s',
                      coalesce(g.round_id, b.round_id), coalesce(g.gate, b.gate), coalesce(g.stake, 0), coalesce(b.amount, 0)),
               count(*) OVER ()
          FROM game.xeng_round_gate AS g
          FULL JOIN (SELECT bet.round_id, bet.gate, sum(bet.amount) AS amount
                       FROM game.xeng_bet AS bet
                      GROUP BY bet.round_id, bet.gate) AS b
                 ON b.round_id = g.round_id AND b.gate = g.gate
         WHERE coalesce(g.stake, 0) <> coalesce(b.amount, 0)
         ORDER BY 1
         LIMIT $1
        """;

    // What the ledger did to each player's MAIN account in a round, against its rows: debited what they staked — and credited
    // what the round stored for them: a settled round its return (every position has one), a refunded round the stake, a live
    // round nothing yet. A loser is credited nothing, and has no entry for it. Both ways: a main account the round's
    // transactions moved without a position in it is told too.
    private static readonly string XengRoundPaidSql = $$"""
        SELECT r.id,
               format('Xeng round %s (#%s, status %s): %s players were not moved as their position says, the first is player %s',
                      r.id, r.gn, r.status, count(*), min(coalesce(p.player_id, moved.player_id))),
               count(*) OVER ()
          FROM (SELECT t.reference_id AS round_id, a.owner_id AS player_id,
                       sum(e.amount) FILTER (WHERE e.amount > 0) AS credited,
                       sum(-e.amount) FILTER (WHERE e.amount < 0) AS debited
                  FROM ledger.transaction AS t
                  JOIN ledger.entry AS e ON e.transaction_id = t.id
                  JOIN ledger.account AS a ON a.id = e.account_id
                 WHERE t.reference_kind = {{LedgerReferenceKind.XengRound}}
                   AND a.kind = {{(short)AccountKind.PlayerMain}}
                 GROUP BY t.reference_id, a.owner_id) AS moved
          FULL JOIN game.xeng_round_player AS p ON p.round_id = moved.round_id AND p.player_id = moved.player_id
          JOIN game.xeng_round AS r ON r.id = coalesce(p.round_id, moved.round_id)
         WHERE p.player_id IS NULL
            OR coalesce(moved.debited, 0) <> p.stake
            OR (r.status = {{(short)XengRoundStatus.Settled}} AND (p.returned IS NULL OR coalesce(moved.credited, 0) <> p.returned))
            OR (r.status = {{(short)XengRoundStatus.Voided}} AND coalesce(moved.credited, 0) <> p.stake)
            OR (r.status NOT IN ({{(short)XengRoundStatus.Settled}}, {{(short)XengRoundStatus.Voided}})
                AND (p.returned IS NOT NULL OR coalesce(moved.credited, 0) <> 0))
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;

    // A Xèng round still live past its settlement time and the grace: nobody settles or refunds it, its stakes sit in its escrow
    // and the game stands still (one round live at a time). now(): the snapshot's own time.
    private static readonly string XengScheduleSql = $$"""
        SELECT r.id,
               format('Xeng round %s (#%s) is still live (status %s) %s after it was due to settle: the game stands still',
                      r.id, r.gn, r.status, date_trunc('second', now() - r.settles_at)),
               count(*) OVER ()
          FROM game.xeng_round AS r
         WHERE r.status IN ({{(short)XengRoundStatus.Open}}, {{(short)XengRoundStatus.Closed}}, {{(short)XengRoundStatus.Voiding}})
           AND now() > r.settles_at + {{ScheduleGraceMilliseconds}} * interval '1 millisecond'
         ORDER BY r.id
         LIMIT $1
        """;
}
