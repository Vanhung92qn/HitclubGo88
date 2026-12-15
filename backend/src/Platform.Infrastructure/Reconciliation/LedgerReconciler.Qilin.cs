using System.Globalization;
using Games.Qilin;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Qilin;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// Kỳ Lân (docs/THIET-KE-QILIN.md §8.6): its rounds keep their money in their own escrow (qilin_round_escrow, owner = round id) and
// every ledger transaction of a round references it (QilinRound, round id). The checks of Sun Rồng (LedgerReconciler.SunRong.cs)
// with Kỳ Lân's tables and kinds, its return held to the gates the stored stop wins, and one of its own: the board's chain — each
// round starts where the round before it left the qilin.
public sealed class QilinReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "Qilin";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.QilinRound], [AccountKind.QilinRoundEscrow]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.QilinEndedRoundEscrowIsEmpty, QilinEndedRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.QilinLiveRoundEscrowHoldsItsBets, QilinLiveRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.QilinPositionsEqualTheirBets, QilinPositionsSql),
        new SqlCheck(ReconciliationCheck.QilinRoundPaidEachPlayerItsReturn, QilinRoundPaidSql),
        new SqlCheck(ReconciliationCheck.QilinGameKeepsItsSchedule, QilinScheduleSql),
        new SqlCheck(ReconciliationCheck.QilinRoundReturnedWhatItsGatesPay, QilinReturnSql),
        new SqlCheck(ReconciliationCheck.QilinNoBetAfterTheClose, QilinBetAfterCloseSql),
        new SqlCheck(ReconciliationCheck.QilinRoundStartsWhereTheLastLeftTheQilin, QilinChainSql),
        new SqlCheck(ReconciliationCheck.QilinPopSharedEveryWalletOnItsGate, QilinPopWalletsSql),
    ];

    // A Kỳ Lân round settled or refunded has emptied its escrow.
    private static readonly string QilinEndedRoundEscrowSql = $$"""
        SELECT r.id,
               format('Qilin round %s (#%s, status %s) has ended, but its escrow holds %s', r.id, r.gn, r.status, a.balance),
               count(*) OVER ()
          FROM game.qilin_round AS r
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.QilinRoundEscrow}} AND a.owner_id = r.id
         WHERE r.status IN ({{(short)QilinRoundStatus.Settled}}, {{(short)QilinRoundStatus.Voided}}) AND a.balance <> 0
         ORDER BY r.id
         LIMIT $1
        """;

    // A live Kỳ Lân round's escrow holds exactly its bets, and its positions and its gate totals hold them too.
    private static readonly string QilinLiveRoundEscrowSql = $$"""
        SELECT r.id,
               format('Qilin round %s (#%s, status %s): its escrow holds %s, its bets sum to %s, its positions to %s, its gates to %s',
                      r.id, r.gn, r.status, coalesce(a.balance, 0), b.total, p.total, g.total),
               count(*) OVER ()
          FROM game.qilin_round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.QilinRoundEscrow}} AND a.owner_id = r.id
         CROSS JOIN LATERAL (SELECT coalesce(sum(bet.amount), 0) AS total FROM game.qilin_bet AS bet WHERE bet.round_id = r.id) AS b
         CROSS JOIN LATERAL (SELECT coalesce(sum(pos.stake), 0) AS total FROM game.qilin_round_player AS pos WHERE pos.round_id = r.id) AS p
         CROSS JOIN LATERAL (SELECT coalesce(sum(gt.stake), 0) AS total FROM game.qilin_round_gate AS gt WHERE gt.round_id = r.id) AS g
         WHERE r.status IN ({{(short)QilinRoundStatus.Open}}, {{(short)QilinRoundStatus.Closed}}, {{(short)QilinRoundStatus.Voiding}})
           AND (coalesce(a.balance, 0) <> b.total OR b.total <> p.total OR b.total <> g.total)
         ORDER BY r.id
         LIMIT $1
        """;

    // Every position is the sum of its player's bets in the round, and every gate total the sum of the gate's bets — both ways.
    private const string QilinPositionsSql = """
        WITH broken AS (
            SELECT coalesce(p.round_id, b.round_id) AS round_id, 'player ' || coalesce(p.player_id, b.player_id) AS what
              FROM game.qilin_round_player AS p
              FULL JOIN (SELECT bet.round_id, bet.player_id, sum(bet.amount) AS amount
                           FROM game.qilin_bet AS bet
                          GROUP BY bet.round_id, bet.player_id) AS b
                     ON b.round_id = p.round_id AND b.player_id = p.player_id
             WHERE coalesce(p.stake, 0) <> coalesce(b.amount, 0)
            UNION ALL
            SELECT coalesce(g.round_id, b.round_id), 'gate ' || coalesce(g.gate, b.gate)
              FROM game.qilin_round_gate AS g
              FULL JOIN (SELECT bet.round_id, bet.gate, sum(bet.amount) AS amount
                           FROM game.qilin_bet AS bet
                          GROUP BY bet.round_id, bet.gate) AS b
                     ON b.round_id = g.round_id AND b.gate = g.gate
             WHERE coalesce(g.stake, 0) <> coalesce(b.amount, 0))
        SELECT x.round_id,
               format('Qilin round %s: %s positions or gate totals are not the sum of their bets, the first is %s',
                      x.round_id, count(*), min(x.what)),
               count(*) OVER ()
          FROM broken AS x
         GROUP BY x.round_id
         ORDER BY 1
         LIMIT $1
        """;

    // What a Kỳ Lân round's settlement or void credited to each player's MAIN account, against its position: a settled round credits
    // each player its stored return, a refunded round its stake; a live round has no result stored.
    private static readonly string QilinRoundPaidSql = $$"""
        SELECT r.id,
               format('Qilin round %s (#%s, status %s): %s players were not paid what their position says, the first is player %s',
                      r.id, r.gn, r.status, count(*), min(p.player_id)),
               count(*) OVER ()
          FROM game.qilin_round AS r
          JOIN game.qilin_round_player AS p ON p.round_id = r.id
          LEFT JOIN (SELECT t.reference_id AS round_id, a.owner_id AS player_id, sum(e.amount) AS amount
                       FROM ledger.transaction AS t
                       JOIN ledger.entry AS e ON e.transaction_id = t.id
                       JOIN ledger.account AS a ON a.id = e.account_id
                      WHERE t.reference_kind = {{LedgerReferenceKind.QilinRound}}
                        AND t.kind IN ({{(short)TransactionKind.Settle}}, {{(short)TransactionKind.VoidRefund}})
                        AND a.kind = {{(short)AccountKind.PlayerMain}}
                      GROUP BY t.reference_id, a.owner_id) AS paid
                 ON paid.round_id = r.id AND paid.player_id = p.player_id
         WHERE (r.status = {{(short)QilinRoundStatus.Settled}} AND (p.returned IS NULL OR coalesce(paid.amount, 0) <> p.returned))
            OR (r.status = {{(short)QilinRoundStatus.Voided}} AND coalesce(paid.amount, 0) <> p.stake)
            OR (r.status NOT IN ({{(short)QilinRoundStatus.Settled}}, {{(short)QilinRoundStatus.Voided}})
                AND (p.returned IS NOT NULL OR coalesce(paid.amount, 0) <> 0))
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;

    // A settled Kỳ Lân round returned each player its bets on the gates its STORED stop wins — the stop's parity (the tile's number)
    // and colour — at those gates' multiples, x1.5 rounded down bet by bet on a triple: what the client was shown at the close
    // (docs/THIET-KE-QILIN.md §8.6). The multiples and the board's colours are the game's own (Paytable, Board), written into the
    // statement from the code, never typed again.
    private static readonly string QilinReturnSql = $$"""
        SELECT r.id,
               format('Qilin round %s (#%s, stop %s): %s players were returned other than their bets on its gates pay, the first is player %s',
                      r.id, r.gn, r.end_position, count(*), min(p.player_id)),
               count(*) OVER ()
          FROM game.qilin_round AS r
          JOIN game.qilin_round_player AS p ON p.round_id = r.id
         CROSS JOIN LATERAL (SELECT coalesce(sum(b.amount * (ARRAY[{{QilinMultiples}}]::bigint[])[b.gate + 1]
                                                 * CASE WHEN r.d1 = r.d2 AND r.d2 = r.d3 THEN 3 ELSE 2 END / 2), 0) AS due
                               FROM game.qilin_bet AS b
                              WHERE b.round_id = r.id AND b.player_id = p.player_id
                                AND (b.gate = r.end_position % 2
                                     OR b.gate = (ARRAY[{{QilinColours}}]::smallint[])[r.end_position])) AS won
         WHERE r.status = {{(short)QilinRoundStatus.Settled}}
           AND p.returned IS DISTINCT FROM won.due
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;

    // No Kỳ Lân bet was taken at or after its round's betting deadline (closes_at): placed_at is the reading of the database's clock
    // that admitted it, taken in the statement that wrote it, under its locks (QilinRoundStore.WriteBetAsync).
    private const string QilinBetAfterCloseSql = """
        SELECT r.id,
               format('Qilin round %s (#%s): %s bets were placed at or after its betting closed at %s, the first is bet %s',
                      r.id, r.gn, count(*), r.closes_at, min(b.id)),
               count(*) OVER ()
          FROM game.qilin_round AS r
          JOIN game.qilin_bet AS b ON b.round_id = r.id
         WHERE b.placed_at >= r.closes_at
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;

    // The board's chain: every round starts where the round numbered just before it left the qilin — its stop, or its start when it
    // never threw (V290's trigger checks it at the insert; this checks what the rows hold now). Rounds compacted away leave gaps in
    // the numbers: only consecutive numbers are compared.
    private const string QilinChainSql = """
        SELECT x.id,
               format('Qilin round %s (#%s) starts on tile %s, but round #%s left the qilin on tile %s',
                      x.id, x.gn, x.start_position, x.gn - 1, x.left_on),
               count(*) OVER ()
          FROM (SELECT r.id, r.gn, r.start_position,
                       lag(r.gn) OVER (PARTITION BY r.game_id ORDER BY r.gn) AS previous_gn,
                       lag(coalesce(r.end_position, r.start_position)) OVER (PARTITION BY r.game_id ORDER BY r.gn) AS left_on
                  FROM game.qilin_round AS r) AS x
         WHERE x.previous_gn = x.gn - 1 AND x.start_position <> x.left_on
         ORDER BY x.id
         LIMIT $1
        """;

    /// <summary>The return multiple of each gate, by id (0..6): Games.Qilin's paytable, as SQL.</summary>
    private static string QilinMultiples =>
        string.Join(", ", Gates.All.Select(gate => Paytable.ReturnMultiple(gate).ToString(CultureInfo.InvariantCulture)));

    /// <summary>The colour gate of each tile, 1..32: Games.Qilin's board, as SQL.</summary>
    private static string QilinColours =>
        string.Join(", ", Board.Tiles.Select(tile => ((int)Board.ColourOf(tile)).ToString(CultureInfo.InvariantCulture)));

    // A Kỳ Lân round still live past its settlement time and the grace: nobody settles or refunds it, its stakes sit in its escrow
    // and the game stands still (one round live at a time). now(): the snapshot's own time.
    private static readonly string QilinScheduleSql = $$"""
        SELECT r.id,
               format('Qilin round %s (#%s) is still live (status %s) %s after it was due to settle: the game stands still',
                      r.id, r.gn, r.status, date_trunc('second', now() - r.settles_at)),
               count(*) OVER ()
          FROM game.qilin_round AS r
         WHERE r.status IN ({{(short)QilinRoundStatus.Open}}, {{(short)QilinRoundStatus.Closed}}, {{(short)QilinRoundStatus.Voiding}})
           AND now() > r.settles_at + {{ScheduleGraceMilliseconds}} * interval '1 millisecond'
         ORDER BY r.id
         LIMIT $1
        """;

    /// <summary>
    /// A popped round's real players' shares, against what each one bet on the popped gate: every wallet on the gate has a share holding
    /// exactly its stake there, and no share is of a wallet that did not bet it. While the round keeps its bets (P7b drops them).
    /// </summary>
    private const string QilinPopWalletsSql = """
        SELECT p.id,
               format('Qilin jackpot pop %s (round %s, gate %s): player %s bet %s on the gate, its real player''s share holds a stake of %s',
                      p.id, p.round_id, p.gate, d.player_id, coalesce(d.staked, 0), coalesce(d.stake, 0)),
               count(*) OVER ()
          FROM game.jackpot_pop AS p
          JOIN game.qilin_round AS r ON r.id = p.round_id AND r.game_id = p.game_id
         CROSS JOIN LATERAL (
               SELECT coalesce(b.player_id, s.player_id) AS player_id, b.staked, s.stake
                 FROM (SELECT bet.player_id, sum(bet.amount) AS staked
                         FROM game.qilin_bet AS bet
                        WHERE bet.round_id = p.round_id AND bet.gate = p.gate
                        GROUP BY bet.player_id) AS b
                 FULL JOIN (SELECT x.player_id, x.stake
                              FROM game.jackpot_share AS x
                             WHERE x.pop_id = p.id AND x.wallet) AS s ON s.player_id = b.player_id) AS d
         WHERE p.status = 2
           AND coalesce(d.staked, 0) <> coalesce(d.stake, 0)
           AND EXISTS (SELECT 1 FROM game.qilin_bet AS kept WHERE kept.round_id = p.round_id)
         ORDER BY p.id
         LIMIT $1
        """;
}
