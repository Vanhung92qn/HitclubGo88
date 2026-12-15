using Platform.Core.Ledger;
using Platform.Infrastructure.MoneyAdjustments;

namespace Platform.Infrastructure.Reconciliation;

/// <summary>The money adjustments of players' main accounts and the players' money requests (V475, V476; docs/THIET-KE-NAP-RUT.md).</summary>
public sealed class AdminMoneyReconciliation : IReconciliationCheckSet, IReconciliationNoticeSet
{
    /// <inheritdoc/>
    public string Name => "AdminMoney";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.AdminAdjustment], [AccountKind.MoneyRequestHold]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.MoneyAdjustmentMovedAsItsOrderSays, MoneyAdjustmentSql),
        new SqlCheck(ReconciliationCheck.MoneyRequestHoldHoldsItsRequest, MoneyRequestHoldSql),
    ];

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationNoticeStep> Notices { get; } =
    [
        new SqlNotice(nameof(MoneyAdjustmentWaitingNoticeSql), MoneyAdjustmentWaitingNoticeSql),
    ];

    // Every transaction referenced as a money adjustment, read from the reference index, is one its order calls for — by its key's role:
    //   admin-adjust:<id>              the order's coin issue, of a DONE order: coin_issuance and the player's main account (the amount, the
    //                                  balance the order says) — or, for a withdrawal request, the request's hold out of circulation;
    //   money-request:<id>:hold        a withdrawal request's hold: the amount from the player's main account into the request's hold;
    //   money-request:<id>:return      a refused withdrawal request's hold back to the player's main account;
    // each of two entries; any other key is no order's. And every order has the transactions it calls for: a done order its coin issue,
    // a withdrawal request its hold, a refused one its return. The subject is the order. What this catches: coins moved under an order
    // waiting, refused or stuck (or under no order), another player's account, another amount, a second transaction, an order that says
    // done while nothing moved, a request that holds nothing.
    private static readonly string MoneyAdjustmentSql = $$"""
        WITH moved AS (
            SELECT t.id, t.kind, t.idempotency_key AS key, t.reference_id AS order_id,
                   a.id AS known, a.player_id, a.amount, a.source, a.status, a.balance_after,
                   CASE t.idempotency_key
                       WHEN 'admin-adjust:' || t.reference_id THEN 'settle'
                       WHEN 'money-request:' || t.reference_id || ':hold' THEN 'hold'
                       WHEN 'money-request:' || t.reference_id || ':return' THEN 'return'
                   END AS role,
                   (SELECT count(*) FROM ledger.entry AS x WHERE x.transaction_id = t.id) AS entries,
                   (SELECT sum(e.amount) FROM ledger.entry AS e JOIN ledger.account AS c ON c.id = e.account_id
                     WHERE e.transaction_id = t.id AND c.kind = {{(short)AccountKind.PlayerMain}} AND c.owner_id = a.player_id) AS on_main,
                   (SELECT max(e.balance_after) FROM ledger.entry AS e JOIN ledger.account AS c ON c.id = e.account_id
                     WHERE e.transaction_id = t.id AND c.kind = {{(short)AccountKind.PlayerMain}} AND c.owner_id = a.player_id) AS main_after,
                   (SELECT sum(e.amount) FROM ledger.entry AS e JOIN ledger.account AS c ON c.id = e.account_id
                     WHERE e.transaction_id = t.id AND c.kind = {{(short)AccountKind.MoneyRequestHold}} AND c.owner_id = t.reference_id) AS on_hold,
                   (SELECT sum(e.amount) FROM ledger.entry AS e JOIN ledger.account AS c ON c.id = e.account_id
                     WHERE e.transaction_id = t.id AND c.kind = {{(short)AccountKind.CoinIssuance}}) AS on_issuance
              FROM ledger.transaction AS t
              LEFT JOIN game.admin_money_adjust AS a ON a.id = t.reference_id
             WHERE t.reference_kind = {{LedgerReferenceKind.AdminAdjustment}}
        )
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (SELECT m.order_id AS subject,
                       format('ledger transaction %s (kind %s, key %s) is referenced as money adjustment %s, but is not a transaction its order calls for (%s)',
                              m.id, m.kind, m.key, m.order_id,
                              CASE WHEN m.known IS NULL THEN 'there is no such order'
                                   WHEN m.role IS NULL THEN 'its key is none of the order''s'
                                   ELSE format('%s of an order of source %s, amount %s, status %s', m.role, m.source, m.amount, m.status) END) AS detail
                  FROM moved AS m
                 -- coalesce: a comparison with a missing entry is NULL, and NOT (… NULL …) would pass it.
                 WHERE NOT coalesce((m.known IS NOT NULL AND m.entries = 2 AND CASE m.role
                           WHEN 'settle' THEN m.kind = {{(short)TransactionKind.CoinIssue}} AND m.status = {{(short)MoneyAdjustmentStatus.Done}}
                                AND m.on_issuance = -m.amount
                                AND CASE WHEN m.source = {{(short)MoneyAdjustmentSource.PlayerRequest}} AND m.amount < 0
                                         THEN m.on_hold = m.amount
                                         ELSE m.on_main = m.amount AND m.main_after = m.balance_after END
                           WHEN 'hold' THEN m.kind = {{(short)TransactionKind.Transfer}} AND m.source = {{(short)MoneyAdjustmentSource.PlayerRequest}}
                                AND m.amount < 0 AND m.on_main = m.amount AND m.on_hold = -m.amount
                           WHEN 'return' THEN m.kind = {{(short)TransactionKind.Transfer}} AND m.source = {{(short)MoneyAdjustmentSource.PlayerRequest}}
                                AND m.amount < 0 AND m.status = {{(short)MoneyAdjustmentStatus.Refused}} AND m.on_hold = m.amount AND m.on_main = -m.amount
                           ELSE false END), false)
                UNION ALL
                SELECT a.id,
                       format('money adjustment %s (player %s, %s, source %s, status %s) has no %s: %s',
                              a.id, a.player_id, a.amount, a.source, a.status, w.key || a.id || w.suffix, w.why)
                  FROM game.admin_money_adjust AS a
                  JOIN (VALUES ('admin-adjust:', '', 'an order turns done only in the transaction that moves its coins'),
                               ('money-request:', ':hold', 'a withdrawal request is written only in the transaction that holds its coins'),
                               ('money-request:', ':return', 'a refused withdrawal request is refused only in the transaction that gives its coins back'))
                         AS w (key, suffix, why)
                    ON (w.suffix = '' AND a.status = {{(short)MoneyAdjustmentStatus.Done}})
                    OR (w.suffix = ':hold' AND a.source = {{(short)MoneyAdjustmentSource.PlayerRequest}} AND a.amount < 0)
                    OR (w.suffix = ':return' AND a.source = {{(short)MoneyAdjustmentSource.PlayerRequest}} AND a.amount < 0
                        AND a.status = {{(short)MoneyAdjustmentStatus.Refused}})
                 WHERE NOT EXISTS (SELECT 1
                                     FROM ledger.transaction AS t
                                    WHERE t.reference_kind = {{LedgerReferenceKind.AdminAdjustment}} AND t.reference_id = a.id
                                      AND t.idempotency_key = w.key || a.id || w.suffix)) AS v
         ORDER BY v.subject
         LIMIT $1
        """;

    // Every withdrawal request's hold holds what its request says: the amount while the request waits (awaiting or decided, on its way),
    // nothing once taken out of circulation or given back (a stuck request is noticed, and judged by a person); its owner is a withdrawal
    // request; and it moves only in its own request's transactions. Read from the holds (by kind), so it costs what the holds are.
    private static readonly string MoneyRequestHoldSql = $$"""
        SELECT v.subject, v.detail, count(*) OVER ()
          FROM (SELECT h.owner_id AS subject,
                       format('the hold of money request %s holds %s, but %s',
                              h.owner_id, h.balance,
                              CASE WHEN a.id IS NULL THEN 'there is no such request'
                                   WHEN a.source <> {{(short)MoneyAdjustmentSource.PlayerRequest}} OR a.amount > 0 THEN 'its order is no withdrawal request'
                                   ELSE format('its request (amount %s, status %s) calls for %s', a.amount, a.status,
                                               CASE WHEN a.status IN ({{(short)MoneyAdjustmentStatus.AwaitingApproval}}, {{(short)MoneyAdjustmentStatus.ToCarryOut}}) THEN -a.amount ELSE 0 END) END) AS detail
                  FROM ledger.account AS h
                  LEFT JOIN game.admin_money_adjust AS a ON a.id = h.owner_id
                 WHERE h.kind = {{(short)AccountKind.MoneyRequestHold}}
                   AND NOT coalesce((a.id IS NOT NULL AND a.source = {{(short)MoneyAdjustmentSource.PlayerRequest}} AND a.amount < 0
                                     AND CASE WHEN a.status IN ({{(short)MoneyAdjustmentStatus.AwaitingApproval}}, {{(short)MoneyAdjustmentStatus.ToCarryOut}}) THEN h.balance = -a.amount
                                              WHEN a.status IN ({{(short)MoneyAdjustmentStatus.Done}}, {{(short)MoneyAdjustmentStatus.Refused}}) THEN h.balance = 0
                                              ELSE true END), false)
                UNION ALL
                SELECT h.owner_id,
                       format('ledger transaction %s (kind %s, reference %s/%s, key %s) moves the hold of money request %s by %s: a hold moves only in its own request''s transactions',
                              t.id, t.kind, t.reference_kind, t.reference_id, t.idempotency_key, h.owner_id, e.amount)
                  FROM ledger.account AS h
                  JOIN ledger.entry AS e ON e.account_id = h.id
                  JOIN ledger.transaction AS t ON t.id = e.transaction_id
                 WHERE h.kind = {{(short)AccountKind.MoneyRequestHold}}
                   AND (t.reference_kind IS DISTINCT FROM {{LedgerReferenceKind.AdminAdjustment}} OR t.reference_id IS DISTINCT FROM h.owner_id)) AS v
         ORDER BY v.subject
         LIMIT $1
        """;

    // Not a check: an order the worker has not answered for five minutes (it answers within a second or two), or one stuck — an operator looks.
    private static readonly string MoneyAdjustmentWaitingNoticeSql = $$"""
        SELECT a.id,
               format('money adjustment %s (player %s, %s, by %s, since %s) %s',
                      a.id, a.player_id, a.amount, a.created_by, coalesce(a.decided_at, a.created_at),
                      CASE WHEN a.status = {{(short)MoneyAdjustmentStatus.Stuck}} THEN 'is stuck: ' || a.note
                           ELSE 'still waits for the worker: is the worker running?' END)
          FROM game.admin_money_adjust AS a
         WHERE a.status = {{(short)MoneyAdjustmentStatus.Stuck}}
            OR (a.status = {{(short)MoneyAdjustmentStatus.ToCarryOut}} AND coalesce(a.decided_at, a.created_at) < clock_timestamp() - interval '5 minutes')
         ORDER BY a.id
         LIMIT $1
        """;
}
