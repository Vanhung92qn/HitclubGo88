using System.Globalization;
using Platform.Infrastructure.Maintenance;

namespace Platform.Ledger.Tests.Operations;

/// <summary>A sample of production's machine as deploy/scripts/host-sample.py took it on 2026-11-27 (read-only, its --print), with its instant
/// to set: the shape the tests read and write.</summary>
public static class ProductionSample
{
    public const string Text = """
        {"taken_at_ms": TAKEN_AT, "window_ms": 1018, "cores": 8, "cpu_milli": 3648, "memory_bytes": 16768798720,
         "memory_available_bytes": 9886326784, "swap_bytes": 4294963200, "swap_free_bytes": 3547971584, "load_hundredths": [216, 272, 320],
         "uptime_seconds": 2795279, "processes": 259, "zombies": 22,
         "network": {"interface": "eth0", "rx_bytes_per_second": 41946, "tx_bytes_per_second": 26999},
         "disk_io": {"read_bytes_per_second": 0, "write_bytes_per_second": 6953007},
         "containers": [
           {"name": "ae-sexy", "state": "running", "cpu_milli": 403, "memory_bytes": 2246385664},
           {"name": "platform-gamehost-blue-1", "state": "running", "cpu_milli": 379, "memory_bytes": 705466368},
           {"name": "platform-postgres-1", "state": "running", "cpu_milli": 286, "memory_bytes": 2290843648},
           {"name": "sxx-collector", "state": "running", "cpu_milli": 47, "memory_bytes": 568561664},
           {"name": "live-monitor", "state": "running", "cpu_milli": 17, "memory_bytes": 92372992},
           {"name": "platform-worker-1", "state": "running", "cpu_milli": 10, "memory_bytes": 170184704},
           {"name": "platform-api-1", "state": "running", "cpu_milli": 8, "memory_bytes": 103997440},
           {"name": "live-gost", "state": "running", "cpu_milli": 5, "memory_bytes": 15224832},
           {"name": "platform-admin-1", "state": "running", "cpu_milli": 2, "memory_bytes": 120721408},
           {"name": "platform-caddy-1", "state": "running", "cpu_milli": 0, "memory_bytes": 33267712},
           {"name": "b52-vnc", "state": "created", "cpu_milli": null, "memory_bytes": null},
           {"name": "hit-keeper", "state": "created", "cpu_milli": null, "memory_bytes": null},
           {"name": "hit-vnc", "state": "created", "cpu_milli": null, "memory_bytes": null},
           {"name": "platform-gamehost-green-1", "state": "exited", "cpu_milli": null, "memory_bytes": null},
           {"name": "platform-migrator-1", "state": "exited", "cpu_milli": null, "memory_bytes": null}],
         "top": [
           {"name": "chrome", "container": "ae-sexy", "count": 9, "cpu_milli": 1453, "memory_bytes": 253489152},
           {"name": "postgres", "container": "platform-postgres-1", "count": 31, "cpu_milli": 1286, "memory_bytes": 499941376},
           {"name": "dotnet", "container": "platform-gamehost-blue-1", "count": 1, "cpu_milli": 392, "memory_bytes": 659480576},
           {"name": "MainThread", "container": "ae-sexy", "count": 1, "cpu_milli": 49, "memory_bytes": 1334583296},
           {"name": "dotnet", "container": "platform-worker-1", "count": 1, "cpu_milli": 49, "memory_bytes": 108556288},
           {"name": "chrome-headless", "container": "sxx-collector", "count": 7, "cpu_milli": 29, "memory_bytes": 416817152},
           {"name": "Xvfb", "container": "ae-sexy", "count": 1, "cpu_milli": 29, "memory_bytes": 5406720},
           {"name": "dotnet", "container": "platform-api-1", "count": 1, "cpu_milli": 9, "memory_bytes": 60903424},
           {"name": "LiveMonitor", "container": "live-monitor", "count": 1, "cpu_milli": 9, "memory_bytes": 56582144},
           {"name": "gost", "container": "live-gost", "count": 1, "cpu_milli": 9, "memory_bytes": 13877248},
           {"name": "dockerd", "container": null, "count": 1, "cpu_milli": 0, "memory_bytes": 144519168},
           {"name": "dotnet", "container": "platform-admin-1", "count": 1, "cpu_milli": 0, "memory_bytes": 75866112}]}
        """;

    /// <summary>The sample taken at <paramref name="at"/>, as the script's file holds it.</summary>
    public static string At(DateTimeOffset at) => Text.Replace("TAKEN_AT", at.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

    /// <summary>The file name the script gives the sample of <paramref name="at"/>.</summary>
    public static string FileOf(DateTimeOffset at) => string.Create(CultureInfo.InvariantCulture, $"sample-{at.ToUnixTimeMilliseconds():D13}.json");

    /// <summary>The sample of <paramref name="at"/>, read as the worker reads it.</summary>
    public static HostSample Read(DateTimeOffset at) => HostSamples.Read(At(at), out var refusal) ?? throw new InvalidOperationException(refusal);
}
