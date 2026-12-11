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

    /// <summary>
    /// Rolled up and compacted, and the books reconcile after it — but a kind of round stopped at a batch the database refused (or could
    /// not be asked: <see cref="CompactedRounds.Failed"/>), the run going on with the others and ending partly, not finished (V557); or the
    /// card tables' batches stopped (<see cref="CompactedTables.Failed"/> names their tables). Look at them.
    /// </summary>
    DonePartly,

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
    TimeSpan SlowestBatch)
{
    /// <summary>
    /// What stopped the kind, as the database said it (its SQLSTATE and message) — null when it went to its end. The batches before it
    /// stay, whole; the run went on with the next kind, and ended partly instead of finishing (V557).
    /// </summary>
    public string? Failed { get; init; }
}

/// <summary>
/// What a run compacted of the closed card tables (V506: ledger.compact_card_tables, kind 10) — or would, in a dry run: no batch,
/// no rows. Each table goes whole: its rounds, its sittings and their buy-ins, and their ledger transactions.
/// </summary>
/// <param name="SlowestBatch">The longest one batch took, its database transaction from call to commit (zero without a batch).</param>
/// <param name="Failed">The batch the run stopped at, or what kept every table back — the run went on to its end without them.</param>
public sealed record CompactedTables(
    int Batches,
    long Tables,
    long Rounds,
    long Transactions,
    long Entries,
    IReadOnlyDictionary<string, long> RowsDeleted,
    TimeSpan SlowestBatch,
    CardTablesFailure? Failed);

/// <summary>What became of the batch of card tables a run stopped at — or what kept every table back.</summary>
public enum CardTablesFailureKind
{
    /// <summary>The database answered with an error before or at its COMMIT: rolled back, nothing of it went.</summary>
    Refused,

    /// <summary>No clean answer to its COMMIT (a connection lost, a client's timeout, a session ended under it): it may have gone.</summary>
    Unknown,

    /// <summary>It went; its record could not be read back.</summary>
    Unread,

    /// <summary>No batch was asked: an index the deletes look up by (V507, V508) is missing or not valid (a CONCURRENTLY build that gave way).</summary>
    NotReady,
}

/// <summary>The batch of card tables a run stopped at (its tables), what the database said, and what became of it.</summary>
public sealed record CardTablesFailure(IReadOnlyList<long> Tables, string Why, CardTablesFailureKind Kind)
{
    /// <summary>What became of the batch, for a person.</summary>
    public string Said => Kind switch
    {
        CardTablesFailureKind.Refused => "was NOT compacted (refused: rolled back)",
        CardTablesFailureKind.Unknown => "MAY have been compacted (no clean answer to its COMMIT: the next run reads what is there)",
        CardTablesFailureKind.Unread => "was compacted, and its record could not be read back",
        _ => "was not asked: the card tables' indexes are not ready",
    };
}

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

    /// <summary>The closed card tables compacted (planned, in a dry run); null when the run compacted nothing.</summary>
    public CompactedTables? Tables { get; init; }

    /// <summary>The kinds of round that stopped (<see cref="CompactedRounds.Failed"/>): the run ended partly, and did not finish.</summary>
    public IReadOnlyList<CompactedRounds> FailedKinds => [.. Compacted.Where(kind => kind.Failed is not null)];

    /// <summary>The runs a dead attempt left open, which this one found and marked abandoned first (ledger.abandon_compactions, V557).</summary>
    public IReadOnlyList<long> Abandoned { get; init; } = [];

    /// <summary>Why it was refused (<see cref="CompactionVerdict.Refused"/> only): what <see cref="Refusal"/> says, as report.compaction_attempt keeps it.</summary>
    public CompactionRefusalKind? RefusedFor { get; init; }

    /// <summary>
    /// Whether its row of report.compaction_attempt (V514) was written. False: the page "Bảo trì" does not see this attempt — the verdict
    /// stands, the worker's log says why, and the command says so on its standard error (it has no log).
    /// </summary>
    public bool AttemptRecorded { get; init; }
}
