namespace Platform.Architecture.Tests;

/// <summary>
/// The code is written on Windows and runs on Linux: CRLF breaks bash and the Docker toolchain, and a BOM
/// before <c>#!</c> breaks every script. Checked by reading raw bytes — on the workstation's Git Bash,
/// <c>grep -c $'\r'</c> was observed to count every line of an LF file, so text tools are not trusted here.
/// </summary>
public sealed class RepositoryHygieneTests
{
    private static readonly string[] CheckedFolders = ["backend", "deploy", "docs", "tools", "e2e"];

    private static readonly string[] CheckedRootFiles =
        ["CLAUDE.md", "README.md", ".gitignore", ".gitattributes", ".editorconfig"];

    private static readonly HashSet<string> IgnoredFolderNames =
        new(["bin", "obj", ".vs", "TestResults", "node_modules"], StringComparer.Ordinal);

    private static readonly HashSet<string> TextExtensions = new(
        [".cs", ".csproj", ".props", ".targets", ".slnx", ".json", ".yml", ".yaml", ".md", ".sh", ".sql",
         ".conf", ".xml", ".txt", ".py", ".ps1", ".example", ".dockerignore", ".editorconfig", ".gitignore",
         ".gitattributes", ".js", ".mjs"],
        StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> TextFileNames = new(["Dockerfile", "Caddyfile"], StringComparer.Ordinal);

    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];

    [Fact]
    public void Text_files_use_LF_without_BOM()
    {
        var files = EnumerateTextFiles().ToList();

        // Guard against a check that "passes" because it looked at nothing.
        Assert.True(files.Count >= 20, $"Only {files.Count} text files found — the scan itself is broken.");
        Assert.Contains(files, f => RepositoryLayout.Relative(f) == "deploy/scripts/bootstrap-vps.sh");

        var offenders = new List<string>();
        foreach (var file in files)
        {
            var bytes = File.ReadAllBytes(file);
            if (bytes.AsSpan().StartsWith(Utf8Bom))
            {
                offenders.Add($"{RepositoryLayout.Relative(file)}: UTF-8 BOM");
            }

            if (bytes.AsSpan().Contains((byte)'\r'))
            {
                offenders.Add($"{RepositoryLayout.Relative(file)}: CR (CRLF line endings)");
            }
        }

        Assert.True(offenders.Count == 0, "Files must be LF without BOM:\n" + string.Join('\n', offenders));
    }

    private static IEnumerable<string> EnumerateTextFiles()
    {
        foreach (var name in CheckedRootFiles)
        {
            var path = Path.Combine(RepositoryLayout.RepositoryRoot, name);
            if (File.Exists(path))
            {
                yield return path;
            }
        }

        foreach (var folder in CheckedFolders)
        {
            var root = new DirectoryInfo(Path.Combine(RepositoryLayout.RepositoryRoot, folder));
            if (!root.Exists)
            {
                continue;
            }

            foreach (var file in Walk(root))
            {
                yield return file;
            }
        }
    }

    private static IEnumerable<string> Walk(DirectoryInfo directory)
    {
        foreach (var file in directory.EnumerateFiles())
        {
            if (TextFileNames.Contains(file.Name) || TextExtensions.Contains(file.Extension))
            {
                yield return file.FullName;
            }
        }

        foreach (var child in directory.EnumerateDirectories())
        {
            if (IgnoredFolderNames.Contains(child.Name))
            {
                continue;
            }

            foreach (var file in Walk(child))
            {
                yield return file;
            }
        }
    }
}
