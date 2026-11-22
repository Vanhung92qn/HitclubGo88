using Platform.Core.Ledger;
using Platform.Infrastructure.MoneyAdjustments;

namespace Platform.Infrastructure.Reconciliation;

/// <summary>The money adjustments of players' main accounts (V475; docs/THIET-KE-NAP-RUT.md §2).</summary>
public sealed partial class LedgerReconciler
{
    // Every transaction referenced as a money adjustment, read from the reference index, is its done order exactly: the one coin issue
    // keyed by the order, of two entries — the order's player's main account moving the order's amount and leaving the balance the order
    // says, coin_issuance the opposite. And every done order has its transaction (it is turned done in it). The subject is the order.
    // What this catches: coins moved under an order still waiting, refused or stuck (or under no order), another player's account,
    // another amount, a second transaction for one order, an order that says done while nothing moved.
    private static readonly string MoneyAdjustmentSql = $$"""
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (SELECT t.reference_id AS subject,
                       format('ledger transaction %s (kind %s, key %s) is referenced as money adjustment %s, but is not its one coin issue of two entries in which %s',
                              t.id, t.kind, t.idempotency_key, t.reference_id,
                              CASE WHEN a.id IS NULL THEN 'an order stands for it (there is none)'
                                   WHEN a.status <> {{(short)MoneyAdjustmentStatus.Done}} THEN format('the order is done (it is in status %s)', a.status)
                                   ELSE format('coin_issuance moves %s to player %s''s main account, leaving %s', a.amount, a.player_id, a.balance_after) END) AS detail
                  FROM ledger.transaction AS t
                  LEFT JOIN game.admin_money_adjust AS a ON a.id = t.reference_id
                 WHERE t.reference_kind = {{LedgerReferenceKind.AdminAdjustment}}
                   AND NOT (a.id IS NOT NULL
                            AND a.status = {{(short)MoneyAdjustmentStatus.Done}}
                            AND t.kind = {{(short)TransactionKind.CoinIssue}}
                            AND t.idempotency_key = 'admin-adjust:' || a.id
                            AND NOT EXISTS (SELECT 1
                                              FROM ledger.transaction AS other
                                             WHERE other.reference_kind = {{LedgerReferenceKind.AdminAdjustment}}
                                               AND other.reference_id = t.reference_id
                                               AND other.id <> t.id)
                            AND (SELECT count(*) FROM ledger.entry AS x WHERE x.transaction_id = t.id) = 2
                            AND EXISTS (SELECT 1
                                          FROM ledger.entry AS m
                                          JOIN ledger.account AS ma ON ma.id = m.account_id
                                         WHERE m.transaction_id = t.id
                                           AND ma.kind = {{(short)AccountKind.PlayerMain}}
                                           AND ma.owner_id = a.player_id
                                           AND m.amount = a.amount
                                           AND m.balance_after = a.balance_after)
                            AND EXISTS (SELECT 1
                                          FROM ledger.entry AS k
                                          JOIN ledger.account AS ka ON ka.id = k.account_id
                                         WHERE k.transaction_id = t.id
                                           AND ka.kind = {{(short)AccountKind.CoinIssuance}}
                                           AND k.amount = -a.amount))
                UNION ALL
                SELECT a.id,
                       format('money adjustment %s (player %s, %s) is done, but no ledger transaction is referenced as it: an order turns done only in the transaction that moves its coins',
                              a.id, a.player_id, a.amount)
                  FROM game.admin_money_adjust AS a
                 WHERE a.status = {{(short)MoneyAdjustmentStatus.Done}}
                   AND NOT EXISTS (SELECT 1
                                     FROM ledger.transaction AS t
                                    WHERE t.reference_kind = {{LedgerReferenceKind.AdminAdjustment}} AND t.reference_id = a.id)) AS v
         ORDER BY v.subject
         LIMIT $1
        """;

    // Not a check: an order the worker has not answered for five minutes (it answers within a second or two), or one stuck — an operator looks.
    private static readonly string MoneyAdjustmentWaitingNoticeSql = $$"""
        SELECT a.id,
               format('money adjustment %s (player %s, %s, by %s, since %s) %s',
                      a.id, a.player_id, a.amount, a.created_by, a.created_at,
                      CASE WHEN a.status = {{(short)MoneyAdjustmentStatus.Stuck}} THEN 'is stuck: ' || a.note
                           ELSE 'still waits for the worker: is the worker running?' END)
          FROM game.admin_money_adjust AS a
         WHERE a.status = {{(short)MoneyAdjustmentStatus.Stuck}}
            OR (a.status = {{(short)MoneyAdjustmentStatus.ToCarryOut}} AND a.created_at < clock_timestamp() - interval '5 minutes')
         ORDER BY a.id
         LIMIT $1
        """;
}
