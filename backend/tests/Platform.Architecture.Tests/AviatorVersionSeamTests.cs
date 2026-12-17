using System.Text.RegularExpressions;

namespace Platform.Architecture.Tests;

/// <summary>
/// Aviator's family store plays whichever version it is given (CLAUDE.md §2; docs/cong/SO-LUAT-NHOM-A.md §23): a version's own rules
/// reach it as one <c>AviatorVersion</c>, so Platform.Infrastructure names nothing of a version — Classic's namespace
/// (<c>Games.Aviator.Classic</c>) or a type of it —, in code or in a doc comment's reference. Read from the sources.
/// </summary>
public sealed partial class AviatorVersionSeamTests
{
    private const string Infrastructure = "backend/src/Platform.Infrastructure/";
    private const string Host = "backend/src/Platform.GameHost/Games/Aviator/";

    [Fact]
    public void The_infrastructure_names_nothing_of_a_version()
    {
        var infrastructure = Sources(Infrastructure);

        // A check that looked at nothing proves nothing.
        Assert.True(infrastructure.Count > 100, $"{infrastructure.Count} source files read");
        Assert.Contains(Infrastructure + "Games/Aviator/AviatorRoundStore.cs", infrastructure.Keys);
        var naming = infrastructure.Where(file => VersionName().IsMatch(file.Value)).Select(file => file.Key).ToList();
        Assert.True(naming.Count == 0, $"A version named in the infrastructure: {string.Join(", ", naming)}");

        // The scan sees what it looks for: the host, which plays Classic, names it.
        Assert.Contains(Sources(Host), file => VersionName().IsMatch(file.Value));
    }

    private static Dictionary<string, string> Sources(string folder) =>
        Directory.EnumerateFiles(Path.Combine(RepositoryLayout.RepositoryRoot, folder), "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToDictionary(RepositoryLayout.Relative, File.ReadAllText);

    // Classic's namespace or one of its types, however reached: "using Games.Aviator.Classic;", an alias, a qualified name, a cref.
    [GeneratedRegex(@"\bAviator\.Classic\b|\bClassic(Rules|JackpotFlight)\b", RegexOptions.CultureInvariant)]
    private static partial Regex VersionName();
}
