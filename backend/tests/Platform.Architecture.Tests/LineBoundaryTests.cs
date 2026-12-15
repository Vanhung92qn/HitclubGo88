using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Platform.Architecture.Tests;

/// <summary>
/// One repository, three blocks (CLAUDE.md §9; docs/KE-HOACH-TAI-CAU-TRUC.md §2.2): the platform, which every product line shares, and one
/// block per product line — Sunwin, and HitclubGo88 (the Hitclub and Go88 portals). The platform knows no line; the two lines never
/// reach each other. Checked on what a file DECLARES, not on what is used yet:
/// <list type="bullet">
/// <item>R0 — every C# and project file under backend/ is in a block, and the blocks' folders are where this test looks.</item>
/// <item>R1 — a project file points into no other block (a project reference, a linked source, an embedded file), except a line's
/// pointing at the platform.</item>
/// <item>R2 — a C# file declares namespaces of its own block only (a line's under its root, <c>Sunwin</c> or <c>HitclubGo88</c>; the
/// platform's under neither) and imports no other line's; a project file's global usings likewise.</item>
/// <item>R3 — no C# or project file names another block's folder; the platform names neither line's. The architecture tests, which
/// guard the boundary, name both.</item>
/// </list>
/// Until step B5 moves it to backend/platform, the shared code is where it always was — backend/src, backend/tests, backend/tools — and
/// is the platform's: a line's code leaves it for its line's folder (step C).
/// </summary>
public sealed partial class LineBoundaryTests
{
    private enum Block
    {
        Platform,
        Sunwin,
        HitclubGo88,
    }

    private static readonly (string Folder, Block Block)[] Folders =
    [
        ("backend/platform/", Block.Platform),
        ("backend/src/", Block.Platform),
        ("backend/tests/", Block.Platform),
        ("backend/tools/", Block.Platform),
        ("backend/sunwin/", Block.Sunwin),
        ("backend/hitclubgo88/", Block.HitclubGo88),
    ];

    /// <summary>Each block's own folder: its README is how this test knows it looks at the right place.</summary>
    private static readonly (Block Block, string Folder)[] HomeFolders =
    [
        (Block.Platform, "backend/platform/"),
        (Block.Sunwin, "backend/sunwin/"),
        (Block.HitclubGo88, "backend/hitclubgo88/"),
    ];

    private static readonly (Block Line, string Root)[] LineRoots =
    [
        (Block.Sunwin, "Sunwin"),
        (Block.HitclubGo88, "HitclubGo88"),
    ];

    /// <summary>The guards of the boundary, which name every block.</summary>
    private const string Guards = "backend/tests/Platform.Architecture.Tests/";

    private static readonly HashSet<string> SkippedFolders = ["bin", "obj", "node_modules", "TestResults"];

    private static readonly Lazy<IReadOnlyList<SourceFile>> Files = new(ReadFiles);

    [Fact]
    public void Every_csharp_and_project_file_is_in_a_block_and_the_blocks_are_where_the_test_looks()
    {
        var files = Files.Value;

        // Seen: the platform's projects and sources, a known one of each — a scan of the wrong place is not clean.
        Assert.Contains(files, f => f.Path == "backend/src/Platform.Core/Platform.Core.csproj");
        Assert.Contains(files, f => f.Path == "backend/src/Platform.Core/Ledger/LedgerPrimitives.cs");
        Assert.True(files.Count(f => f.IsProject) >= 50, $"only {files.Count(f => f.IsProject)} project files seen");
        Assert.True(files.Count(f => !f.IsProject) >= 1000, $"only {files.Count(f => !f.IsProject)} C# files seen");

        Assert.All(HomeFolders, home => Assert.True(
            File.Exists(Path.Combine(RepositoryLayout.RepositoryRoot, home.Folder, "README.md")),
            $"{home.Folder}README.md is missing: the {home.Block} block is not where this test looks"));

        Assert.Empty(files.Where(f => BlockOf(f.Path) is null).Select(f => f.Path));
    }

    [Fact]
    public void A_project_file_points_into_no_other_block()
    {
        var crossings = new List<string>();
        var seen = 0;
        foreach (var project in Files.Value.Where(f => f.IsProject))
        {
            var from = BlockOf(project.Path)!.Value;
            var directory = Path.GetDirectoryName(Path.Combine(RepositoryLayout.RepositoryRoot, project.Path))!;
            foreach (var include in PathIncludes(project.Text))
            {
                seen++;
                if (include.Contains("$(", StringComparison.Ordinal))
                {
                    crossings.Add($"{project.Path}: '{include}' hides its path behind a property");
                    continue;
                }

                var wildcard = include.IndexOf('*', StringComparison.Ordinal);
                var literal = (wildcard < 0 ? include : include[..wildcard]).Replace('\\', '/');
                var target = RepositoryLayout.Relative(Path.GetFullPath(Path.Combine(directory, literal))).TrimEnd('/');
                if (!target.StartsWith("backend/", StringComparison.Ordinal))
                {
                    continue;
                }

                // A block's folder itself (backend/sunwin) is in the block, as what is under it.
                var to = BlockOf(target + "/");
                if (to is null)
                {
                    crossings.Add($"{project.Path} → {target}: in no block");
                }
                else if (to != from && !(from != Block.Platform && to == Block.Platform))
                {
                    crossings.Add($"{project.Path} ({from}) → {target} ({to})");
                }
            }
        }

        Assert.True(seen >= 100, $"only {seen} paths in project files seen");
        Assert.Empty(crossings);
    }

    [Fact]
    public void A_file_declares_and_imports_only_its_own_blocks_namespaces()
    {
        var wrong = new List<string>();
        var declared = 0;
        foreach (var file in Files.Value)
        {
            var block = BlockOf(file.Path)!.Value;
            if (file.IsProject)
            {
                foreach (var name in ProjectUsings(file.Text))
                {
                    if (!MayName(block, Root(name)))
                    {
                        wrong.Add($"{file.Path} ({block}): global using {name}");
                    }
                }

                continue;
            }

            foreach (Match match in NamespaceDeclaration().Matches(file.Text))
            {
                declared++;
                var root = Root(match.Groups[1].Value);
                var mine = LineRoots.Where(l => l.Line == block).Select(l => l.Root).SingleOrDefault();
                if (mine is not null ? root != mine : LineRoots.Any(l => l.Root == root))
                {
                    wrong.Add($"{file.Path} ({block}): namespace {match.Groups[1].Value}");
                }
            }

            foreach (Match match in LineUsing().Matches(file.Text))
            {
                if (!MayName(block, match.Groups[1].Value))
                {
                    wrong.Add($"{file.Path} ({block}): {match.Value.Trim()}");
                }
            }
        }

        Assert.True(declared >= 1000, $"only {declared} namespace declarations seen");
        Assert.Empty(wrong);
    }

    [Fact]
    public void No_file_names_another_blocks_folder()
    {
        var named = new List<string>();
        foreach (var file in Files.Value.Where(f => !f.Path.StartsWith(Guards, StringComparison.Ordinal)))
        {
            var block = BlockOf(file.Path)!.Value;
            foreach (var line in file.Text.Split('\n'))
            {
                var code = line.TrimStart();
                if (code.StartsWith("//", StringComparison.Ordinal) || code.StartsWith('*'))
                {
                    continue;
                }

                foreach (Match match in LineFolder().Matches(code))
                {
                    var other = LineRoots.Single(l => l.Root.Equals(match.Groups[1].Value, StringComparison.OrdinalIgnoreCase)).Line;
                    if (other != block)
                    {
                        named.Add($"{file.Path} ({block}): {code.Trim()}");
                    }
                }
            }
        }

        Assert.Empty(named);
    }

    private static bool MayName(Block block, string root) =>
        !LineRoots.Any(l => l.Root == root) || LineRoots.Any(l => l.Line == block && l.Root == root);

    private static string Root(string name)
    {
        var bare = name.StartsWith("global::", StringComparison.Ordinal) ? name["global::".Length..] : name;
        var dot = bare.IndexOf('.', StringComparison.Ordinal);
        return dot < 0 ? bare : bare[..dot];
    }

    private static Block? BlockOf(string path)
    {
        foreach (var (folder, block) in Folders)
        {
            if (path.StartsWith(folder, StringComparison.Ordinal))
            {
                return block;
            }
        }

        return null;
    }

    /// <summary>Every Include of a project file that is a path: a project, a linked or embedded file — not a package's name.</summary>
    private static IEnumerable<string> PathIncludes(string projectText) =>
        XDocument.Parse(projectText).Descendants()
            .Where(e => e.Name.LocalName is not ("PackageReference" or "PackageVersion" or "FrameworkReference" or "Using"
                or "InternalsVisibleTo" or "AssemblyAttribute"))
            .Select(e => (string?)e.Attribute("Include"))
            .OfType<string>()
            .SelectMany(value => value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    private static IEnumerable<string> ProjectUsings(string projectText) =>
        XDocument.Parse(projectText).Descendants().Where(e => e.Name.LocalName == "Using")
            .Select(e => (string?)e.Attribute("Include")).OfType<string>();

    private static List<SourceFile> ReadFiles()
    {
        var files = new List<SourceFile>();
        Walk(RepositoryLayout.BackendRoot, files);
        return files;
    }

    private static void Walk(string directory, List<SourceFile> files)
    {
        foreach (var file in Directory.EnumerateFiles(directory))
        {
            if (file.EndsWith(".cs", StringComparison.Ordinal) || file.EndsWith(".csproj", StringComparison.Ordinal))
            {
                files.Add(new SourceFile(RepositoryLayout.Relative(file), File.ReadAllText(file)));
            }
        }

        foreach (var sub in Directory.EnumerateDirectories(directory))
        {
            if (!SkippedFolders.Contains(Path.GetFileName(sub)))
            {
                Walk(sub, files);
            }
        }
    }

    [GeneratedRegex(@"^[ \t]*(?:file[ \t]+)?namespace[ \t]+([A-Za-z_][A-Za-z0-9_.]*)", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex NamespaceDeclaration();

    [GeneratedRegex(
        @"^[ \t]*(?:global[ \t]+)?using[ \t]+(?:static[ \t]+)?(?:[A-Za-z_][A-Za-z0-9_]*[ \t]*=[ \t]*)?(?:global::)?(Sunwin|HitclubGo88)\b[^;\n]*;",
        RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex LineUsing();

    [GeneratedRegex(@"backend[\\/]+(sunwin|hitclubgo88)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LineFolder();

    private sealed record SourceFile(string Path, string Text)
    {
        public bool IsProject => Path.EndsWith(".csproj", StringComparison.Ordinal);
    }
}
