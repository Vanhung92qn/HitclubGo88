using System.Globalization;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.CoUp;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// Cờ Úp (docs/THIET-KE-CO-UP.md §7, §12): a round holds ten stakes of each of its two players in its own escrow (co_up_round_escrow,
// owner = round id) from its start to its settlement or its void, and every ledger transaction of a round references it (CoUpRound,
// round id): the start (Bet), the settlement (Settle: each player back ten stakes plus its net, the rake to the house) or the void
// (VoidRefund: each back its ten stakes). The checks hold the escrow, each player's money and the house's rake to the round's row, keep
// the round's transactions on its own accounts, and settle each round of the last days again from its moves and its arrangement.
public sealed class CoUpReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "CoUp";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.CoUpRound], [AccountKind.CoUpRoundEscrow]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.CoUpEndedRoundEscrowIsEmpty, CoUpEndedRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.CoUpLiveRoundEscrowHoldsItsStakes, CoUpLiveRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.CoUpRoundPaidEachPlayerItsNet, CoUpRoundPaidSql),
        new SqlCheck(ReconciliationCheck.CoUpHouseTookTheRake, CoUpHouseRakeSql),
        new SqlCheck(ReconciliationCheck.CoUpRoundMovesOnlyItsOwn, CoUpOwnSql),
        new SqlCheck(ReconciliationCheck.CoUpGameKeepsItsSchedule, CoUpScheduleSql),
        new CollectedCheck(
            ReconciliationCheck.CoUpRoundGotWhatItsMovesSay,
            (run, cancellationToken) => CollectCoUpResettledAsync(run.Connection, run.Transaction, run.Violations, cancellationToken)),
    ];

    // A Cờ Úp round is settled again from its moves within this window after its settlement.
    private static readonly TimeSpan CoUpResettleWindow = TimeSpan.FromDays(2);

    // A Cờ Úp round settled or refunded has emptied its escrow.
    private static readonly string CoUpEndedRoundEscrowSql = $$"""
        SELECT r.id,
               format('Co Up round %s (#%s, status %s) has ended, but its escrow holds %s', r.id, r.gn, r.status, a.balance),
               count(*) OVER ()
          FROM game.coup_round AS r
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.CoUpRoundEscrow}} AND a.owner_id = r.id
         WHERE r.status IN ({{(short)CoUpRoundStatus.Settled}}, {{(short)CoUpRoundStatus.Voided}}) AND a.balance <> 0
         ORDER BY r.id
         LIMIT $1
        """;

    // A live Cờ Úp round - played, or ended and not yet settled - holds ten stakes of each player in its escrow, no more and no less.
    private static readonly string CoUpLiveRoundEscrowSql = $$"""
        SELECT r.id,
               format('Co Up round %s (#%s, status %s): its escrow holds %s, not twenty stakes of %s', r.id, r.gn, r.status, coalesce(a.balance, 0), r.stake),
               count(*) OVER ()
          FROM game.coup_round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.CoUpRoundEscrow}} AND a.owner_id = r.id
         WHERE r.status IN ({{(short)CoUpRoundStatus.Playing}}, {{(short)CoUpRoundStatus.Ended}}) AND coalesce(a.balance, 0) <> 20 * r.stake
         ORDER BY r.id
         LIMIT $1
        """;

    // What the round's transactions moved on each player's MAIN account: its start took ten stakes; its settlement gave back ten stakes
    // and the player's net (the gainer the amount less the rake, the other minus the amount), its void ten stakes, a live round nothing.
    private static readonly string CoUpRoundPaidSql = $$"""
        SELECT r.id,
               format('Co Up round %s (#%s, status %s): %s players were not moved as it says, the first is player %s (took %s, gave back %s, it says %s and %s)',
                      r.id, r.gn, r.status, count(*), min(s.player_id), min(m.took), min(m.gave), -10 * r.stake, min(d.due)),
               count(*) OVER ()
          FROM game.coup_round AS r
         CROSS JOIN LATERAL (VALUES (1::smallint, r.red_player), (2::smallint, r.black_player)) AS s(side, player_id)
         CROSS JOIN LATERAL (SELECT coalesce(sum(e.amount) FILTER (WHERE t.kind = {{(short)TransactionKind.Bet}}), 0) AS took,
                                    coalesce(sum(e.amount) FILTER (WHERE t.kind <> {{(short)TransactionKind.Bet}}), 0) AS gave
                               FROM ledger.transaction AS t
                               JOIN ledger.entry AS e ON e.transaction_id = t.id
                               JOIN ledger.account AS a ON a.id = e.account_id
                              WHERE t.reference_kind = {{LedgerReferenceKind.CoUpRound}} AND t.reference_id = r.id
                                AND a.kind = {{(short)AccountKind.PlayerMain}} AND a.owner_id = s.player_id) AS m
         CROSS JOIN LATERAL (SELECT CASE r.status
                                        WHEN {{(short)CoUpRoundStatus.Settled}} THEN 10 * r.stake + CASE WHEN r.gainer IS NULL THEN 0
                                                                                                          WHEN r.gainer = s.side THEN r.amount - r.rake
                                                                                                          ELSE -r.amount END
                                        WHEN {{(short)CoUpRoundStatus.Voided}} THEN 10 * r.stake
                                        ELSE 0 END AS due) AS d
         WHERE m.took <> -10 * r.stake OR m.gave IS DISTINCT FROM d.due
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;

    // The house took a settled round's stored rake in its settlement, and nothing of any other round.
    private static readonly string CoUpHouseRakeSql = $$"""
        SELECT r.id,
               format('Co Up round %s (#%s, status %s): the house took %s, its rake is %s', r.id, r.gn, r.status, h.took,
                      CASE WHEN r.status = {{(short)CoUpRoundStatus.Settled}} THEN r.rake ELSE 0 END),
               count(*) OVER ()
          FROM game.coup_round AS r
         CROSS JOIN LATERAL (SELECT coalesce(sum(e.amount), 0) AS took
                               FROM ledger.transaction AS t
                               JOIN ledger.entry AS e ON e.transaction_id = t.id
                               JOIN ledger.account AS a ON a.id = e.account_id
                              WHERE t.reference_kind = {{LedgerReferenceKind.CoUpRound}} AND t.reference_id = r.id
                                AND a.kind = {{(short)AccountKind.HouseRake}}) AS h
         WHERE h.took <> CASE WHEN r.status = {{(short)CoUpRoundStatus.Settled}} THEN coalesce(r.rake, 0) ELSE 0 END
         ORDER BY r.id
         LIMIT $1
        """;

    // A Cờ Úp round's transactions are its start, its settlement or its void, and touch only its own escrow, its two players' main
    // accounts and - the settlement - the house's rake; a transaction naming a round that is not there is nobody's.
    private static readonly string CoUpOwnSql = $$"""
        WITH strange AS (
            SELECT t.reference_id AS round_id,
                   format('ledger transaction %s (kind %s) moves account %s (kind %s, owner %s) by %s', t.id, t.kind, a.id, a.kind, a.owner_id, e.amount) AS what
              FROM ledger.transaction AS t
              JOIN ledger.entry AS e ON e.transaction_id = t.id
              JOIN ledger.account AS a ON a.id = e.account_id
              LEFT JOIN game.coup_round AS r ON r.id = t.reference_id
             WHERE t.reference_kind = {{LedgerReferenceKind.CoUpRound}}
               AND NOT coalesce(
                       t.kind IN ({{(short)TransactionKind.Bet}}, {{(short)TransactionKind.Settle}}, {{(short)TransactionKind.VoidRefund}})
                       AND ((a.kind = {{(short)AccountKind.CoUpRoundEscrow}} AND a.owner_id = r.id)
                            OR (a.kind = {{(short)AccountKind.PlayerMain}} AND a.owner_id IN (r.red_player, r.black_player))
                            OR (a.kind = {{(short)AccountKind.HouseRake}} AND t.kind = {{(short)TransactionKind.Settle}})),
                       false))
        SELECT x.round_id,
               format('Co Up round %s: %s entries of its transactions are not its own, the first: %s', x.round_id, count(*), min(x.what)),
               count(*) OVER ()
          FROM strange AS x
         GROUP BY x.round_id
         ORDER BY 1
         LIMIT $1
        """;

    // No Cờ Úp round is live past the end its clocks allow: both banks spent after the preparing phase - the bank of the side to move
    // runs all through its turn, a draw offer included - or an ended round past the grace without its settlement.
    private static readonly string CoUpScheduleSql = $$"""
        SELECT r.id,
               format('Co Up round %s (#%s) is still live (status %s) %s after it was due to end: its table stands still',
                      r.id, r.gn, r.status, date_trunc('second', now() - d.due)),
               count(*) OVER ()
          FROM game.coup_round AS r
         CROSS JOIN LATERAL (SELECT CASE WHEN r.status = {{(short)CoUpRoundStatus.Ended}} THEN r.ended_at
                                         ELSE r.started_at + ({{(long)CoUpTiming.Prepare.TotalMilliseconds}} + 2 * r.bank_ms) * interval '1 millisecond'
                                    END AS due) AS d
         WHERE r.status IN ({{(short)CoUpRoundStatus.Playing}}, {{(short)CoUpRoundStatus.Ended}})
           AND now() > d.due + {{ScheduleGraceMilliseconds}} * interval '1 millisecond'
         ORDER BY r.id
         LIMIT $1
        """;

    /// <summary>
    /// <see cref="ReconciliationCheck.CoUpRoundGotWhatItsMovesSay"/>: every round settled within the window is played again from its
    /// arrangement and its moves (<see cref="CoUpStore.ResettleAsync"/>), and its stored result and money compared with what the rules give.
    /// </summary>
    /// <returns>The rounds it played again: the rows of its line in the run's timing.</returns>
    private static async Task<int> CollectCoUpResettledAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ICollection<ReconciliationViolation> violations,
        CancellationToken cancellationToken)
    {
        var rounds = await CoUpStore.ResettleAsync(connection, transaction, CoUpResettleWindow, cancellationToken).ConfigureAwait(false);
        long broken = 0;
        var listed = 0;
        foreach (var round in rounds.Where(r => r.Wrong is not null))
        {
            broken++;
            if (listed < MaxListedPerCheck)
            {
                violations.Add(new ReconciliationViolation(
                    ReconciliationCheck.CoUpRoundGotWhatItsMovesSay,
                    round.RoundId,
                    string.Create(CultureInfo.InvariantCulture, $"Co Up round {round.RoundId} (#{round.Gn}): {round.Wrong}")));
                listed++;
            }
        }

        if (broken > listed)
        {
            violations.Add(new ReconciliationViolation(
                ReconciliationCheck.CoUpRoundGotWhatItsMovesSay,
                null,
                $"{broken - listed} more violations of {ReconciliationCheck.CoUpRoundGotWhatItsMovesSay} are not listed"));
        }

        return rounds.Count;
    }
}
