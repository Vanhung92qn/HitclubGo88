namespace Platform.Infrastructure.Ledger;

/// <summary>Points inside one posting where tests inject crashes (see <c>PostgresLedger.FaultInjector</c>).</summary>
public enum LedgerFaultPoint
{
    /// <summary>The idempotency key is claimed; no entry written yet.</summary>
    AfterKeyClaimed,

    /// <summary>
    /// The postings are known — fixed, computed from locked balances, or returned by the caller's work, whose own
    /// writes are done; no entry written yet.
    /// </summary>
    AfterPostingsResolved,

    /// <summary>All entries are written (balances changed inside the transaction); outbox not yet written.</summary>
    AfterEntriesInserted,

    /// <summary>Everything is written; COMMIT not yet sent.</summary>
    BeforeCommit,
}
