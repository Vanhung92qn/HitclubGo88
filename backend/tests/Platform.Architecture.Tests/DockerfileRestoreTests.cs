using System.Text.RegularExpressions;

namespace Platform.Architecture.Tests;

/// <summary>
/// The image restores from the project files alone, copied one by one before the sources (backend/Dockerfile, for the restore's layer
/// cache): a project that the five published hosts reference and that is not copied there is skipped by the restore ("Skipping project …
/// because it was not found") and fails the publish with NETSDK1004 on production's build — after the merge, with every test green
/// (Bát Môn's Games.BatMon, 2026-12-17). Every project the hosts reach, through any chain of references, is copied.
/// </summary>
public sealed partial class DockerfileRestoreTests
{
    private static readonly string[] Hosts = ["Platform.Api", "Platform.GameHost", "Platform.Worker", "Platform.Migrator", "Platform.Admin"];

    [Fact]
    public void Every_project_the_published_hosts_reach_is_copied_before_the_restore()
    {
        var copied = File.ReadAllLines(Path.Combine(RepositoryLayout.BackendRoot, "Dockerfile"))
            .Select(line => CopiedProject().Match(line))
            .Where(match => match.Success)
            .Select(match => match.Groups["name"].Value)
            .ToHashSet(StringComparer.Ordinal);

        var reached = new SortedSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>(Hosts);
        while (pending.TryPop(out var name))
        {
            if (!reached.Add(name))
            {
                continue;
            }

            foreach (var reference in ProjectFile.Load($"src/{name}/{name}.csproj").ProjectReferences)
            {
                pending.Push(reference);
            }
        }

        // It saw the projects: the hosts and the games they plug in, Catte's among them.
        Assert.Contains("Platform.Core", reached);
        Assert.Contains("Games.Catte", reached);
        string[] missing = [.. reached.Where(name => !copied.Contains(name))];
        Assert.Equal(Array.Empty<string>(), missing);
    }

    [GeneratedRegex(@"^COPY src/(?<name>[A-Za-z0-9.]+)/\k<name>\.csproj src/\k<name>/$")]
    private static partial Regex CopiedProject();
}
