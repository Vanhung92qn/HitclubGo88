using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Aviator;

namespace Platform.Infrastructure.Reconciliation;

// Aviator (docs/THIET-KE-AVIATOR.md §6.5): its rounds keep the stakes of their open bets in their own escrow (aviator_round_escrow,
// owner = round id) and every ledger transaction of a round references it (AviatorRound, round id). A round posts one settle
// transaction per cash-out and one for its crash, so what a player was paid is checked over their sum.
public sealed partial class LedgerReconciler
{
    // An Aviator round settled or refunded has emptied its escrow, and has no bet left open.
    private static readonly string AviatorEndedRoundSql = $$"""
        SELECT r.id,
               format('Aviator round %s (#%s, status %s) has ended, but its escrow holds %s and %s bets are open', r.id, r.gn, r.status, coalesce(a.balance, 0), o.open),
               count(*) OVER ()
          FROM game.aviator_round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.AviatorRoundEscrow}} AND a.owner_id = r.id
         CROSS JOIN LATERAL (SELECT count(*) AS open FROM game.aviator_bet AS b WHERE b.round_id = r.id AND b.status = {{(short)AviatorBetStatus.Open}}) AS o
         WHERE r.status IN ({{(short)AviatorRoundStatus.Settled}}, {{(short)AviatorRoundStatus.Voided}}) AND (coalesce(a.balance, 0) <> 0 OR o.open <> 0)
         ORDER BY r.id
         LIMIT $1
        """;

    // A live Aviator round's escrow holds exactly the stakes of its open bets: a cash-out takes its stake out, and only its stake.
    private static readonly string AviatorLiveRoundEscrowSql = $$"""
        SELECT r.id,
               format('Aviator round %s (#%s, status %s): its escrow holds %s, its open bets staked %s', r.id, r.gn, r.status, coalesce(a.balance, 0), o.total),
               count(*) OVER ()
          FROM game.aviator_round AS r
          LEFT JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.AviatorRoundEscrow}} AND a.owner_id = r.id
         CROSS JOIN LATERAL (SELECT coalesce(sum(b.stake), 0) AS total FROM game.aviator_bet AS b WHERE b.round_id = r.id AND b.status = {{(short)AviatorBetStatus.Open}}) AS o
         WHERE r.status IN ({{(short)AviatorRoundStatus.Open}}, {{(short)AviatorRoundStatus.Closed}}, {{(short)AviatorRoundStatus.Voiding}})
           AND coalesce(a.balance, 0) <> o.total
         ORDER BY r.id
         LIMIT $1
        """;

    // What the ledger moved on each player's main account, against what the player's bets of the round say: debited its stakes, credited
    // what its cash-outs won and its refunds returned; a lost bet nothing.
    private static readonly string AviatorRoundPaidSql = $$"""
        SELECT s.round_id,
               format('Aviator round %s: player %s was debited %s and credited %s, its bets say %s staked and %s returned',
                      s.round_id, s.player_id, coalesce(m.debited, 0), coalesce(m.credited, 0), s.staked, s.returned),
               count(*) OVER ()
          FROM (SELECT b.round_id, b.player_id, sum(b.stake) AS staked,
                       sum(CASE b.status WHEN {{(short)AviatorBetStatus.CashedOut}} THEN b.won WHEN {{(short)AviatorBetStatus.Refunded}} THEN b.stake ELSE 0 END) AS returned
                  FROM game.aviator_bet AS b
                 GROUP BY b.round_id, b.player_id) AS s
          LEFT JOIN (SELECT t.reference_id AS round_id, a.owner_id AS player_id,
                            coalesce(sum(-e.amount) FILTER (WHERE e.amount < 0), 0) AS debited,
                            coalesce(sum(e.amount) FILTER (WHERE e.amount > 0), 0) AS credited
                       FROM ledger.transaction AS t
                       JOIN ledger.entry AS e ON e.transaction_id = t.id
                       JOIN ledger.account AS a ON a.id = e.account_id
                      WHERE t.reference_kind = {{LedgerReferenceKind.AviatorRound}} AND a.kind = {{(short)AccountKind.PlayerMain}}
                      GROUP BY t.reference_id, a.owner_id) AS m
                 ON m.round_id = s.round_id AND m.player_id = s.player_id
         WHERE coalesce(m.debited, 0) <> s.staked OR coalesce(m.credited, 0) <> s.returned
         ORDER BY s.round_id
         LIMIT $1
        """;

    // A cash-out of a flown round: never above the crash, and a hand's never at or after it, whatever wrote it.
    private static readonly string AviatorCashOutWithinFlightSql = $$"""
        SELECT b.id,
               format('Aviator bet %s (round %s, crash %s): cashed out at %s (%s, %s, crash at %s)',
                      b.id, b.round_id, r.crash_rate, b.cash_rate, CASE WHEN b.auto THEN 'automatic' ELSE 'by hand' END, b.cashed_at, r.crash_at),
               count(*) OVER ()
          FROM game.aviator_bet AS b
          JOIN game.aviator_round AS r ON r.id = b.round_id
         WHERE b.status = {{(short)AviatorBetStatus.CashedOut}}
           AND (r.crash_rate IS NULL OR b.cash_rate > r.crash_rate
                OR (NOT b.auto AND (b.cashed_at >= r.crash_at OR b.cash_rate >= r.crash_rate))
                OR (b.auto AND b.cash_rate IS DISTINCT FROM b.auto_rate))
         ORDER BY b.id
         LIMIT $1
        """;

    // An Aviator round still live past the end of a full flight and the grace: nobody settles or refunds it, the game stands still.
    private static readonly string AviatorScheduleSql = $$"""
        SELECT r.id,
               format('Aviator round %s (#%s) is still live (status %s) %s after a full flight would have ended: the game stands still',
                      r.id, r.gn, r.status, date_trunc('second', now() - r.ends_at)),
               count(*) OVER ()
          FROM game.aviator_round AS r
         WHERE r.status IN ({{(short)AviatorRoundStatus.Open}}, {{(short)AviatorRoundStatus.Closed}}, {{(short)AviatorRoundStatus.Voiding}})
           AND now() > r.ends_at + {{ScheduleGraceMilliseconds}} * interval '1 millisecond'
         ORDER BY r.id
         LIMIT $1
        """;
}
