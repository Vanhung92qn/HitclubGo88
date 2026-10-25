using Platform.Core.Ledger;

namespace Platform.Infrastructure.Reconciliation;

/// <summary>The players' safes (docs/HOP-DONG-TAI-KHOAN-SANH.md §1).</summary>
public sealed partial class LedgerReconciler
{
    // Every entry on a safe, and the transaction it belongs to: a transfer (kind 1) of two entries, the other one on the
    // safe owner's own main account for the opposite amount. Any reference, or none: the lobby's moves carry SafeTransfer,
    // the end-to-end harness's (HarnessTransfer, e2e-transfer:) carry none. Read from the safes (by kind) to their entries
    // (by account), so it costs what the safes hold, not the size of the ledger.
    private static readonly string SafeMovesSql = $$"""
        SELECT e.transaction_id,
               format('ledger transaction %s (kind %s, key %s) moves the safe of player %s by %s: a safe moves only in a transfer of two entries against its owner''s own main account',
                      t.id, t.kind, t.idempotency_key, s.owner_id, e.amount),
               count(*) OVER ()
          FROM ledger.account AS s
          JOIN ledger.entry AS e ON e.account_id = s.id
          JOIN ledger.transaction AS t ON t.id = e.transaction_id
         WHERE s.kind = {{(short)AccountKind.PlayerSafe}}
           AND NOT (t.kind = {{(short)TransactionKind.Transfer}}
                    AND (SELECT count(*) FROM ledger.entry AS x WHERE x.transaction_id = t.id) = 2
                    AND EXISTS (SELECT 1
                                  FROM ledger.entry AS m
                                  JOIN ledger.account AS ma ON ma.id = m.account_id
                                 WHERE m.transaction_id = t.id
                                   AND ma.kind = {{(short)AccountKind.PlayerMain}}
                                   AND ma.owner_id = s.owner_id
                                   AND m.amount = -e.amount))
         ORDER BY e.transaction_id
         LIMIT $1
        """;

    // Every transaction referenced as a safe move, read from the other end (the reference index): a transfer of exactly two
    // entries, on the main account and on the safe of the player its reference names. What the check above cannot see: a
    // "safe move" that touches no safe (one main to another), or one that names another player than the one it moved.
    private static readonly string SafeTransferSql = $$"""
        SELECT t.id,
               format('ledger transaction %s (kind %s, key %s) is referenced as a safe move of player %s, but is not a transfer of two entries between that player''s own main account and safe',
                      t.id, t.kind, t.idempotency_key, t.reference_id),
               count(*) OVER ()
          FROM ledger.transaction AS t
         WHERE t.reference_kind = {{LedgerReferenceKind.SafeTransfer}}
           AND NOT (t.kind = {{(short)TransactionKind.Transfer}}
                    AND (SELECT count(*) FROM ledger.entry AS x WHERE x.transaction_id = t.id) = 2
                    AND EXISTS (SELECT 1
                                  FROM ledger.entry AS m
                                  JOIN ledger.account AS ma ON ma.id = m.account_id
                                 WHERE m.transaction_id = t.id
                                   AND ma.kind = {{(short)AccountKind.PlayerMain}}
                                   AND ma.owner_id = t.reference_id)
                    AND EXISTS (SELECT 1
                                  FROM ledger.entry AS v
                                  JOIN ledger.account AS va ON va.id = v.account_id
                                 WHERE v.transaction_id = t.id
                                   AND va.kind = {{(short)AccountKind.PlayerSafe}}
                                   AND va.owner_id = t.reference_id))
         ORDER BY t.id
         LIMIT $1
        """;
}
