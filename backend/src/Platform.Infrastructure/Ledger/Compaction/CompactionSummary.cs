namespace Platform.Infrastructure.Ledger.Compaction;

/// <summary>How a compaction run ended.</summary>
public enum CompactionVerdict
{
    /// <summary>Rolled up and compacted what was due; the reconciliation after it is clean of the books' violations.</summary>
    Done,

    /// <summary>
    /// Rolled up and compacted, but the reconciliation after it found violations of the books: look at them at once (they
    /// were not there before it started).
    /// </summary>
    DoneNotClean,

    /// <summary>Nothing was changed: another compaction runs, or the books were not clean before it.</summary>
    Refused,

    /// <summary>A dry run: what would be done, nothing changed.</summary>
    Planned,
}

/// <summary>A business day rolled up into report.player_day (or one that would be, in a dry run).</summary>
public sealed record RolledUpDay(DateOnly Day, DateTimeOffset From, DateTimeOffset Until, int? Rows)
{
    /// <summary>The rows of its table-stack rounds, added in the transaction that rolled it up (V505).</summary>
    public int? TableStackRows { get; init; }
}

/// <summary>What a run compacted of one kind of round (or would, in a dry run: no batch, no rows).</summary>
/// <param name="SlowestBatch">The longest one batch took, its database transaction from call to commit (zero without a batch).</param>
public sealed record CompactedRounds(
    short ReferenceKind,
    string Game,
    int Batches,
    long Rounds,
    long Transactions,
    long Entries,
    IReadOnlyDictionary<string, long> RowsDeleted,
    TimeSpan SlowestBatch);

/// <summary>One reconciliation around a run: its verdict on the books, what else it said, and how long it took.</summary>
public sealed record CompactionReconciliation(int Violations, int BooksViolations, TimeSpan Took, IReadOnlyList<string> FirstBooksViolations)
{
    public bool BooksClean => BooksViolations == 0;
}

/// <summary>Everything a run did, for the worker's JSON line and the service's log.</summary>
/// <param name="OrphanEscrowsSwept">
/// Empty escrows of compacted rounds, opened again by a request sent after them, deleted first (ledger.sweep_orphan_escrows).
/// </param>
public sealed record CompactionSummary(
    CompactionVerdict Verdict,
    string? Refusal,
    IReadOnlyList<RolledUpDay> RolledUp,
    DateTimeOffset? Cutoff,
    long? RunId,
    DateTimeOffset? CompactedUntil,
    IReadOnlyList<CompactedRounds> Compacted,
    CompactionReconciliation? Before,
    CompactionReconciliation? After,
    TimeSpan Elapsed)
{
    public int OrphanEscrowsSwept { get; init; }

    /// <summary>
    /// Days rolled up before without their table-stack rounds — by the release before V505 — supplemented first (rows null in a dry
    /// run: what would be).
    /// </summary>
    public IReadOnlyList<SupplementedDay> Supplemented { get; init; } = [];
}
