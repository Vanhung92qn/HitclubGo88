using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

/// <summary>
/// Where the windows of the round checks open (step M5b, the portal lead's plan approval 2026-12-15, option C): the crowd's
/// (<see cref="CrowdCheckWindow"/>) and the house-banked games' (<see cref="HouseFundCheckWindow"/>, its rounds and its fund's entries).
/// A window read whatever ended in its last two hours, at every run: the round checks read only what changed of late, because what they
/// read of a round never changes once it has ended. That holds only while the runs follow each other closer than the window: a worker
/// stopped — or every run failing — for longer, while the hosts play on, left rounds that no run ever read.
/// </summary>
/// <remarks>
/// <para>So each window opens at the earlier of now and the last run that COMPLETED, less its two hours: least(now, last) − window.
/// Completed is <c>failed IS NULL</c> in report.reconcile_run (V212): a run with violations completed too — it read its whole window and
/// reported what it found, so the next one need not read from an older clean run (a violation that lasts does not widen the windows). A
/// run that failed read nothing, and is passed over. Every run, the same way: runs every 5 minutes open their windows about 2 hours and
/// 5 minutes back, as before; a worker back after hours, or the first run that completes after failed ones, reads back to the last run
/// that completed.</para>
/// <para>ran_at is clock_timestamp() at the row's INSERT, AFTER its run: ran_at − window still overlaps the window of that run (it
/// opened at its start − window), on the safe side, while a run lasts less than its window.</para>
/// <para>That is the invariant all of this rests on: a row that says "completed" was written less than the shortest window after its
/// run's snapshot — ran_at − snapshot &lt; 2 hours. A round that ended after the snapshot is not in that run; the next opens at
/// ran_at − 2 hours, so it reads that round only while ran_at − 2 hours is before the snapshot. Under it, by induction, no round falls
/// between two runs, whatever order their rows commit in: a row committed after a run's snapshot is not seen by that run, which then
/// opens at an older one — wider, never narrower. The runs every 5 minutes keep it by being short (61–91 s on production, 2026-12-15),
/// not by a check: a statement may run 2 minutes, and there are some 235 (step M5c, the portal lead's H3: not enforced on them). The
/// operator's catch-up (CatchUpReconciliation, the worker's reconcile-catch-up), whose statements may run far longer, keeps it by a
/// limit on the whole run (<see cref="CatchUpLimit"/>).</para>
/// <para>No run completed and kept (a new database, or none in the 7 days the rows are kept: ReconcileRunStore.Kept): the windows read
/// every round, as before them. least() passes a NULL by, which would make that two hours: hence the coalesce to -infinity.</para>
/// <para>V212's header says nothing reads report.reconcile_run to decide anything: since M5b these windows do (that file has run and
/// is not edited). A failure to read it fails the run (CLAUDE.md rule 20): a window is never guessed.</para>
/// <para>A run whose last completed one is older than a window reads rounds a run of two hours would have missed: it says so in a
/// notice (<see cref="WindowNoticeSql"/>), for the admin's "Vận hành" page. Not a violation. With none kept there is no run to name,
/// and no notice.</para>
/// </remarks>
public sealed partial class LedgerReconciler
{
    /// <summary>
    /// How long the operator's catch-up may take (CatchUpReconciliation, the worker's reconcile-catch-up; step M5c): the whole run —
    /// it is given up at this — and each of its statements, on its connection and on the server (one number, the portal lead's H2). For
    /// when the windows reach back further than a run every 5 minutes reads in its 2 minutes a statement, and every such run fails.
    /// Under the shortest window by more than a quarter of an hour, which is the row written after the run (on the platform's pool, 30 s
    /// a statement): its ran_at is then less than a window after its snapshot — the invariant the windows rest on (remarks above). Over
    /// it, the rounds that ended while the run was reading would be read by no run.
    /// </summary>
    public static readonly TimeSpan CatchUpLimit = TimeSpan.FromMinutes(100);

    // The newest run that completed, or -infinity when none is kept. Read inside the checks' repeatable-read transaction: every window
    // of a run opens from the same row.
    internal const string LastCompletedRun =
        "coalesce((SELECT max(rr.ran_at) FROM report.reconcile_run AS rr WHERE rr.failed IS NULL), '-infinity'::timestamptz)";

    /// <summary>Where the crowd's window opens (<see cref="CrowdCheckWindow"/>), as an SQL expression.</summary>
    internal const string CrowdWindowOpens = $"(least(clock_timestamp(), {LastCompletedRun}) - interval '{CrowdCheckWindow}')";

    /// <summary>Where the house-banked games' window opens (<see cref="HouseFundCheckWindow"/>), as an SQL expression.</summary>
    internal const string HouseFundWindowOpens = $"(least(clock_timestamp(), {LastCompletedRun}) - interval '{HouseFundCheckWindow}')";

    // One row when the last run that completed is older than a window — the one threshold where there is anything to say: while that
    // run is younger than a window, a window of its own length already overlaps the one that run read, and no round falls between them;
    // older, and the rounds between are read only because the window reaches back to it. Its subject is that run
    // (report.reconcile_run.id). None kept: no run to name, no row (the windows read every round; production keeps a row every 5 minutes
    // for 7 days).
    internal const string WindowNoticeSql = $"""
        SELECT last.id,
               format('the windows of the round checks open %s before run %s, the last that completed (at %s, more than %s ago): this run reads what no run read since',
                      '{HouseFundCheckWindow}', last.id, last.ran_at, '{HouseFundCheckWindow}')
          FROM (SELECT r.id, r.ran_at
                  FROM report.reconcile_run AS r
                 WHERE r.failed IS NULL
                 ORDER BY r.ran_at DESC
                 LIMIT 1) AS last
         WHERE last.ran_at < clock_timestamp() - least(interval '{CrowdCheckWindow}', interval '{HouseFundCheckWindow}')
         LIMIT $1
        """;
}

/// <summary>The windows of the round checks reaching back past their length (<see cref="WindowNoticeSql"/>): a notice, for the admin's "Vận hành" page.</summary>
public sealed class WindowReconciliation : IReconciliationNoticeSet
{
    /// <inheritdoc/>
    public string Name => "Window";

    /// <inheritdoc/>
    public IReadOnlyList<ReconciliationNoticeStep> Notices { get; } =
    [
        new SqlNotice(nameof(WindowNoticeSql), WindowNoticeSql),
    ];
}
