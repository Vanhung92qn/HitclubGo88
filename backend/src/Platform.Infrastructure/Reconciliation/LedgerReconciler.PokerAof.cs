using Platform.Core.Ledger;

namespace Platform.Infrastructure.Reconciliation;

// Poker on the cc30 tables (Poker AOF, docs/THIET-KE-POKER-AOF.md §9), every version of the family: a player's table stack
// (poker_seat_stack, owner = player) is bought into and cashed out of by its sitting's transactions (PokerSeat, seat id), and moved by
// each hand dealt to it in ONE settlement (PokerHand, hand id) — its net, the house's rake beside. Nothing else may touch it.
public sealed class PokerAofReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "PokerAof";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.PokerHand, LedgerReferenceKind.PokerSeat], [AccountKind.PokerSeatStack]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.PokerHandNetsToItsRake, PokerHandBalancesSql),
        new SqlCheck(ReconciliationCheck.PokerHandPostedAsItsRows, PokerHandPostingsSql),
        new SqlCheck(ReconciliationCheck.PokerStackMovesOnlyAtTheTables, PokerStackMovesOnlyAtTheTablesSql),
        new SqlCheck(ReconciliationCheck.PokerStackEmptyOffTheTables, PokerStackEmptyOffTheTablesSql),
        new SqlCheck(ReconciliationCheck.PokerStackStillWhileDealt, PokerStackStillWhileDealtSql),
    ];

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
    // nothing else; a hand that moved no chip has no transaction, and one that moved chips has one.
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
            UNION ALL
            -- A settled hand whose rows moved chips (a net, a rake) with no settlement at all.
            SELECT h.id, NULL::bigint, NULL::bigint, NULL::bigint, NULL::bigint
              FROM game.poker_hand AS h
             WHERE h.status = 3 AND NOT EXISTS (SELECT 1 FROM tx WHERE tx.hand_id = h.id)
               AND (h.rake <> 0 OR EXISTS (SELECT 1 FROM game.poker_hand_seat AS hs WHERE hs.hand_id = h.id AND hs.net <> 0))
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

    // Between a hand's deal and its settlement, nothing but the settlement moves a dealt stack: the settlement's entry on each stack found
    // it at the chips the hand dealt it (the brake of PokerTableStore.SettleAsync, read again in the books — from the entry's own balance,
    // not from when a transaction began: one that began before the deal may commit after it).
    private static readonly string PokerStackStillWhileDealtSql = $$"""
        SELECT h.id,
               format('poker hand %s (#%s): its settlement found the table stack of player %s at %s, but the hand dealt it %s — something moved it between the deal and the settlement',
                      h.id, h.gn, hs.player_id, e.balance_after - e.amount, hs.chips),
               count(*) OVER ()
          FROM game.poker_hand AS h
          JOIN game.poker_hand_seat AS hs ON hs.hand_id = h.id
          JOIN ledger.transaction AS t ON t.reference_kind = {{LedgerReferenceKind.PokerHand}} AND t.reference_id = h.id AND t.kind = {{(short)TransactionKind.Settle}}
          JOIN ledger.account AS a ON a.kind = {{(short)AccountKind.PokerSeatStack}} AND a.owner_id = hs.player_id AND a.asset = 1
          JOIN ledger.entry AS e ON e.transaction_id = t.id AND e.account_id = a.id
         WHERE h.status = 3 AND e.balance_after - e.amount <> hs.chips
         ORDER BY h.id
         LIMIT $1
        """;
}
