using System.Text.Json;
using System.Text.RegularExpressions;

namespace Platform.Infrastructure.Maintenance;

/// <summary>
/// What deploy/scripts/maintenance.sh saw on the host one night (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7, step 14), as the worker's
/// <c>host-report</c> reads it from its stdin: ONE JSON object. A group it could not measure is null — never a zero for "not known" (CLAUDE.md
/// §3.2, rule 20) — and is named in <see cref="Unmeasured"/>.
/// </summary>
/// <param name="DryRun">A dry run removed nothing: <paramref name="Removed"/> is what it would have.</param>
/// <param name="Disk">The filesystem Docker keeps its data on, as df tells it.</param>
/// <param name="Docker">docker system df, in Docker's own rounded words.</param>
/// <param name="Removed">The exited containers labelled platform.scratch=1, ended more than 7 days before, that went (or would have).</param>
/// <param name="Revision">The commit of the checkout the script ran from; null when git could not say.</param>
/// <param name="ContainersListed">Whether the labelled containers could be listed and read: when not, none was removed, and whether any was
/// due is not known — a group not measured, as the disk can be (the adversarial review of step 14).</param>
public sealed record HostReport(bool DryRun, HostDisk? Disk, HostDocker? Docker, IReadOnlyList<string> Removed, string? Revision, bool ContainersListed = true)
{
    /// <summary>The groups not measured, in the words report.host_check keeps.</summary>
    public IReadOnlyList<string> Unmeasured
    {
        get
        {
            var unmeasured = new List<string>(2);
            if (Disk is null)
            {
                unmeasured.Add(HostReports.DiskGroup);
            }

            if (Docker is null)
            {
                unmeasured.Add(HostReports.DockerGroup);
            }

            if (!ContainersListed)
            {
                unmeasured.Add(HostReports.ContainersGroup);
            }

            return unmeasured;
        }
    }
}

/// <summary>The filesystem Docker keeps its data on, in bytes: its size, what is used, what anyone but root may still use.</summary>
public sealed record HostDisk(long Bytes, long UsedBytes, long FreeBytes);

/// <summary>What Docker's images, the containers' writable layers, the local volumes and the build cache hold, in bytes; and how much of the
/// build cache BuildKit could give back.</summary>
public sealed record HostDocker(long ImagesBytes, long ContainersBytes, long VolumesBytes, long BuildCacheBytes, long BuildCacheReclaimableBytes);

/// <summary>Reads a <see cref="HostReport"/> from what the script hands over, strictly: every field named once, nothing else, numbers whole and
/// not negative — what is refused is said, and nothing is written.</summary>
public static partial class HostReports
{
    /// <summary>The most the command reads from its stdin, in characters: a night's report is a few hundred.</summary>
    public const int MostCharacters = 64 * 1024;

    /// <summary>The most containers one night removes (report.host_check's CHECK says the same).</summary>
    public const int MostRemoved = 100;

    public const string DiskGroup = "disk";
    public const string DockerGroup = "docker";
    public const string ContainersGroup = "containers";

    private static readonly string[] Fields = ["dry_run", "disk", "docker", "removed", "listed", "revision"];
    private static readonly string[] DiskFields = ["bytes", "used_bytes", "free_bytes"];
    private static readonly string[] DockerFields = ["images_bytes", "containers_bytes", "volumes_bytes", "build_cache_bytes", "build_cache_reclaimable_bytes"];

    /// <summary>The report in <paramref name="text"/>, or why it is not one (<paramref name="refusal"/>).</summary>
    public static HostReport? Read(string text, out string? refusal)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (string.IsNullOrWhiteSpace(text))
        {
            refusal = "nothing was handed over on stdin (a docker exec without -i?)";
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 4 });
            return ReadReport(document.RootElement, out refusal);
        }
        catch (JsonException ex)
        {
            refusal = $"not one JSON object: {ex.Message}";
            return null;
        }
    }

    private static HostReport? ReadReport(JsonElement root, out string? refusal)
    {
        if (!HasExactly(root, Fields, "the report", out refusal))
        {
            return null;
        }

        var dryRun = root.GetProperty("dry_run");
        if (dryRun.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            refusal = "dry_run is true or false";
            return null;
        }

        HostDisk? disk = null;
        var diskElement = root.GetProperty("disk");
        if (diskElement.ValueKind != JsonValueKind.Null)
        {
            if (!HasExactly(diskElement, DiskFields, "disk", out refusal) || !Counts(diskElement, DiskFields, out var d, out refusal))
            {
                return null;
            }

            // Said without adding them: two counts near long.MaxValue must not wrap round into one that fits.
            if (d[0] <= 0 || d[1] > d[0] || d[2] > d[0] - d[1])
            {
                refusal = $"disk: {d[1]} used and {d[2]} free do not fit in {d[0]} bytes";
                return null;
            }

            disk = new HostDisk(d[0], d[1], d[2]);
        }

        HostDocker? docker = null;
        var dockerElement = root.GetProperty("docker");
        if (dockerElement.ValueKind != JsonValueKind.Null)
        {
            if (!HasExactly(dockerElement, DockerFields, "docker", out refusal) || !Counts(dockerElement, DockerFields, out var k, out refusal))
            {
                return null;
            }

            if (k[4] > k[3])
            {
                refusal = $"docker: {k[4]} bytes of the build cache to give back out of {k[3]}";
                return null;
            }

            docker = new HostDocker(k[0], k[1], k[2], k[3], k[4]);
        }

        var removedElement = root.GetProperty("removed");
        if (removedElement.ValueKind != JsonValueKind.Array || removedElement.GetArrayLength() > MostRemoved)
        {
            refusal = $"removed is a list of at most {MostRemoved} container names";
            return null;
        }

        var removed = new List<string>();
        foreach (var name in removedElement.EnumerateArray())
        {
            if (name.ValueKind != JsonValueKind.String || name.GetString() is not { } text || !ContainerName().IsMatch(text))
            {
                refusal = $"removed holds {name.GetRawText()}, not a container's name";
                return null;
            }

            removed.Add(text);
        }

        var listed = root.GetProperty("listed");
        if (listed.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            refusal = "listed is true or false";
            return null;
        }

        if (listed.ValueKind == JsonValueKind.False && removed.Count > 0)
        {
            refusal = "removed names containers though the labelled containers could not be listed";
            return null;
        }

        var revisionElement = root.GetProperty("revision");
        string? revision = null;
        if (revisionElement.ValueKind != JsonValueKind.Null)
        {
            if (revisionElement.ValueKind != JsonValueKind.String || revisionElement.GetString() is not { } commit || !Commit().IsMatch(commit))
            {
                refusal = "revision is a commit (40 hexadecimal digits, lower case) or null";
                return null;
            }

            revision = commit;
        }

        refusal = null;
        return new HostReport(dryRun.ValueKind == JsonValueKind.True, disk, docker, removed, revision, listed.ValueKind == JsonValueKind.True);
    }

    private static bool HasExactly(JsonElement element, string[] fields, string what, out string? refusal)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            refusal = $"{what} is a JSON object";
            return false;
        }

        var seen = new List<string>();
        foreach (var property in element.EnumerateObject())
        {
            if (!fields.Contains(property.Name, StringComparer.Ordinal) || seen.Contains(property.Name, StringComparer.Ordinal))
            {
                refusal = $"{what}: {property.Name} is not one of its fields, or comes twice ({string.Join(", ", fields)})";
                return false;
            }

            seen.Add(property.Name);
        }

        if (seen.Count != fields.Length)
        {
            refusal = $"{what} lacks {string.Join(", ", fields.Except(seen, StringComparer.Ordinal))}";
            return false;
        }

        refusal = null;
        return true;
    }

    private static bool Counts(JsonElement element, string[] fields, out long[] counts, out string? refusal)
    {
        counts = new long[fields.Length];
        for (var i = 0; i < fields.Length; i++)
        {
            var value = element.GetProperty(fields[i]);
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out counts[i]) || counts[i] < 0)
            {
                refusal = $"{fields[i]} is a whole number of bytes, not {value.GetRawText()}";
                return false;
            }
        }

        refusal = null;
        return true;
    }

    /// <summary>A Docker container's name, as Docker allows it.</summary>
    [GeneratedRegex("^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex ContainerName();

    [GeneratedRegex("^[0-9a-f]{40}$", RegexOptions.CultureInvariant)]
    private static partial Regex Commit();
}
