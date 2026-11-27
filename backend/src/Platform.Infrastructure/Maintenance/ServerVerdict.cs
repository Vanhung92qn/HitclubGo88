using System.Globalization;

namespace Platform.Infrastructure.Maintenance;

/// <summary>What the page "Máy chủ" is judged on (docs/THIET-KE-VONG-DOI-DU-LIEU.md §15): the database's clock — the samples' instants are the
/// same machine's —, the newest sample not ahead of it (<see cref="ServerVerdict.Ahead"/>), the average CPU of the samples of the last
/// <see cref="ServerVerdict.CpuWindow"/> with how many there were, and how far ahead of the clock the newest sample of all stands, when
/// it does (minutes; null when none does).</summary>
public sealed record ServerFacts(DateTimeOffset Now, HostSample? Latest, int? RecentCpuMilli, int RecentSamples, double? AheadMinutes = null);

/// <summary>The thresholds as the page draws and words them — the server's own (<see cref="ServerVerdict.Thresholds"/>), so a page never says
/// one number while the verdict uses another.</summary>
public sealed record ServerThresholds(
    double StaleMinutes,
    double CpuWarningPercent,
    double CpuUrgentPercent,
    double CpuWindowMinutes,
    double MemoryWarningPercent,
    double MemoryUrgentPercent,
    double SwapWarningPercent,
    double LoadWarningPerCore,
    int ZombiesWarning);

/// <summary>
/// What the page "Máy chủ" warns of (docs/THIET-KE-VONG-DOI-DU-LIEU.md §15; the owner, 2026-11-27), red to act now, yellow to look:
/// <list type="bullet">
/// <item>red: no sample at all, or none within <see cref="Stale"/> (the cron, the script or the worker stopped); CPU above
///   <see cref="CpuUrgentPercent"/> over the last <see cref="CpuWindow"/>; memory available below <see cref="MemoryUrgentPercent"/>; a
///   container restarting over and over;</item>
/// <item>yellow: CPU above <see cref="CpuWarningPercent"/> over the same window; memory available below <see cref="MemoryWarningPercent"/>;
///   swap used above <see cref="SwapWarningPercent"/>; the 15-minute load above <see cref="LoadWarningPerCore"/> times the cores; at least
///   <see cref="ZombiesWarning"/> zombies (22/11: 1,286 of them); docker not answering the sampler; the network, the disk's I/O or a running
///   container's cgroup not measured; samples dated ahead of the database's clock (the machine's clock set back: those samples are left
///   out of the page, which goes on telling the age of the newest one not ahead).</item>
/// </list>
/// The CPU is judged on the window's average, never on one minute, and only once the window holds <see cref="CpuLeastSamples"/> samples.
/// </summary>
public static class ServerVerdict
{
    public const string NoSampleKind = "no_sample";
    public const string SampleStaleKind = "sample_stale";
    public const string CpuHighKind = "cpu_high";
    public const string MemoryLowKind = "memory_low";
    public const string SwapHighKind = "swap_high";
    public const string LoadHighKind = "load_high";
    public const string ZombiesKind = "zombies";
    public const string ContainerRestartingKind = "container_restarting";
    public const string ContainersUnmeasuredKind = "containers_unmeasured";
    public const string UnmeasuredKind = "unmeasured";
    public const string ClockAheadKind = "clock_ahead";

    /// <summary>Of a group not measured (<see cref="UnmeasuredKind"/>): the network, the disk's I/O, a running container's cgroup.</summary>
    public const string NetworkSubject = "network";
    public const string DiskIoSubject = "disk_io";
    public const string CgroupSubject = "cgroup";

    /// <summary>A sample dated further ahead of the database's clock than this is not "now": the page leaves it out, and says so.</summary>
    public static readonly TimeSpan Ahead = TimeSpan.FromMinutes(1);

    public static readonly TimeSpan Stale = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan CpuWindow = TimeSpan.FromMinutes(10);
    public const int CpuLeastSamples = 3;
    public const double CpuWarningPercent = 85;
    public const double CpuUrgentPercent = 95;
    public const double MemoryWarningPercent = 10;
    public const double MemoryUrgentPercent = 5;
    public const double SwapWarningPercent = 50;
    public const double LoadWarningPerCore = 2;
    public const int ZombiesWarning = 100;

    public static ServerThresholds Thresholds { get; } = new(
        Stale.TotalMinutes, CpuWarningPercent, CpuUrgentPercent, CpuWindow.TotalMinutes, MemoryWarningPercent, MemoryUrgentPercent,
        SwapWarningPercent, LoadWarningPerCore, ZombiesWarning);

    public static IReadOnlyList<MaintenanceAlert> Of(ServerFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var alerts = new List<MaintenanceAlert>();
        var latest = facts.Latest;
        if (latest is null)
        {
            alerts.Add(new MaintenanceAlert(AlertLevel.Urgent, NoSampleKind, "no sample of the machine yet (the cron of host-sample.py, the worker)"));
            if (facts.AheadMinutes is { } early)
            {
                alerts.Add(new MaintenanceAlert(AlertLevel.Warning, ClockAheadKind,
                    string.Create(CultureInfo.InvariantCulture, $"samples dated {Math.Round(early, 1)} minutes ahead of the database's clock"), Amount: Math.Round(early, 1)));
            }

            return alerts;
        }

        var age = facts.Now - latest.TakenAt;
        if (age > Stale)
        {
            var minutes = Math.Round(age.TotalMinutes, 1);
            alerts.Add(new MaintenanceAlert(AlertLevel.Urgent, SampleStaleKind,
                string.Create(CultureInfo.InvariantCulture, $"the newest sample is {minutes} minutes old (more than {Stale.TotalMinutes})"), Amount: minutes));
        }

        if (facts.RecentCpuMilli is { } cpu && facts.RecentSamples >= CpuLeastSamples)
        {
            var percent = 100.0 * cpu / (latest.Cores * 1000.0);
            if (percent > CpuUrgentPercent || percent > CpuWarningPercent)
            {
                alerts.Add(new MaintenanceAlert(percent > CpuUrgentPercent ? AlertLevel.Urgent : AlertLevel.Warning, CpuHighKind,
                    string.Create(CultureInfo.InvariantCulture, $"CPU {percent:0.0} % on average over the last {CpuWindow.TotalMinutes} minutes"), Percent: percent));
            }
        }

        var available = 100.0 * latest.MemoryAvailableBytes / latest.MemoryBytes;
        if (available < MemoryWarningPercent)
        {
            alerts.Add(new MaintenanceAlert(available < MemoryUrgentPercent ? AlertLevel.Urgent : AlertLevel.Warning, MemoryLowKind,
                string.Create(CultureInfo.InvariantCulture, $"memory available {available:0.0} %"), Percent: available));
        }

        if (latest.SwapBytes > 0)
        {
            var swapUsed = 100.0 * (latest.SwapBytes - latest.SwapFreeBytes) / latest.SwapBytes;
            if (swapUsed > SwapWarningPercent)
            {
                alerts.Add(new MaintenanceAlert(AlertLevel.Warning, SwapHighKind,
                    string.Create(CultureInfo.InvariantCulture, $"swap used {swapUsed:0.0} %"), Percent: swapUsed));
            }
        }

        var load = latest.Load15Hundredths / 100.0;
        if (load > LoadWarningPerCore * latest.Cores)
        {
            alerts.Add(new MaintenanceAlert(AlertLevel.Warning, LoadHighKind,
                string.Create(CultureInfo.InvariantCulture, $"the 15-minute load is {load:0.00} on {latest.Cores} cores"), Amount: load));
        }

        if (latest.Zombies >= ZombiesWarning)
        {
            alerts.Add(new MaintenanceAlert(AlertLevel.Warning, ZombiesKind,
                string.Create(CultureInfo.InvariantCulture, $"{latest.Zombies} zombie processes"), Amount: latest.Zombies));
        }

        if (latest.Containers is null)
        {
            alerts.Add(new MaintenanceAlert(AlertLevel.Warning, ContainersUnmeasuredKind, "docker did not answer the sampler: the containers are not measured"));
        }
        else
        {
            foreach (var container in latest.Containers.Where(c => c.State == "restarting"))
            {
                alerts.Add(new MaintenanceAlert(AlertLevel.Urgent, ContainerRestartingKind, $"{container.Name} is restarting", Subject: container.Name));
            }

            // A running container whose cgroup could not be read: its memory, measured the moment the sample is taken, is missing.
            if (latest.Containers.Any(c => c.State == "running" && c.MemoryBytes is null))
            {
                alerts.Add(new MaintenanceAlert(AlertLevel.Warning, UnmeasuredKind, "a running container's cgroup could not be read", Subject: CgroupSubject));
            }
        }

        if (latest.Network is null)
        {
            alerts.Add(new MaintenanceAlert(AlertLevel.Warning, UnmeasuredKind, "the network is not measured", Subject: NetworkSubject));
        }

        if (latest.DiskIo is null)
        {
            alerts.Add(new MaintenanceAlert(AlertLevel.Warning, UnmeasuredKind, "the disk's I/O is not measured", Subject: DiskIoSubject));
        }

        if (facts.AheadMinutes is { } ahead)
        {
            alerts.Add(new MaintenanceAlert(AlertLevel.Warning, ClockAheadKind,
                string.Create(CultureInfo.InvariantCulture, $"samples dated {Math.Round(ahead, 1)} minutes ahead of the database's clock"), Amount: Math.Round(ahead, 1)));
        }

        // The most urgent first; within a level, in the order above (OrderBy is stable).
        return [.. alerts.OrderByDescending(a => a.Level)];
    }
}
