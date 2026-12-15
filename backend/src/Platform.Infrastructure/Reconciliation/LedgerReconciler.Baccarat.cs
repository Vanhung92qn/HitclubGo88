using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Baccarat;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// Baccarat (docs/THIET-KE-BACCARAT.md §4.9), every version of the family: its rounds keep their money in their own escrow
// (baccarat_round_escrow, owner = round id) and every ledger transaction of a round references it (BaccaratRound, round
// id). The same five checks as Rồng Hổ's (LedgerReconciler.RongHo.cs), with Baccarat's tables and kinds: a tie's Player
// and Banker refunds are part of a settled round's stored return, so "paid what its position says" holds them too. That
// the coup is one the tableau deals is not a query here: no round is read without it (BaccaratRoundStore reads every coup
// through Games.Baccarat.Coup, which refuses another), so a round holding one stops, loudly, before any money moves; its
// MD5 is V150's CHECK.
public sealed class BaccaratReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "Baccarat";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.BaccaratRound], [AccountKind.BaccaratRoundEscrow]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.BaccaratEndedRoundEscrowIsEmpty, BaccaratEndedRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.BaccaratLiveRoundEscrowHoldsItsBets, BaccaratLiveRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.BaccaratPositionsEqualTheirBets, BaccaratPositionsSql),
        new SqlCheck(ReconciliationCheck.BaccaratRoundPaidEachPlayerItsReturn, BaccaratRoundPaidSql),
        new SqlCheck(ReconciliationCheck.BaccaratGameKeepsItsSchedule, BaccaratScheduleSql),
    ];

    // A Baccarat round settled or refunded has emptied its escrow.
    private static readonly string BaccaratEndedRoundEscrowSql = $$"""
        SELECT r.id,
               format('Baccarat round %s (#%s, status %s) has ended, but its escrow holds %s', r.id, r.gn, r.status, a.balance),
               count(*) OVER ()
          FROM game.baccarat_round AS r
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.BaccaratRoundEscrow}} AND a.owner_id = r.id
         WHERE r.status IN ({{(short)BaccaratRoundStatus.Settled}}, {{(short)BaccaratRoundStatus.Voided}}) AND a.balance <> 0
         ORDER BY r.id
         LIMIT $1
        """;

    // A live Baccarat round's escrow holds exactly its bets, and its positions hold them too: the three records of its stakes.
    private static readonly string BaccaratLiveRoundEscrowSql = $$"""
        SELECT r.id,
               format('Baccarat round %s (#%s, status %s): its escrow holds %s, its bets sum to %s, its positions to %s',
                      r.id, r.gn, r.status, coalesce(a.balance, 0), b.total, p.total),
               count(*) OVER ()
          FROM game.baccarat_round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.BaccaratRoundEscrow}} AND a.owner_id = r.id
         CROSS JOIN LATERAL (SELECT coalesce(sum(bet.amount), 0) AS total FROM game.baccarat_bet AS bet WHERE bet.round_id = r.id) AS b
         CROSS JOIN LATERAL (SELECT coalesce(sum(pos.stake), 0) AS total FROM game.baccarat_round_player AS pos WHERE pos.round_id = r.id) AS p
         WHERE r.status IN ({{(short)BaccaratRoundStatus.Open}}, {{(short)BaccaratRoundStatus.Closed}}, {{(short)BaccaratRoundStatus.Voiding}})
           AND (coalesce(a.balance, 0) <> b.total OR b.total <> p.total)
         ORDER BY r.id
         LIMIT $1
        """;

    // Every position is the sum of its player's bets in the round, both ways: a position without bets, bets without one.
    private const string BaccaratPositionsSql = """
        SELECT coalesce(p.round_id, b.round_id),
               format('Baccarat round %s: %s players hold a position that is not the sum of their bets, the first is player %s',
                      coalesce(p.round_id, b.round_id), count(*), min(coalesce(p.player_id, b.player_id))),
               count(*) OVER ()
          FROM game.baccarat_round_player AS p
          FULL JOIN (SELECT bet.round_id, bet.player_id, sum(bet.amount) AS amount
                       FROM game.baccarat_bet AS bet
                      GROUP BY bet.round_id, bet.player_id) AS b
                 ON b.round_id = p.round_id AND b.player_id = p.player_id
         WHERE coalesce(p.stake, 0) <> coalesce(b.amount, 0)
         GROUP BY coalesce(p.round_id, b.round_id)
         ORDER BY 1
         LIMIT $1
        """;

    // What a Baccarat round's settlement or void credited to each player's MAIN account, against its position: a settled round
    // credits each player its stored return (and every player of it has one), a refunded round its stake; a live round has
    // no result stored. A loser is credited nothing, and has no entry: a zero credit is not posted.
    private static readonly string BaccaratRoundPaidSql = $$"""
        SELECT r.id,
               format('Baccarat round %s (#%s, status %s): %s players were not paid what their position says, the first is player %s',
                      r.id, r.gn, r.status, count(*), min(p.player_id)),
               count(*) OVER ()
          FROM game.baccarat_round AS r
          JOIN game.baccarat_round_player AS p ON p.round_id = r.id
          LEFT JOIN (SELECT t.reference_id AS round_id, a.owner_id AS player_id, sum(e.amount) AS amount
                       FROM ledger.transaction AS t
                       JOIN ledger.entry AS e ON e.transaction_id = t.id
                       JOIN ledger.account AS a ON a.id = e.account_id
                      WHERE t.reference_kind = {{LedgerReferenceKind.BaccaratRound}}
                        AND t.kind IN ({{(short)TransactionKind.Settle}}, {{(short)TransactionKind.VoidRefund}})
                        AND a.kind = {{(short)AccountKind.PlayerMain}}
                      GROUP BY t.reference_id, a.owner_id) AS paid
                 ON paid.round_id = r.id AND paid.player_id = p.player_id
         WHERE (r.status = {{(short)BaccaratRoundStatus.Settled}} AND (p.returned IS NULL OR coalesce(paid.amount, 0) <> p.returned))
            OR (r.status = {{(short)BaccaratRoundStatus.Voided}} AND coalesce(paid.amount, 0) <> p.stake)
            OR (r.status NOT IN ({{(short)BaccaratRoundStatus.Settled}}, {{(short)BaccaratRoundStatus.Voided}})
                AND (p.returned IS NOT NULL OR coalesce(paid.amount, 0) <> 0))
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;

    // A Baccarat round still live past its settlement time and the grace: nobody settles or refunds it, its stakes sit in its
    // escrow and the game stands still (one round live at a time). now(): the snapshot's own time.
    private static readonly string BaccaratScheduleSql = $$"""
        SELECT r.id,
               format('Baccarat round %s (#%s) is still live (status %s) %s after it was due to settle: the game stands still',
                      r.id, r.gn, r.status, date_trunc('second', now() - r.settles_at)),
               count(*) OVER ()
          FROM game.baccarat_round AS r
         WHERE r.status IN ({{(short)BaccaratRoundStatus.Open}}, {{(short)BaccaratRoundStatus.Closed}}, {{(short)BaccaratRoundStatus.Voiding}})
           AND now() > r.settles_at + {{ScheduleGraceMilliseconds}} * interval '1 millisecond'
         ORDER BY r.id
         LIMIT $1
        """;
}
