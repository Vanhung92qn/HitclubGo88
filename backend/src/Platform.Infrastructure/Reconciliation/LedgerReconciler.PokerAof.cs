using Platform.Core.Ledger;

namespace Platform.Infrastructure.Reconciliation;

// Poker on the cc30 tables (Poker AOF, docs/THIET-KE-POKER-AOF.md §9), every version of the family: a player's table stack
// (poker_seat_stack, owner = player) is bought into and cashed out of by its sitting's transactions (PokerSeat, seat id), and moved by
// each hand dealt to it in ONE settlement (PokerHand, hand id) — its net, the house's rake beside. Nothing else may touch it.
public sealed partial class LedgerReconciler
{
    // A settled hand nets to its rake: what its seats won less what they put in, plus the rake, is 0; its rake is its seats' rakes.
    private const string PokerHandBalancesSql = """
        SELECT h.id,
               format('poker hand %s (#%s): its seats net %s and its rake is %s (their rakes %s) — a settled hand nets to its rake',
                      h.id, h.gn, sum(hs.net), h.rake, sum(hs.rake)),
               count(*) OVER ()
          FROM game.poker_hand AS h
          JOIN game.poker_hand_seat AS hs ON hs.hand_id = h.id
         WHERE h.status = 3
         GROUP BY h.id, h.gn, h.rake
        HAVING sum(hs.net) + h.rake <> 0 OR sum(hs.rake) <> h.rake
         ORDER BY h.id
         LIMIT $1
        """;

    // The settlement of a hand (reference PokerHand) posted on each seat's stack its net, and on the house's rake its rake — and
    // nothing else; a hand that moved no chip has no transaction.
    private static readonly string PokerHandPostingsSql = $$"""
        WITH tx AS (
            SELECT t.id, t.reference_id AS hand_id, t.kind
              FROM ledger.transaction AS t
             WHERE t.reference_kind = {{LedgerReferenceKind.PokerHand}}
        ), expected AS (
            SELECT tx.hand_id, tx.id AS transaction_id, a.id AS account_id, sum(hs.net) AS amount
              FROM tx
              JOIN game.poker_hand_seat AS hs ON hs.hand_id = tx.hand_id AND hs.net <> 0
              JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.PokerSeatStack}} AND a.owner_id = hs.player_id AND a.asset = 1
             GROUP BY tx.hand_id, tx.id, a.id
            UNION ALL
            SELECT tx.hand_id, tx.id, a.id, h.rake
              FROM tx
              JOIN game.poker_hand AS h ON h.id = tx.hand_id AND h.rake <> 0
              JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.HouseRake}} AND a.owner_id IS NULL AND a.asset = 1
        ), posted AS (
            SELECT tx.hand_id, e.transaction_id, e.account_id, e.amount
              FROM tx
              JOIN ledger.entry AS e ON e.transaction_id = tx.id
        ), wrong AS (
            SELECT coalesce(x.hand_id, p.hand_id) AS hand_id, coalesce(x.transaction_id, p.transaction_id) AS transaction_id,
                   coalesce(x.account_id, p.account_id) AS account_id, x.amount AS expected, p.amount AS posted
              FROM expected AS x
              FULL JOIN posted AS p ON p.transaction_id = x.transaction_id AND p.account_id = x.account_id
             WHERE coalesce(x.amount, 0) IS DISTINCT FROM coalesce(p.amount, 0)
            UNION ALL
            SELECT tx.hand_id, tx.id, NULL::bigint, NULL::bigint, NULL::bigint
              FROM tx
              LEFT JOIN game.poker_hand AS h ON h.id = tx.hand_id
             WHERE tx.kind <> {{(short)TransactionKind.Settle}} OR h.status IS DISTINCT FROM 3
        )
        SELECT w.hand_id,
               format('poker hand %s: %s postings of its ledger transactions are not what its rows say (or the transaction is not the settlement of a settled hand); the first: transaction %s on account %s posts %s, the rows say %s',
                      w.hand_id, count(*), min(w.transaction_id), min(w.account_id),
                      coalesce(min(w.posted)::text, 'nothing'), coalesce(min(w.expected)::text, 'nothing')),
               count(*) OVER ()
          FROM wrong AS w
         GROUP BY w.hand_id
         ORDER BY w.hand_id
         LIMIT $1
        """;

    // Only these tables move a poker table stack: a hand's settlement, or a sitting's buy-in, top-up and cash-out.
    private static readonly string PokerStackMovesOnlyAtTheTablesSql = $$"""
        SELECT t.id,
               format('ledger transaction %s (kind %s, reference %s/%s) posts %s on the poker table stack of player %s: only a hand''s settlement (%s) or a sitting''s buy-in or cash-out (%s) may',
                      t.id, t.kind, t.reference_kind, t.reference_id, e.amount, a.owner_id, {{LedgerReferenceKind.PokerHand}}, {{LedgerReferenceKind.PokerSeat}}),
               count(*) OVER ()
          FROM ledger.entry AS e
          JOIN ledger.account AS a ON a.id = e.account_id AND a.kind = {{(short)AccountKind.PokerSeatStack}}
          JOIN ledger.transaction AS t ON t.id = e.transaction_id
         WHERE NOT ((t.reference_kind = {{LedgerReferenceKind.PokerHand}} AND t.kind = {{(short)TransactionKind.Settle}})
                    OR (t.reference_kind = {{LedgerReferenceKind.PokerSeat}} AND t.kind IN ({{(short)TransactionKind.TableBuyIn}}, {{(short)TransactionKind.TableCashOut}})))
         ORDER BY t.id
         LIMIT $1
        """;

    // A player who sits at none of the family's tables, and has no hand of theirs to settle, holds nothing on its table stack: the
    // stack went back when the sitting ended.
    private static readonly string PokerStackEmptyOffTheTablesSql = $$"""
        SELECT a.owner_id,
               format('player %s sits at no poker table but its table stack holds %s', a.owner_id, a.balance),
               count(*) OVER ()
          FROM ledger.account AS a
         WHERE a.kind = {{(short)AccountKind.PokerSeatStack}} AND a.balance <> 0
           AND NOT EXISTS (SELECT 1 FROM game.poker_seat AS s WHERE s.player_id = a.owner_id AND s.left_at IS NULL)
         ORDER BY a.owner_id
         LIMIT $1
        """;

    // Between a hand's deal and its settlement, nothing but the settlement moves a dealt stack: what the hand was dealt with is what the
    // settlement found (the brake of PokerTableStore.SettleAsync, read again in the books).
    private static readonly string PokerStackStillWhileDealtSql = $$"""
        SELECT h.id,
               format('poker hand %s (#%s): transaction %s (reference %s/%s) moved the table stack of player %s between its deal and its settlement',
                      h.id, h.gn, t.id, t.reference_kind, t.reference_id, hs.player_id),
               count(*) OVER ()
          FROM game.poker_hand AS h
          JOIN game.poker_hand_seat AS hs ON hs.hand_id = h.id
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.PokerSeatStack}} AND a.owner_id = hs.player_id AND a.asset = 1
          JOIN ledger.entry AS e ON e.account_id = a.id
          JOIN ledger.transaction AS t ON t.id = e.transaction_id
         WHERE t.created_at > h.opened_at AND t.created_at < coalesce(h.settled_at, clock_timestamp())
           AND NOT (t.reference_kind = {{LedgerReferenceKind.PokerHand}} AND t.reference_id = h.id)
         ORDER BY h.id
         LIMIT $1
        """;
}
