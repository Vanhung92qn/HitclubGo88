using Platform.Core.Ledger;
using Platform.Infrastructure.Games.RongHo;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// Rồng Hổ (docs/THIET-KE-RONG-HO.md §9): its rounds keep their money in their own escrow (rong_ho_round_escrow, owner = round
// id) and every ledger transaction of a round references it (RongHoRound, round id). The same five checks as Bầu Cua's
// (LedgerReconciler.BauCua.cs), with Rồng Hổ's tables and kinds: a tie's refunds are part of a settled round's stored
// return, so "paid what its position says" holds them too.
public sealed class RongHoReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "RongHo";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.RongHoRound], [AccountKind.RongHoRoundEscrow]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.RongHoEndedRoundEscrowIsEmpty, RongHoEndedRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.RongHoLiveRoundEscrowHoldsItsBets, RongHoLiveRoundEscrowSql),
        new SqlCheck(ReconciliationCheck.RongHoPositionsEqualTheirBets, RongHoPositionsSql),
        new SqlCheck(ReconciliationCheck.RongHoRoundPaidEachPlayerItsReturn, RongHoRoundPaidSql),
        new SqlCheck(ReconciliationCheck.RongHoGameKeepsItsSchedule, RongHoScheduleSql),
        new SqlCheck(ReconciliationCheck.RongHoPopSharedEveryWalletOnItsGate, RongHoPopWalletsSql),
    ];

    // A Rồng Hổ round settled or refunded has emptied its escrow.
    private static readonly string RongHoEndedRoundEscrowSql = $$"""
        SELECT r.id,
               format('Rong Ho round %s (#%s, status %s) has ended, but its escrow holds %s', r.id, r.gn, r.status, a.balance),
               count(*) OVER ()
          FROM game.rongho_round AS r
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.RongHoRoundEscrow}} AND a.owner_id = r.id
         WHERE r.status IN ({{(short)RongHoRoundStatus.Settled}}, {{(short)RongHoRoundStatus.Voided}}) AND a.balance <> 0
         ORDER BY r.id
         LIMIT $1
        """;

    // A live Rồng Hổ round's escrow holds exactly its bets, and its positions hold them too: the three records of its stakes.
    private static readonly string RongHoLiveRoundEscrowSql = $$"""
        SELECT r.id,
               format('Rong Ho round %s (#%s, status %s): its escrow holds %s, its bets sum to %s, its positions to %s',
                      r.id, r.gn, r.status, coalesce(a.balance, 0), b.total, p.total),
               count(*) OVER ()
          FROM game.rongho_round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.RongHoRoundEscrow}} AND a.owner_id = r.id
         CROSS JOIN LATERAL (SELECT coalesce(sum(bet.amount), 0) AS total FROM game.rongho_bet AS bet WHERE bet.round_id = r.id) AS b
         CROSS JOIN LATERAL (SELECT coalesce(sum(pos.stake), 0) AS total FROM game.rongho_round_player AS pos WHERE pos.round_id = r.id) AS p
         WHERE r.status IN ({{(short)RongHoRoundStatus.Open}}, {{(short)RongHoRoundStatus.Closed}}, {{(short)RongHoRoundStatus.Voiding}})
           AND (coalesce(a.balance, 0) <> b.total OR b.total <> p.total)
         ORDER BY r.id
         LIMIT $1
        """;

    // Every position is the sum of its player's bets in the round, both ways: a position without bets, bets without one.
    private const string RongHoPositionsSql = """
        SELECT coalesce(p.round_id, b.round_id),
               format('Rong Ho round %s: %s players hold a position that is not the sum of their bets, the first is player %s',
                      coalesce(p.round_id, b.round_id), count(*), min(coalesce(p.player_id, b.player_id))),
               count(*) OVER ()
          FROM game.rongho_round_player AS p
          FULL JOIN (SELECT bet.round_id, bet.player_id, sum(bet.amount) AS amount
                       FROM game.rongho_bet AS bet
                      GROUP BY bet.round_id, bet.player_id) AS b
                 ON b.round_id = p.round_id AND b.player_id = p.player_id
         WHERE coalesce(p.stake, 0) <> coalesce(b.amount, 0)
         GROUP BY coalesce(p.round_id, b.round_id)
         ORDER BY 1
         LIMIT $1
        """;

    // What a Rồng Hổ round's settlement or void credited to each player's MAIN account, against its position: a settled round
    // credits each player its stored return (and every player of it has one), a refunded round its stake; a live round has
    // no result stored. A loser is credited nothing, and has no entry: a zero credit is not posted.
    private static readonly string RongHoRoundPaidSql = $$"""
        SELECT r.id,
               format('Rong Ho round %s (#%s, status %s): %s players were not paid what their position says, the first is player %s',
                      r.id, r.gn, r.status, count(*), min(p.player_id)),
               count(*) OVER ()
          FROM game.rongho_round AS r
          JOIN game.rongho_round_player AS p ON p.round_id = r.id
          LEFT JOIN (SELECT t.reference_id AS round_id, a.owner_id AS player_id, sum(e.amount) AS amount
                       FROM ledger.transaction AS t
                       JOIN ledger.entry AS e ON e.transaction_id = t.id
                       JOIN ledger.account AS a ON a.id = e.account_id
                      WHERE t.reference_kind = {{LedgerReferenceKind.RongHoRound}}
                        AND t.kind IN ({{(short)TransactionKind.Settle}}, {{(short)TransactionKind.VoidRefund}})
                        AND a.kind = {{(short)AccountKind.PlayerMain}}
                      GROUP BY t.reference_id, a.owner_id) AS paid
                 ON paid.round_id = r.id AND paid.player_id = p.player_id
         WHERE (r.status = {{(short)RongHoRoundStatus.Settled}} AND (p.returned IS NULL OR coalesce(paid.amount, 0) <> p.returned))
            OR (r.status = {{(short)RongHoRoundStatus.Voided}} AND coalesce(paid.amount, 0) <> p.stake)
            OR (r.status NOT IN ({{(short)RongHoRoundStatus.Settled}}, {{(short)RongHoRoundStatus.Voided}})
                AND (p.returned IS NOT NULL OR coalesce(paid.amount, 0) <> 0))
         GROUP BY r.id
         ORDER BY r.id
         LIMIT $1
        """;

    // A Rồng Hổ round still live past its settlement time and the grace: nobody settles or refunds it, its stakes sit in its
    // escrow and the game stands still (one round live at a time). now(): the snapshot's own time.
    private static readonly string RongHoScheduleSql = $$"""
        SELECT r.id,
               format('Rong Ho round %s (#%s) is still live (status %s) %s after it was due to settle: the game stands still',
                      r.id, r.gn, r.status, date_trunc('second', now() - r.settles_at)),
               count(*) OVER ()
          FROM game.rongho_round AS r
         WHERE r.status IN ({{(short)RongHoRoundStatus.Open}}, {{(short)RongHoRoundStatus.Closed}}, {{(short)RongHoRoundStatus.Voiding}})
           AND now() > r.settles_at + {{ScheduleGraceMilliseconds}} * interval '1 millisecond'
         ORDER BY r.id
         LIMIT $1
        """;

    // A popped Rồng Hổ jackpot against its round's bets on the popped gate, player by player, both ways: each wallet that bet
    // the gate has a real player's share of exactly that stake, and no real player's share is of anyone else. Read only while
    // the round still has its bets (a compacted round's are gone).
    private const string RongHoPopWalletsSql = """
        SELECT p.id,
               format('Rong Ho jackpot pop %s (round %s, gate %s): player %s bet %s on the gate, its real player''s share holds a stake of %s',
                      p.id, p.round_id, p.gate, d.player_id, coalesce(d.staked, 0), coalesce(d.stake, 0)),
               count(*) OVER ()
          FROM game.jackpot_pop AS p
          JOIN game.rongho_round AS r ON r.id = p.round_id AND r.game_id = p.game_id
         CROSS JOIN LATERAL (
               SELECT coalesce(b.player_id, s.player_id) AS player_id, b.staked, s.stake
                 FROM (SELECT bet.player_id, sum(bet.amount) AS staked
                         FROM game.rongho_bet AS bet
                        WHERE bet.round_id = p.round_id AND bet.gate = p.gate
                        GROUP BY bet.player_id) AS b
                 FULL JOIN (SELECT x.player_id, x.stake
                              FROM game.jackpot_share AS x
                             WHERE x.pop_id = p.id AND x.wallet) AS s ON s.player_id = b.player_id) AS d
         WHERE p.status = 2
           AND coalesce(d.staked, 0) <> coalesce(d.stake, 0)
           AND EXISTS (SELECT 1 FROM game.rongho_bet AS kept WHERE kept.round_id = p.round_id)
         ORDER BY p.id
         LIMIT $1
        """;
}
