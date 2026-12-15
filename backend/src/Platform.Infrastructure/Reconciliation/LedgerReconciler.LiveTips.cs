using Platform.Core.Ledger;

namespace Platform.Infrastructure.Reconciliation;

/// <summary>The live games' tips (docs/THIET-KE-LIVE.md §5.13): the house's live tips account and the transactions that fill it.</summary>
public sealed class LiveTipsReconciliation : IReconciliationCheckSet
{
    /// <inheritdoc/>
    public string Name => "LiveTips";

    /// <inheritdoc/>
    public ReconciliationClaims Claims { get; } = new([LedgerReferenceKind.LiveTip], [AccountKind.LiveTips]);

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationStep> Checks { get; } =
    [
        new SqlCheck(ReconciliationCheck.LivestreamTipAccountMovesOnlyByTips, LivestreamTipAccountSql),
        new SqlCheck(ReconciliationCheck.LivestreamTipMovedWhatItsTipSays, LivestreamTipSql),
    ];

    // Every entry on the live tips account, and the transaction it belongs to: a tip — a transfer (kind 1) referenced as a live tip, of two
    // entries, this one crediting the account, the other debiting a player's main account the same amount. What the check below cannot
    // see: any other transaction that touches the account. Read from the account (by kind) to its entries, so it costs what the tips are.
    private static readonly string LivestreamTipAccountSql = $$"""
        SELECT e.transaction_id,
               format('ledger transaction %s (kind %s, reference %s/%s, key %s) moves the live tips account by %s: it moves only in a tip, a transfer of two entries referenced as a live tip that credits it what a player''s main account pays',
                      t.id, t.kind, t.reference_kind, t.reference_id, t.idempotency_key, e.amount),
               count(*) OVER ()
          FROM ledger.account AS a
          JOIN ledger.entry AS e ON e.account_id = a.id
          JOIN ledger.transaction AS t ON t.id = e.transaction_id
         WHERE a.kind = {{(short)AccountKind.LiveTips}}
           AND NOT (t.kind = {{(short)TransactionKind.Transfer}}
                    -- A transfer of no reference has a NULL kind: NOT (… NULL …) would pass it.
                    AND t.reference_kind IS NOT DISTINCT FROM {{LedgerReferenceKind.LiveTip}}
                    AND e.amount > 0
                    AND (SELECT count(*) FROM ledger.entry AS x WHERE x.transaction_id = t.id) = 2
                    AND EXISTS (SELECT 1
                                  FROM ledger.entry AS m
                                  JOIN ledger.account AS ma ON ma.id = m.account_id
                                 WHERE m.transaction_id = t.id
                                   AND ma.kind = {{(short)AccountKind.PlayerMain}}
                                   AND m.amount = -e.amount))
         ORDER BY e.transaction_id
         LIMIT $1
        """;

    // Every transaction referenced as a live tip, read from the other end (the reference index), is its game.live_tip row exactly: a
    // transfer of two entries, the tipper's own main account paying the tip's amount and the live tips account taking it; and every tip row
    // has its transaction (it is written in it), ONE: a second transaction referenced as the same tip is named, both of them (review of
    // live-core-3, M2 — a player who paid twice for one tip). The subject is the tip. What the check above cannot see: a "tip" that
    // moved another player's money, or another amount than its row says, or twice, or a row that moved nothing.
    private static readonly string LivestreamTipSql = $$"""
        SELECT v.tip, v.detail, count(*) OVER ()
          FROM (SELECT t.reference_id AS tip,
                       format('ledger transaction %s (kind %s, key %s) is referenced as live tip %s, but is not the one transfer of two entries in which %s',
                              t.id, t.kind, t.idempotency_key, t.reference_id,
                              CASE WHEN tip.id IS NULL THEN 'any tip row stands for it (there is none)'
                                   ELSE format('player %s''s main account pays %s to the live tips account (game %s)', tip.player_id, tip.amount, tip.game_id) END) AS detail
                  FROM ledger.transaction AS t
                  LEFT JOIN game.live_tip AS tip ON tip.id = t.reference_id
                 WHERE t.reference_kind = {{LedgerReferenceKind.LiveTip}}
                   AND NOT (tip.id IS NOT NULL
                            AND t.kind = {{(short)TransactionKind.Transfer}}
                            AND NOT EXISTS (SELECT 1
                                              FROM ledger.transaction AS other
                                             WHERE other.reference_kind = {{LedgerReferenceKind.LiveTip}}
                                               AND other.reference_id = t.reference_id
                                               AND other.id <> t.id)
                            AND (SELECT count(*) FROM ledger.entry AS x WHERE x.transaction_id = t.id) = 2
                            AND EXISTS (SELECT 1
                                          FROM ledger.entry AS m
                                          JOIN ledger.account AS ma ON ma.id = m.account_id
                                         WHERE m.transaction_id = t.id
                                           AND ma.kind = {{(short)AccountKind.PlayerMain}}
                                           AND ma.owner_id = tip.player_id
                                           AND m.amount = -tip.amount)
                            AND EXISTS (SELECT 1
                                          FROM ledger.entry AS k
                                          JOIN ledger.account AS ka ON ka.id = k.account_id
                                         WHERE k.transaction_id = t.id
                                           AND ka.kind = {{(short)AccountKind.LiveTips}}
                                           AND k.amount = tip.amount))
                UNION ALL
                SELECT tip.id,
                       format('live tip %s (game %s, player %s, %s) has no ledger transaction referenced as it: a tip row is written only in its tip''s transaction',
                              tip.id, tip.game_id, tip.player_id, tip.amount)
                  FROM game.live_tip AS tip
                 WHERE NOT EXISTS (SELECT 1
                                     FROM ledger.transaction AS t
                                    WHERE t.reference_kind = {{LedgerReferenceKind.LiveTip}} AND t.reference_id = tip.id)) AS v
         ORDER BY v.tip
         LIMIT $1
        """;
}
