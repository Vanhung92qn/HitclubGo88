using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Platform.Infrastructure.Maintenance;

/// <summary>
/// What the machine was doing, as deploy/scripts/host-sample.py took it one minute (docs/THIET-KE-VONG-DOI-DU-LIEU.md §15): ONE JSON object a
/// file. A group the script could not measure is null — never a zero for "not known" (CLAUDE.md §3.2, rule 20).
/// </summary>
/// <param name="TakenAt">When the script took it (the host's clock: the database's machine). The key.</param>
/// <param name="WindowMs">What CPU and the rates are averaged over: the minute since the script's previous run, or one second.</param>
/// <param name="CpuMilli">CPU in use, the whole machine's, in thousandths of a core.</param>
/// <param name="Containers">Every container docker knows; null when docker could not be asked in time.</param>
/// <param name="Top">The busiest processes: one line for each name in each container.</param>
public sealed record HostSample(
    DateTimeOffset TakenAt,
    int WindowMs,
    short Cores,
    int CpuMilli,
    long MemoryBytes,
    long MemoryAvailableBytes,
    long SwapBytes,
    long SwapFreeBytes,
    int Load1Hundredths,
    int Load5Hundredths,
    int Load15Hundredths,
    long UptimeSeconds,
    int Processes,
    int Zombies,
    HostSampleNetwork? Network,
    HostSampleDiskIo? DiskIo,
    IReadOnlyList<HostSampleContainer>? Containers,
    IReadOnlyList<HostSampleProcess> Top);

/// <summary>The interface of the default route, and its bytes a second.</summary>
public sealed record HostSampleNetwork(string Interface, long RxBytesPerSecond, long TxBytesPerSecond);

/// <summary>The whole disks' bytes read and written a second.</summary>
public sealed record HostSampleDiskIo(long ReadBytesPerSecond, long WriteBytesPerSecond);

/// <summary>A container as docker names it and states it; its CPU (thousandths of a core) and memory (as docker counts it) null when not
/// measured — stopped, or new since the previous run.</summary>
public sealed record HostSampleContainer(string Name, string State, int? CpuMilli, long? MemoryBytes);

/// <summary>The processes of one name in one container (null: the host's own, or docker not asked): how many, their CPU (thousandths of a
/// core) and the memory they alone hold.</summary>
public sealed record HostSampleProcess(string Name, string? Container, int Count, int CpuMilli, long MemoryBytes);

/// <summary>
/// Reads a <see cref="HostSample"/> from what the script left, strictly: every field named once, nothing else, numbers whole and within
/// what a machine can say — what is refused is said, and nothing is written. The script's file is named after the sample's instant
/// (<see cref="FileName"/>): a file whose name and content disagree is refused too.
/// </summary>
public static partial class HostSamples
{
    /// <summary>The most a sample file holds, in characters: a sample is three thousand or so.</summary>
    public const int MostCharacters = 128 * 1024;

    public const int MostContainers = 200;
    public const int MostTop = 20;

    public const string NetworkGroup = "network";
    public const string DiskIoGroup = "disk_io";
    public const string ContainersGroup = "containers";

    /// <summary>Docker's words for a container's state.</summary>
    public static readonly IReadOnlySet<string> ContainerStates =
        new HashSet<string>(["created", "restarting", "running", "removing", "paused", "exited", "dead"], StringComparer.Ordinal);

    private const long MostLoad = 10_000_000;
    private const int MostProcesses = 10_000_000;
    private const int MostProcessNameLength = 32;
    // Linux's most processes (pid_max at its largest): a leak of them is when the page matters most, never a sample refused.
    private const int MostInOneLine = 4_194_304;

    // Year 3000: past it, not an instant of this machine.
    private const long MostMilliseconds = 32_503_680_000_000;

    private static readonly string[] Fields =
    [
        "taken_at_ms", "window_ms", "cores", "cpu_milli", "memory_bytes", "memory_available_bytes", "swap_bytes", "swap_free_bytes",
        "load_hundredths", "uptime_seconds", "processes", "zombies", "network", "disk_io", "containers", "top",
    ];

    private static readonly string[] NetworkFields = ["interface", "rx_bytes_per_second", "tx_bytes_per_second"];
    private static readonly string[] DiskIoFields = ["read_bytes_per_second", "write_bytes_per_second"];
    private static readonly string[] ContainerFields = ["name", "state", "cpu_milli", "memory_bytes"];
    private static readonly string[] ProcessFields = ["name", "container", "count", "cpu_milli", "memory_bytes"];

    /// <summary>The instant a sample file is named after, or null when the name is not a sample's (the script's own half-written files, a
    /// file of anyone else's: not read).</summary>
    public static DateTimeOffset? InstantOf(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        var match = FileName().Match(fileName);
        return match.Success && long.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var ms) && ms < MostMilliseconds
            ? DateTimeOffset.FromUnixTimeMilliseconds(ms)
            : null;
    }

    /// <summary>The groups a sample could not measure, in the words the page shows.</summary>
    public static IReadOnlyList<string> UnmeasuredOf(HostSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        var groups = new List<string>(3);
        if (sample.Network is null)
        {
            groups.Add(NetworkGroup);
        }

        if (sample.DiskIo is null)
        {
            groups.Add(DiskIoGroup);
        }

        if (sample.Containers is null)
        {
            groups.Add(ContainersGroup);
        }

        return groups;
    }

    /// <summary>The sample in <paramref name="text"/>, or why it is not one (<paramref name="refusal"/>).</summary>
    public static HostSample? Read(string text, out string? refusal)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (string.IsNullOrWhiteSpace(text))
        {
            refusal = "the file is empty";
            return null;
        }

        if (text.Length > MostCharacters)
        {
            refusal = $"more than {MostCharacters} characters: not a sample";
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 4 });
            return ReadSample(document.RootElement, out refusal);
        }
        catch (JsonException ex)
        {
            refusal = $"not one JSON object: {ex.Message}";
            return null;
        }
    }

    private static HostSample? ReadSample(JsonElement root, out string? refusal)
    {
        if (!HasExactly(root, Fields, "the sample", out refusal))
        {
            return null;
        }

        if (!Whole(root, "taken_at_ms", 0, MostMilliseconds - 1, out var takenAt, out refusal)
            || !Whole(root, "window_ms", 500, 600_000, out var window, out refusal)
            || !Whole(root, "cores", 1, 1024, out var cores, out refusal))
        {
            return null;
        }

        var mostCpu = cores * 1000;
        if (!Whole(root, "cpu_milli", 0, mostCpu, out var cpu, out refusal)
            || !Whole(root, "memory_bytes", 1, long.MaxValue, out var memory, out refusal)
            || !Whole(root, "memory_available_bytes", 0, memory, out var available, out refusal)
            || !Whole(root, "swap_bytes", 0, long.MaxValue, out var swap, out refusal)
            || !Whole(root, "swap_free_bytes", 0, swap, out var swapFree, out refusal)
            || !Whole(root, "uptime_seconds", 0, long.MaxValue, out var uptime, out refusal)
            || !Whole(root, "processes", 0, MostProcesses, out var processes, out refusal)
            || !Whole(root, "zombies", 0, processes, out var zombies, out refusal))
        {
            return null;
        }

        var load = root.GetProperty("load_hundredths");
        if (load.ValueKind != JsonValueKind.Array || load.GetArrayLength() != 3)
        {
            refusal = "load_hundredths is three whole numbers";
            return null;
        }

        var loads = new long[3];
        for (var i = 0; i < 3; i++)
        {
            if (load[i].ValueKind != JsonValueKind.Number || !load[i].TryGetInt64(out loads[i]) || loads[i] < 0 || loads[i] > MostLoad)
            {
                refusal = $"load_hundredths holds {load[i].GetRawText()}, not a load in hundredths";
                return null;
            }
        }

        HostSampleNetwork? network = null;
        var networkElement = root.GetProperty("network");
        if (networkElement.ValueKind != JsonValueKind.Null)
        {
            if (!HasExactly(networkElement, NetworkFields, "network", out refusal))
            {
                return null;
            }

            var name = networkElement.GetProperty("interface");
            if (name.ValueKind != JsonValueKind.String || name.GetString() is not { } interfaceName || !Interface().IsMatch(interfaceName))
            {
                refusal = "network: interface is an interface's name";
                return null;
            }

            if (!Whole(networkElement, "rx_bytes_per_second", 0, long.MaxValue, out var rx, out refusal)
                || !Whole(networkElement, "tx_bytes_per_second", 0, long.MaxValue, out var tx, out refusal))
            {
                return null;
            }

            network = new HostSampleNetwork(interfaceName, rx, tx);
        }

        HostSampleDiskIo? diskIo = null;
        var diskElement = root.GetProperty("disk_io");
        if (diskElement.ValueKind != JsonValueKind.Null)
        {
            if (!HasExactly(diskElement, DiskIoFields, "disk_io", out refusal)
                || !Whole(diskElement, "read_bytes_per_second", 0, long.MaxValue, out var read, out refusal)
                || !Whole(diskElement, "write_bytes_per_second", 0, long.MaxValue, out var written, out refusal))
            {
                return null;
            }

            diskIo = new HostSampleDiskIo(read, written);
        }

        List<HostSampleContainer>? containers = null;
        var containersElement = root.GetProperty("containers");
        if (containersElement.ValueKind != JsonValueKind.Null)
        {
            if (containersElement.ValueKind != JsonValueKind.Array || containersElement.GetArrayLength() > MostContainers)
            {
                refusal = $"containers is a list of at most {MostContainers}, or null";
                return null;
            }

            containers = [];
            foreach (var element in containersElement.EnumerateArray())
            {
                if (ReadContainer(element, mostCpu, out refusal) is not { } container)
                {
                    return null;
                }

                if (containers.Any(c => c.Name == container.Name))
                {
                    refusal = $"containers: {container.Name} comes twice";
                    return null;
                }

                containers.Add(container);
            }
        }

        var topElement = root.GetProperty("top");
        if (topElement.ValueKind != JsonValueKind.Array || topElement.GetArrayLength() > MostTop)
        {
            refusal = $"top is a list of at most {MostTop}";
            return null;
        }

        var top = new List<HostSampleProcess>();
        foreach (var element in topElement.EnumerateArray())
        {
            if (ReadProcess(element, mostCpu, out refusal) is not { } process)
            {
                return null;
            }

            top.Add(process);
        }

        refusal = null;
        return new HostSample(
            DateTimeOffset.FromUnixTimeMilliseconds(takenAt), (int)window, (short)cores, (int)cpu, memory, available, swap, swapFree,
            (int)loads[0], (int)loads[1], (int)loads[2], uptime, (int)processes, (int)zombies, network, diskIo, containers, top);
    }

    private static HostSampleContainer? ReadContainer(JsonElement element, long mostCpu, out string? refusal)
    {
        if (!HasExactly(element, ContainerFields, "a container", out refusal))
        {
            return null;
        }

        var name = element.GetProperty("name");
        if (name.ValueKind != JsonValueKind.String || name.GetString() is not { } text || !ContainerName().IsMatch(text))
        {
            refusal = $"a container's name is {name.GetRawText()}, not a container's name";
            return null;
        }

        var state = element.GetProperty("state");
        if (state.ValueKind != JsonValueKind.String || state.GetString() is not { } word || !ContainerStates.Contains(word))
        {
            refusal = $"{text}: its state is {state.GetRawText()}, not one of docker's";
            return null;
        }

        if (!WholeOrNull(element, "cpu_milli", 0, mostCpu, out var cpu, out refusal)
            || !WholeOrNull(element, "memory_bytes", 0, long.MaxValue, out var memory, out refusal))
        {
            refusal = $"{text}: {refusal}";
            return null;
        }

        return new HostSampleContainer(text, word, cpu is { } c ? (int)c : null, memory);
    }

    private static HostSampleProcess? ReadProcess(JsonElement element, long mostCpu, out string? refusal)
    {
        if (!HasExactly(element, ProcessFields, "a process", out refusal))
        {
            return null;
        }

        var name = element.GetProperty("name");
        if (name.ValueKind != JsonValueKind.String || name.GetString() is not { } text || text.Length is 0 or > MostProcessNameLength
            || text.Any(c => c is < ' ' or > '~'))
        {
            refusal = $"a process's name is {name.GetRawText()}: 1 to {MostProcessNameLength} printable characters";
            return null;
        }

        var container = element.GetProperty("container");
        string? containerName = null;
        if (container.ValueKind != JsonValueKind.Null)
        {
            if (container.ValueKind != JsonValueKind.String || container.GetString() is not { } inside || !ContainerName().IsMatch(inside))
            {
                refusal = $"{text}: its container is {container.GetRawText()}, not a container's name or null";
                return null;
            }

            containerName = inside;
        }

        if (!Whole(element, "count", 1, MostInOneLine, out var count, out refusal)
            || !Whole(element, "cpu_milli", 0, mostCpu, out var cpu, out refusal)
            || !Whole(element, "memory_bytes", 0, long.MaxValue, out var memory, out refusal))
        {
            refusal = $"{text}: {refusal}";
            return null;
        }

        return new HostSampleProcess(text, containerName, (int)count, (int)cpu, memory);
    }

    private static bool HasExactly(JsonElement element, string[] fields, string what, out string? refusal)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            refusal = $"{what} is a JSON object";
            return false;
        }

        var seen = new List<string>(fields.Length);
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

    private static bool Whole(JsonElement element, string field, long least, long most, out long value, out string? refusal)
    {
        var number = element.GetProperty(field);
        if (number.ValueKind != JsonValueKind.Number || !number.TryGetInt64(out value) || value < least || value > most)
        {
            value = 0;
            refusal = string.Create(CultureInfo.InvariantCulture, $"{field} is a whole number from {least} to {most}, not {number.GetRawText()}");
            return false;
        }

        refusal = null;
        return true;
    }

    private static bool WholeOrNull(JsonElement element, string field, long least, long most, out long? value, out string? refusal)
    {
        if (element.GetProperty(field).ValueKind == JsonValueKind.Null)
        {
            value = null;
            refusal = null;
            return true;
        }

        var whole = Whole(element, field, least, most, out var number, out refusal);
        value = whole ? number : null;
        return whole;
    }

    /// <summary>A sample's file: <c>sample-</c>, the instant in milliseconds since the epoch (13 digits), <c>.json</c>.</summary>
    [GeneratedRegex(@"^sample-(\d{13})\.json$", RegexOptions.CultureInvariant)]
    private static partial Regex FileName();

    /// <summary>A Docker container's name, as Docker allows it.</summary>
    [GeneratedRegex("^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex ContainerName();

    /// <summary>A network interface's name, as Linux allows it (15 characters at most).</summary>
    [GeneratedRegex("^[a-zA-Z0-9_.:@-]{1,15}$", RegexOptions.CultureInvariant)]
    private static partial Regex Interface();
}
