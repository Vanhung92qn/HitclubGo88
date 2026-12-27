using System.Globalization;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Reconciliation;
using Platform.Infrastructure.Retention;

namespace Platform.Infrastructure.Maintenance;

/// <summary>How loud a maintenance alert is: worth a look, or worth doing something now.</summary>
public enum AlertLevel
{
    Warning = 1,
    Urgent = 2,
}

/// <summary>
/// One thing the nightly maintenance warns of (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7): its level, what it is about (<see cref="Kind"/>, a
/// word a page renders in its own language) and of what (<see cref="Subject"/>: a group not measured, a retention table, a failure's kind),
/// the number it is told from (<see cref="Percent"/>; <see cref="Amount"/>: hours, minutes, a count, bytes a day), and the same said in
/// English for the night's log.
/// </summary>
public sealed record MaintenanceAlert(AlertLevel Level, string Kind, string Words, double? Percent = null, string? Subject = null, double? Amount = null);

/// <summary>What the page's alerts are told from (<see cref="MaintenanceVerdict.OfPage"/>): the database's clock — every row they read was
/// stamped by it —, the newest host report, the newest runs, and how fast the database grows. Of the compaction (§14): the two newest real
/// attempts that were not refused for the lock (<see cref="TellingAttempts"/>, newest first: what the compaction last did — a dry run is not
/// one, and two runs that met say nothing of it), and whether a session holds its advisory lock (<see cref="CompactionLockHeld"/>: read
/// before the rest, null when not known).</summary>
public sealed record MaintenanceFacts(
    DateTimeOffset Now,
    MaintenanceHost? Host,
    MaintenanceCompaction? Compaction,
    MaintenanceReconcile? Reconcile,
    IReadOnlyList<MaintenanceRetention> Retention,
    long? DbGrowthPerDay,
    IReadOnlyList<MaintenanceAttempt>? TellingAttempts = null,
    bool? CompactionLockHeld = null,
    MaintenanceOrders? Orders = null);

/// <summary>
/// The page "Tác vụ nền" as the maintenance judges it (V560, §20): the orders waiting (when ordered), the orders found lost within
/// <see cref="MaintenanceVerdict.OrderLostShown"/> (when found so), and the tasks whose schedule the admin paused (since when). A task is
/// named as the page's URL names it: compaction, retention.
/// </summary>
public sealed record MaintenanceOrders(
    IReadOnlyList<MaintenanceOrderAt> Waiting,
    IReadOnlyList<MaintenanceOrderAt> Lost,
    IReadOnlyList<MaintenanceOrderAt> Paused);

/// <summary>One order or pause of a task, and the instant the maintenance judges it by.</summary>
public sealed record MaintenanceOrderAt(string Task, DateTimeOffset At);

/// <summary>The newest host report: when, what it measured, and whether the labelled containers could be listed.</summary>
public sealed record MaintenanceHost(DateTimeOffset CheckedAt, HostDisk? Disk, HostDocker? Docker, bool ContainersListed = true);

/// <summary>
/// The ledger compaction's newest run: not finished while <see cref="FinishedAt"/> is null — and over all the same once
/// <see cref="EndedAt"/> is not (V557: ended partly, a kind of round having stopped, or found abandoned by the attempt after it).
/// </summary>
public sealed record MaintenanceCompaction(DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, DateTimeOffset? EndedAt);

/// <summary>
/// One attempt of the compaction as report.compaction_attempt keeps it (V514; codes: <see cref="Ledger.Compaction.CompactionAttempts"/>) —
/// and whether a kind of round stopped in it: its run ended partly (V557), not the card tables alone.
/// </summary>
public sealed record MaintenanceAttempt(DateTimeOffset EndedAt, short Verdict, short? Refusal, string? Why, bool KindsStopped);

/// <summary>The reconciliation's newest run.</summary>
public sealed record MaintenanceReconcile(DateTimeOffset RanAt, bool Clean, int Violations, string? Failed);

/// <summary>The data retention's newest pass of one table (its name as DataRetention.Families has it).</summary>
public sealed record MaintenanceRetention(string Family, DateTimeOffset StartedAt, string? Failed);

/// <summary>The thresholds as the page draws and words them — the server's own (<see cref="MaintenanceVerdict.Thresholds"/>), so a page
/// never says one number while the verdict uses another.</summary>
public sealed record MaintenanceThresholds(
    double DiskWarningPercent,
    double DiskUrgentPercent,
    double DiskRawUrgentPercent,
    double ReportStaleHours,
    double CompactionStuckHours,
    double CompactionStaleHours,
    double ReconcileStaleMinutes,
    double RetentionStaleHours,
    long DbGrowthWarningBytesPerDay,
    double GrowthLeastHours,
    double CompactionDeadAfterMinutes,
    double OrderWaitingMinutes,
    double OrderLostHours);

/// <summary>
/// The thresholds of the maintenance (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7) — in one place, for the worker's <c>host-report</c> (what it
/// prints to the night's log) and for the admin's page "Bảo trì" alike.
/// </summary>
public static class MaintenanceVerdict
{
    /// <summary>The disk past this much full, the build cache BuildKit can give back not counted: worth a look.</summary>
    public const double DiskWarningPercent = 70;

    /// <summary>The disk past this much full, the same way counted: worth doing something now.</summary>
    public const double DiskUrgentPercent = 85;

    /// <summary>
    /// The disk itself past this much full, the build cache counted as used: worth doing something now, whatever the cache could give back.
    /// BuildKit collects its cache only around a build (docs/THIET-KE-VONG-DOI-DU-LIEU.md §2.3): a week without a deploy and the disk fills
    /// while the percentage above, the cache taken off, still looks calm (the adversarial review of step 14, 2026-11-26).
    /// </summary>
    public const double DiskRawUrgentPercent = 90;

    public const string DiskKind = "disk";
    public const string DiskRawKind = "disk_raw";
    public const string UnmeasuredKind = "unmeasured";

    /// <summary>
    /// How full the disk is, the build cache BuildKit can give back taken off what is used when docker was measured (the owner keeps the
    /// cache until the end of the development push, 2026-11-25: BuildKit's own collection is what frees it): used over used and free, as df
    /// counts its own percentage. Null when the disk was not measured.
    /// </summary>
    public static double? DiskPercent(HostDisk? disk, HostDocker? docker)
    {
        if (disk is null)
        {
            return null;
        }

        // Each is at most the disk's size (HostReports): their sum does not wrap round.
        var usable = disk.UsedBytes + disk.FreeBytes;
        if (usable <= 0)
        {
            return null;
        }

        var used = Math.Max(0, disk.UsedBytes - (docker?.BuildCacheReclaimableBytes ?? 0));
        return used * 100.0 / usable;
    }

    /// <summary>How full the disk itself is, nothing taken off: used over used and free, as df counts it. Null when not measured.</summary>
    public static double? RawDiskPercent(HostDisk? disk) => DiskPercent(disk, null);

    /// <summary>
    /// What the host's numbers warn of: the disk past a threshold (the cache taken off, and the disk itself), every group the script could
    /// not measure, and the labelled containers it could not list (<paramref name="containersListed"/> false: none was removed).
    /// </summary>
    public static IReadOnlyList<MaintenanceAlert> OfHost(HostDisk? disk, HostDocker? docker, bool containersListed = true)
    {
        var alerts = new List<MaintenanceAlert>();
        if (DiskPercent(disk, docker) is { } percent)
        {
            var counted = docker is null
                ? "the build cache counted as used (docker was not measured)"
                : string.Create(CultureInfo.InvariantCulture, $"{docker.BuildCacheReclaimableBytes / 1e9:0.0} GB of build cache BuildKit can give back not counted");
            if (percent > DiskUrgentPercent)
            {
                alerts.Add(new MaintenanceAlert(AlertLevel.Urgent, DiskKind,
                    string.Create(CultureInfo.InvariantCulture, $"the disk is {percent:0.0#} % full, {counted} (urgent above {DiskUrgentPercent} %)"), percent));
            }
            else if (percent > DiskWarningPercent)
            {
                alerts.Add(new MaintenanceAlert(AlertLevel.Warning, DiskKind,
                    string.Create(CultureInfo.InvariantCulture, $"the disk is {percent:0.0#} % full, {counted} (a warning above {DiskWarningPercent} %)"), percent));
            }
        }

        if (RawDiskPercent(disk) is { } raw && raw > DiskRawUrgentPercent)
        {
            alerts.Add(new MaintenanceAlert(AlertLevel.Urgent, DiskRawKind,
                string.Create(CultureInfo.InvariantCulture,
                    $"the disk itself is {raw:0.0#} % full, the build cache counted (urgent above {DiskRawUrgentPercent} %): BuildKit collects its cache only around a build"),
                raw));
        }

        if (disk is null)
        {
            alerts.Add(new MaintenanceAlert(AlertLevel.Warning, UnmeasuredKind, "the disk could not be measured: how full it is is not known",
                Subject: HostReports.DiskGroup));
        }

        if (docker is null)
        {
            alerts.Add(new MaintenanceAlert(AlertLevel.Warning, UnmeasuredKind,
                "docker system df could not be measured: images, volumes and the build cache are not known", Subject: HostReports.DockerGroup));
        }

        if (!containersListed)
        {
            alerts.Add(new MaintenanceAlert(AlertLevel.Warning, UnmeasuredKind,
                "the labelled one-off containers could not be listed: none was removed, and whether any was due is not known",
                Subject: HostReports.ContainersGroup));
        }

        return alerts;
    }

    // ----- the admin's page "Bảo trì" (step 15) -----

    /// <summary>No host report younger than this: the night's maintenance did not run, or its report was not written.</summary>
    public static readonly TimeSpan ReportStale = TimeSpan.FromHours(26);

    /// <summary>A compaction run started longer ago than this and not finished: stuck (a night's run takes minutes).</summary>
    public static readonly TimeSpan CompactionStuck = TimeSpan.FromHours(1);

    /// <summary>No real compaction attempt that ran within this — not a dry run, not one refused for the lock (before the first: no run started
/// within it): the 04:30 schedule did not run, or did not get to.</summary>
    public static readonly TimeSpan CompactionStale = TimeSpan.FromHours(26);

    /// <summary>
    /// A run not finished, started longer ago than this, and no session holds the advisory lock COMPACT1: it stopped mid-way. A run takes
    /// the lock before it opens its row, so a run just opened is no younger than its lock — the margin is for the page's two reads.
    /// </summary>
    public static readonly TimeSpan CompactionDeadAfter = TimeSpan.FromMinutes(2);

    /// <summary>
    /// A run of the reconciliation at most, with a deploy's own downtime inside it: the longest seen took 449 s (2026-12-14, before five
    /// of its checks were rewritten).
    /// </summary>
    public static readonly TimeSpan ReconcileRunAtMost = TimeSpan.FromMinutes(9);

    // The job's own defaults (ReconciliationService runs on them in production). Declared before ReconcileStale: static fields are
    // initialized in the order they are written.
    private static readonly ReconciliationOptions ReconcileJob = new();

    /// <summary>
    /// No reconciliation kept within this: the job is not running. The longest gap a running job leaves is a deploy's — the pause after
    /// the last run kept, a run the old worker's stop cuts short, the new worker's first-run delay, then a whole run
    /// (<see cref="ReconciliationService"/>) — each run taken at <see cref="ReconcileRunAtMost"/>: 50 minutes with the job's defaults.
    /// It was 15 ("it runs every 5 minutes, so two have been missed": its pause then), which such a deploy crossed once the pause began after a run
    /// and the first run waited (2026-12-14): an urgent alert that was not.
    /// </summary>
    public static readonly TimeSpan ReconcileStale = ReconcileJob.Interval + ReconcileJob.FirstRunDelay + 2 * ReconcileRunAtMost;

    /// <summary>No pass of a retention table within this: the 05:15 schedule did not run.</summary>
    public static readonly TimeSpan RetentionStale = TimeSpan.FromHours(26);

    /// <summary>
    /// An order of the page "Tác vụ nền" waiting longer than this: no worker takes the orders — a worker that does expires one at
    /// <see cref="BackgroundTasks.WaitLimit"/> (§20).
    /// </summary>
    public static readonly TimeSpan OrderWaitingStale = TimeSpan.FromMinutes(15);

    /// <summary>An order found lost (its worker went away mid-run) is told for this long.</summary>
    public static readonly TimeSpan OrderLostShown = TimeSpan.FromHours(24);

    /// <summary>The database growing faster than this a day is worth a look (§7.7).</summary>
    public const long DbGrowthWarningBytesPerDay = 500_000_000;

    /// <summary>The growth is told over at least this long: two reports of one night say nothing of a day.</summary>
    public static readonly TimeSpan GrowthLeast = TimeSpan.FromHours(20);

    public const string NoReportKind = "no_report";
    public const string StaleReportKind = "stale_report";
    public const string CompactionStuckKind = "compaction_stuck";

    /// <summary>What a <see cref="CompactionStaleKind"/> is told from: the attempts that tell (V514), or — before the first — the runs.</summary>
    public const string StaleByAttempts = "attempts";

    /// <summary>See <see cref="StaleByAttempts"/>.</summary>
    public const string StaleByRuns = "runs";
    public const string CompactionStaleKind = "compaction_stale";
    public const string CompactionDiedKind = "compaction_died";
    public const string CompactionNotCleanKind = "compaction_not_clean";
    public const string CompactionRefusedKind = "compaction_refused";
    public const string CompactionFailedKind = "compaction_failed";
    public const string CompactionPartlyKind = "compaction_partly";
    public const string ReconcileFailedKind = "reconcile_failed";
    public const string ReconcileDirtyKind = "reconcile_dirty";
    public const string ReconcileStaleKind = "reconcile_stale";
    public const string RetentionFailedKind = "retention_failed";
    public const string RetentionStaleKind = "retention_stale";
    public const string DbGrowthKind = "db_growth";
    public const string OrderWaitingKind = "order_waiting";
    public const string OrderLostKind = "order_lost";
    public const string TaskPausedKind = "task_paused";

    /// <summary>The thresholds above, as a page is handed them.</summary>
    public static MaintenanceThresholds Thresholds { get; } = new(
        DiskWarningPercent, DiskUrgentPercent, DiskRawUrgentPercent, ReportStale.TotalHours, CompactionStuck.TotalHours, CompactionStale.TotalHours,
        ReconcileStale.TotalMinutes, RetentionStale.TotalHours, DbGrowthWarningBytesPerDay, GrowthLeast.TotalHours, CompactionDeadAfter.TotalMinutes,
        OrderWaitingStale.TotalMinutes, OrderLostShown.TotalHours);

    /// <summary>
    /// The compaction (docs/THIET-KE-VONG-DOI-DU-LIEU.md §14), judged by its attempts (V514) that tell of it: real ones (a dry run is shown,
    /// not judged) not refused for the lock (two runs that met say nothing of the compaction — the one that held the lock writes its own).
    /// The newest of them done but not clean, refused because the books did not reconcile, or failed: urgent; done partly: urgent when a kind
    /// of round stopped in it (V557: before, such a kind made the attempt throw — failed, urgent — and a refused batch, LDG08, is money not
    /// as its rows say), a warning when the card tables alone did, urgent when the one before it was done partly too. The newest of them older than <see cref="CompactionStale"/> — before the first, the newest run
    /// started longer ago, as step 15 judged — urgent: a night with nothing to compact writes one too, so only a night that did not run
    /// says nothing, and a dry run or a run stuck while holding the lock does not hide it. And its newest run, neither finished nor ended
    /// (V557: an ended run is over — its attempt says why): stopped mid-way when no session holds the lock COMPACT1 (after
    /// <see cref="CompactionDeadAfter"/>), still running when one does (after <see cref="CompactionStuck"/>); a later run clears it.
    /// </summary>
    private static IEnumerable<MaintenanceAlert> OfCompaction(MaintenanceFacts facts)
    {
        var now = facts.Now;
        var run = facts.Compaction;
        var telling = facts.TellingAttempts ?? [];
        if (telling.Count > 0)
        {
            var last = telling[0];
            if (now - last.EndedAt > CompactionStale)
            {
                var hours = Math.Round((now - last.EndedAt).TotalHours, 1);
                yield return new MaintenanceAlert(AlertLevel.Urgent, CompactionStaleKind,
                    string.Create(CultureInfo.InvariantCulture,
                        $"no compaction attempt that ran in the last {CompactionStale.TotalHours} h ({hours} h): a dry run, or one refused because another held the lock, is not one"),
                    Subject: StaleByAttempts, Amount: hours);
            }

            switch (last.Verdict)
            {
                case CompactionAttempts.DoneNotClean:
                    yield return new MaintenanceAlert(AlertLevel.Urgent, CompactionNotCleanKind,
                        $"the newest compaction is done, but the books did not reconcile after it: {last.Why}", Subject: last.Why);
                    break;
                case CompactionAttempts.Refused when last.Refusal == CompactionAttempts.BooksNotClean:
                    yield return new MaintenanceAlert(AlertLevel.Urgent, CompactionRefusedKind,
                        $"the newest compaction was refused, the books did not reconcile before it: {last.Why}", Subject: last.Why);
                    break;
                case CompactionAttempts.Failed:
                    yield return new MaintenanceAlert(AlertLevel.Urgent, CompactionFailedKind, $"the newest compaction failed: {last.Why}", Subject: last.Why);
                    break;
                case CompactionAttempts.DonePartly:
                    var twice = telling.Count > 1 && telling[1].Verdict == CompactionAttempts.DonePartly;
                    yield return new MaintenanceAlert(last.KindsStopped || twice ? AlertLevel.Urgent : AlertLevel.Warning, CompactionPartlyKind,
                        twice
                            ? $"the two newest compactions were done partly: {last.Why}"
                            : $"the newest compaction was done partly: {last.Why}",
                        Subject: last.Why, Amount: twice ? 2 : 1);
                    break;
            }
        }
        else if (run is null)
        {
            yield return new MaintenanceAlert(AlertLevel.Urgent, CompactionStaleKind, "the ledger's compaction has never run");
        }
        else if (now - run.StartedAt > CompactionStale)
        {
            var hours = Math.Round((now - run.StartedAt).TotalHours, 1);
            yield return new MaintenanceAlert(AlertLevel.Urgent, CompactionStaleKind,
                string.Create(CultureInfo.InvariantCulture, $"no compaction run started in the last {CompactionStale.TotalHours} h ({hours} h)"),
                Subject: StaleByRuns, Amount: hours);
        }

        if (run is { FinishedAt: null, EndedAt: null })
        {
            if (facts.CompactionLockHeld == false && now - run.StartedAt > CompactionDeadAfter)
            {
                // In minutes: it is told from 2 minutes on.
                var minutes = Math.Round((now - run.StartedAt).TotalMinutes);
                yield return new MaintenanceAlert(AlertLevel.Urgent, CompactionDiedKind,
                    string.Create(CultureInfo.InvariantCulture, $"the newest compaction run started {minutes} min ago, has not finished, and no session holds its lock: it stopped mid-way"),
                    Amount: minutes);
            }
            else if (now - run.StartedAt > CompactionStuck)
            {
                var hours = Math.Round((now - run.StartedAt).TotalHours, 1);
                yield return new MaintenanceAlert(AlertLevel.Urgent, CompactionStuckKind,
                    string.Create(CultureInfo.InvariantCulture, $"the newest compaction run started {hours} h ago and has not finished"), Amount: hours);
            }
        }
    }

    /// <summary>
    /// How fast the database grows, in bytes a day: the newest report against the NEWEST one given that is at least <see cref="GrowthLeast"/>
    /// older — about the last day, so one night's surge is not averaged away over two weeks (the review of step 15). Null when none is.
    /// <paramref name="newestFirst"/>: the reports, newest first.
    /// </summary>
    public static long? GrowthPerDay(IReadOnlyList<(DateTimeOffset At, long Bytes)> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        if (newestFirst.Count < 2)
        {
            return null;
        }

        var newest = newestFirst[0];
        var older = newestFirst.Skip(1).Where(r => newest.At - r.At >= GrowthLeast).ToList();
        if (older.Count == 0)
        {
            return null;
        }

        var dayBefore = older[0];
        return (long)Math.Round((newest.Bytes - dayBefore.Bytes) / (newest.At - dayBefore.At).TotalDays);
    }

    /// <summary>
    /// What the page warns of, the most urgent first: the newest host report missing or older than <see cref="ReportStale"/> (and what its
    /// numbers say: <see cref="OfHost"/>); the compaction as its attempts and its newest run tell (<see cref="OfCompaction"/>); the
    /// reconciliation failed, not clean, or not run within <see cref="ReconcileStale"/>; a retention table failed or not passed within a
    /// day; the database growing past 500 MB a day; and of the page "Tác vụ nền" (§20, <see cref="OfOrders"/>): an order waiting past
    /// <see cref="OrderWaitingStale"/>, one found lost within <see cref="OrderLostShown"/>, a task paused — whose staleness it then tells instead.
    /// </summary>
    public static IReadOnlyList<MaintenanceAlert> OfPage(MaintenanceFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var alerts = new List<MaintenanceAlert>();
        var now = facts.Now;

        if (facts.Host is not { } host)
        {
            alerts.Add(new MaintenanceAlert(AlertLevel.Urgent, NoReportKind, "no host report at all: maintenance.sh has not run"));
        }
        else
        {
            if (now - host.CheckedAt > ReportStale)
            {
                var hours = Math.Round((now - host.CheckedAt).TotalHours, 1);
                alerts.Add(new MaintenanceAlert(AlertLevel.Urgent, StaleReportKind,
                    string.Create(CultureInfo.InvariantCulture, $"the newest host report is {hours} h old (more than {ReportStale.TotalHours} h)"), Amount: hours));
            }

            alerts.AddRange(OfHost(host.Disk, host.Docker, host.ContainersListed));
        }

        alerts.AddRange(OfCompaction(facts));

        if (facts.Reconcile is not { } reconcile)
        {
            alerts.Add(new MaintenanceAlert(AlertLevel.Urgent, ReconcileStaleKind, "the reconciliation has never run"));
        }
        else
        {
            if (reconcile.Failed is { } failed)
            {
                alerts.Add(new MaintenanceAlert(AlertLevel.Urgent, ReconcileFailedKind, $"the newest reconciliation could not run ({failed})", Subject: failed));
            }
            else if (!reconcile.Clean)
            {
                alerts.Add(new MaintenanceAlert(AlertLevel.Urgent, ReconcileDirtyKind,
                    string.Create(CultureInfo.InvariantCulture, $"the newest reconciliation is not clean: {reconcile.Violations} violation(s)"), Amount: reconcile.Violations));
            }

            if (now - reconcile.RanAt > ReconcileStale)
            {
                var minutes = Math.Round((now - reconcile.RanAt).TotalMinutes, 1);
                alerts.Add(new MaintenanceAlert(AlertLevel.Urgent, ReconcileStaleKind,
                    string.Create(CultureInfo.InvariantCulture, $"no reconciliation in the last {ReconcileStale.TotalMinutes} minutes ({minutes})"), Amount: minutes));
            }
        }

        foreach (var family in DataRetention.Families)
        {
            var pass = facts.Retention.FirstOrDefault(r => r.Family == family.Name);
            if (pass is null)
            {
                alerts.Add(new MaintenanceAlert(AlertLevel.Warning, RetentionStaleKind, $"{family.Name} has never been passed", Subject: family.Name));
                continue;
            }

            if (pass.Failed is { } failed)
            {
                alerts.Add(new MaintenanceAlert(AlertLevel.Warning, RetentionFailedKind, $"the newest pass of {family.Name} failed ({failed})", Subject: family.Name));
            }

            if (now - pass.StartedAt > RetentionStale)
            {
                var hours = Math.Round((now - pass.StartedAt).TotalHours, 1);
                alerts.Add(new MaintenanceAlert(AlertLevel.Warning, RetentionStaleKind,
                    string.Create(CultureInfo.InvariantCulture, $"no pass of {family.Name} in the last {RetentionStale.TotalHours} h ({hours} h)"), Subject: family.Name, Amount: hours));
            }
        }

        if (facts.DbGrowthPerDay is { } growth && growth > DbGrowthWarningBytesPerDay)
        {
            alerts.Add(new MaintenanceAlert(AlertLevel.Warning, DbGrowthKind,
                string.Create(CultureInfo.InvariantCulture, $"the database grows {growth / 1e9:0.00} GB a day (a warning above {DbGrowthWarningBytesPerDay / 1e9:0.0} GB)"), Amount: growth));
        }

        if (facts.Orders is { } orders)
        {
            OfOrders(orders, now, alerts);
        }

        // The most urgent first; within a level, in the order above (OrderBy is stable).
        return [.. alerts.OrderByDescending(a => a.Level)];
    }

    /// <summary>
    /// The page "Tác vụ nền" (§20): the oldest order of a task waiting past <see cref="OrderWaitingStale"/> — no worker takes the orders —
    /// and the newest found lost within <see cref="OrderLostShown"/>, a warning each; a task the admin paused, a warning that replaces its
    /// staleness — a paused schedule runs nothing, and says so once instead of urgently every two hours (its failures are still told).
    /// </summary>
    private static void OfOrders(MaintenanceOrders orders, DateTimeOffset now, List<MaintenanceAlert> alerts)
    {
        foreach (var waiting in orders.Waiting.GroupBy(o => o.Task, StringComparer.Ordinal).Select(g => g.MinBy(o => o.At)!))
        {
            if (now - waiting.At > OrderWaitingStale)
            {
                var minutes = Math.Round((now - waiting.At).TotalMinutes, 1);
                alerts.Add(new MaintenanceAlert(AlertLevel.Warning, OrderWaitingKind,
                    string.Create(CultureInfo.InvariantCulture, $"an order of the {waiting.Task} has waited {minutes} minutes (more than {OrderWaitingStale.TotalMinutes}): no worker takes the orders"),
                    Subject: waiting.Task, Amount: minutes));
            }
        }

        foreach (var lost in orders.Lost.GroupBy(o => o.Task, StringComparer.Ordinal).Select(g => g.MaxBy(o => o.At)!))
        {
            if (now - lost.At <= OrderLostShown)
            {
                var hours = Math.Round(Math.Max(0, (now - lost.At).TotalHours), 1);
                alerts.Add(new MaintenanceAlert(AlertLevel.Warning, OrderLostKind,
                    string.Create(CultureInfo.InvariantCulture, $"an order of the {lost.Task} was lost {hours} h ago: its worker went away mid-run"),
                    Subject: lost.Task, Amount: hours));
            }
        }

        foreach (var paused in orders.Paused)
        {
            var hours = Math.Round(Math.Max(0, (now - paused.At).TotalHours), 1);
            alerts.Add(new MaintenanceAlert(AlertLevel.Warning, TaskPausedKind,
                string.Create(CultureInfo.InvariantCulture, $"the {paused.Task} schedule has been paused for {hours} h: it runs nothing until resumed"),
                Subject: paused.Task, Amount: hours));
            var stale = BackgroundTasks.TryParseTask(paused.Task, out var task)
                ? task == BackgroundTask.Compaction ? CompactionStaleKind : RetentionStaleKind
                : null;
            alerts.RemoveAll(a => a.Kind == stale);
        }
    }
}
