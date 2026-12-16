extern alias worker;

using System.Text;
using Platform.Tests.Composition;

namespace Platform.Api.Tests.Composition;

/// <summary>
/// The worker as its Program.cs composes it — Sunwin's, with the live feeds' keys deploy/compose.yml still sets, and a portal's (hitclub), its
/// live feeds off as deploy/compose.portal.yml has them — held line for line to the golden files recorded from the host before its blocks (step B1 of
/// docs/KE-HOACH-TAI-CAU-TRUC.md): its services, its hosted services, its endpoints, and its one-shot commands.
/// </summary>
/// <remarks>
/// <para>No database, no file, no feed: every value is a stand-in (an address that resolves nowhere, a directory that is not there), and
/// no hosted service runs (<see cref="ComposedHost{TEntryPoint}"/>). The keys are those of deploy/compose.yml that once decided what the worker
/// registered: <c>Live:Enabled</c>, <c>Live:Sunwin:Enabled</c>, <c>Live:Video:Enabled</c> (the feeds, the video broker). The feeds left with
/// cleanup 2G (docs/KE-HOACH-DON-SUNWIN.md): no key of theirs registers anything now, so both configurations compose the same worker — the
/// golden files say so until compose.yml drops the keys.</para>
/// <para>The commands are read as the worker tells them: asked for one it does not have, it names every one it has (HostArguments.Refusal).
/// The console's error stream is the worker's to write to then: these tests run alone.</para>
/// </remarks>
[Collection(nameof(WorkerCommandsAlone))]
public sealed class WorkerCompositionTests
{
    public static TheoryData<string> Configurations => new() { "sunwin", "hitclub" };

    [Theory]
    [MemberData(nameof(Configurations))]
    public async Task The_worker_is_composed_as_its_golden_file_says(string configuration)
    {
        await using var host = new ComposedHost<worker::Program>(Settings(configuration));
        var services = host.Services;
        var lines = HostComposition.Sections(host.Registered, services);
        lines.Add("## commands: what the worker says it has");
        lines.AddRange(Commands());

        // The lines were read off the host, not off nothing.
        Assert.Contains(lines, line => line == "reconcile");
        Assert.Contains(lines, line => line.StartsWith('#') && line.Contains("SlotDayBuilder", StringComparison.Ordinal));
        if (configuration == "sunwin")
        {
            Assert.Contains(lines, line => line.StartsWith('#') && line.Contains(".Live.", StringComparison.Ordinal));
        }

        HostComposition.AssertGolden($"worker.{configuration}.txt", lines);
    }

    private static Dictionary<string, string> Settings(string configuration)
    {
        var settings = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ConnectionStrings:Platform"] = "Host=unused.invalid;Database=unused;Username=unused",
            ["Identity:SignupGrant"] = "10000000",
        };
        if (configuration == "hitclub")
        {
            settings["Platform:Portal"] = "hitclub";
            settings["Live:Enabled"] = "false";
        }
        else
        {
            settings["Live:Enabled"] = "true";
            settings["Live:Sunwin:Enabled"] = "true";
            settings["Live:Video:Enabled"] = "true";
            settings["Live:Volta:Classic:Enabled"] = "true";
            settings["Live:Volta:Balance:Enabled"] = "true";
            settings["Live:SeedDirectory"] = "/unused/live-seed";
            settings["Live:ProxyUrl"] = "socks5://proxy.invalid:1080";
        }

        return settings;
    }

    private static readonly string[] NoSuchCommand = ["no-such-command"];

    /// <summary>The worker's one-shot commands, as it names them when asked for one it does not have (sorted, as it says them).</summary>
    private static List<string> Commands()
    {
        var entry = typeof(worker::Program).Assembly.EntryPoint ?? throw new InvalidOperationException("The worker has no entry point.");
        var said = new StringWriter(new StringBuilder(), System.Globalization.CultureInfo.InvariantCulture);
        var error = Console.Error;
        object? exit;
        Console.SetError(said);
        try
        {
            exit = entry.Invoke(null, [NoSuchCommand]);
        }
        finally
        {
            Console.SetError(error);
        }

        Assert.Equal(Platform.Infrastructure.Hosting.HostArguments.UnknownCommand, exit);
        const string Prefix = "unknown command 'no-such-command': this host has ";
        const string Suffix = ". Nothing was started.";
        var refusal = said.ToString().Split('\n').Select(line => line.TrimEnd('\r')).Single(line => line.StartsWith(Prefix, StringComparison.Ordinal));
        Assert.EndsWith(Suffix, refusal, StringComparison.Ordinal);
        var commands = refusal[Prefix.Length..^Suffix.Length].Split(", ").ToList();
        Assert.True(commands.Count > 20, $"The worker names {commands.Count} commands.");
        return commands;
    }
}

/// <summary>The worker's composition tests, alone: the console's error stream is the worker's while they ask it for its commands.</summary>
[CollectionDefinition(nameof(WorkerCommandsAlone), DisableParallelization = true)]
public sealed class WorkerCommandsAlone;
