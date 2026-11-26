using System.Globalization;

namespace Platform.Infrastructure.Maintenance;

/// <summary>How loud a maintenance alert is: worth a look, or worth doing something now.</summary>
public enum AlertLevel
{
    Warning = 1,
    Urgent = 2,
}

/// <summary>
/// One thing the nightly maintenance warns of (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7): its level, what it is about (<see cref="Kind"/>, a
/// word a page renders in its own language), the percentage it is told from when it has one, and the same said in English for the night's
/// log.
/// </summary>
public sealed record MaintenanceAlert(AlertLevel Level, string Kind, string Words, double? Percent = null);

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

    public const string DiskKind = "disk";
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

    /// <summary>What the host's numbers warn of: the disk past a threshold, and every group the script could not measure.</summary>
    public static IReadOnlyList<MaintenanceAlert> OfHost(HostDisk? disk, HostDocker? docker)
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
                    string.Create(CultureInfo.InvariantCulture, $"the disk is {percent:0.0} % full, {counted} (urgent above {DiskUrgentPercent} %)"), percent));
            }
            else if (percent > DiskWarningPercent)
            {
                alerts.Add(new MaintenanceAlert(AlertLevel.Warning, DiskKind,
                    string.Create(CultureInfo.InvariantCulture, $"the disk is {percent:0.0} % full, {counted} (a warning above {DiskWarningPercent} %)"), percent));
            }
        }

        if (disk is null)
        {
            alerts.Add(new MaintenanceAlert(AlertLevel.Warning, UnmeasuredKind, "the disk could not be measured: how full it is is not known"));
        }

        if (docker is null)
        {
            alerts.Add(new MaintenanceAlert(AlertLevel.Warning, UnmeasuredKind, "docker system df could not be measured: images, volumes and the build cache are not known"));
        }

        return alerts;
    }
}
