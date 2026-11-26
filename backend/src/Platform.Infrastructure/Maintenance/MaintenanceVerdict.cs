using System.Globalization;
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
/// stamped by it —, the newest host report, the newest runs, and how fast the database grows.</summary>
public sealed record MaintenanceFacts(
    DateTimeOffset Now,
    MaintenanceHost? Host,
    MaintenanceCompaction? Compaction,
    MaintenanceReconcile? Reconcile,
    IReadOnlyList<MaintenanceRetention> Retention,
    long? DbGrowthPerDay);

/// <summary>The newest host report: when, what it measured, and whether the labelled containers could be listed.</summary>
public sealed record MaintenanceHost(DateTimeOffset CheckedAt, HostDisk? Disk, HostDocker? Docker, bool ContainersListed = true);

/// <summary>The ledger compaction's newest run: not finished while <see cref="FinishedAt"/> is null.</summary>
public sealed record MaintenanceCompaction(DateTimeOffset StartedAt, DateTimeOffset? FinishedAt);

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
    double GrowthLeastHours);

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

    /// <summary>No compaction run started within this: the 04:30 schedule did not run.</summary>
    public static readonly TimeSpan CompactionStale = TimeSpan.FromHours(26);

    /// <summary>No reconciliation within this: it runs every 5 minutes, so two have been missed.</summary>
    public static readonly TimeSpan ReconcileStale = TimeSpan.FromMinutes(15);

    /// <summary>No pass of a retention table within this: the 05:15 schedule did not run.</summary>
    public static readonly TimeSpan RetentionStale = TimeSpan.FromHours(26);

    /// <summary>The database growing faster than this a day is worth a look (§7.7).</summary>
    public const long DbGrowthWarningBytesPerDay = 500_000_000;

    /// <summary>The growth is told over at least this long: two reports of one night say nothing of a day.</summary>
    public static readonly TimeSpan GrowthLeast = TimeSpan.FromHours(20);

    public const string NoReportKind = "no_report";
    public const string StaleReportKind = "stale_report";
    public const string CompactionStuckKind = "compaction_stuck";
    public const string CompactionStaleKind = "compaction_stale";
    public const string ReconcileFailedKind = "reconcile_failed";
    public const string ReconcileDirtyKind = "reconcile_dirty";
    public const string ReconcileStaleKind = "reconcile_stale";
    public const string RetentionFailedKind = "retention_failed";
    public const string RetentionStaleKind = "retention_stale";
    public const string DbGrowthKind = "db_growth";

    /// <summary>The thresholds above, as a page is handed them.</summary>
    public static MaintenanceThresholds Thresholds { get; } = new(
        DiskWarningPercent, DiskUrgentPercent, DiskRawUrgentPercent, ReportStale.TotalHours, CompactionStuck.TotalHours, CompactionStale.TotalHours,
        ReconcileStale.TotalMinutes, RetentionStale.TotalHours, DbGrowthWarningBytesPerDay, GrowthLeast.TotalHours);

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
    /// numbers say: <see cref="OfHost"/>); the compaction stuck or not run within a day; the reconciliation failed, not clean, or not run
    /// within 15 minutes; a retention table failed or not passed within a day; the database growing past 500 MB a day.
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

        if (facts.Compaction is not { } compaction)
        {
            alerts.Add(new MaintenanceAlert(AlertLevel.Urgent, CompactionStaleKind, "the ledger's compaction has never run"));
        }
        else
        {
            var hours = Math.Round((now - compaction.StartedAt).TotalHours, 1);
            if (compaction.FinishedAt is null && now - compaction.StartedAt > CompactionStuck)
            {
                alerts.Add(new MaintenanceAlert(AlertLevel.Urgent, CompactionStuckKind,
                    string.Create(CultureInfo.InvariantCulture, $"the newest compaction run started {hours} h ago and has not finished"), Amount: hours));
            }

            if (now - compaction.StartedAt > CompactionStale)
            {
                alerts.Add(new MaintenanceAlert(AlertLevel.Urgent, CompactionStaleKind,
                    string.Create(CultureInfo.InvariantCulture, $"no compaction run started in the last {CompactionStale.TotalHours} h ({hours} h)"), Amount: hours));
            }
        }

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

        // The most urgent first; within a level, in the order above (OrderBy is stable).
        return [.. alerts.OrderByDescending(a => a.Level)];
    }
}
