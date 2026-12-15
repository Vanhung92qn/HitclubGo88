using System.Text;
using System.Text.RegularExpressions;

namespace Platform.Architecture.Tests;

/// <summary>
/// One codebase, each portal run apart (CLAUDE.md §9; step 1.3 of docs/cong/KE-HOACH-HITCLUB-GO88.md): what a portal is, and which wire its
/// client speaks, is known in ONE layer — the portal layer (<c>Portal</c>, its guard and stamp, the table of portals to wires) and the
/// dialects (the <c>Dialects</c> folders), chosen once as a process is built. Everywhere else the code names no portal and asks no
/// dialect which it is:
/// <list type="bullet">
/// <item>R1 — no string literal outside that layer is a portal's name (sunwin, hitclub, go88, in any case) or the setting that names the
/// portal (<c>Platform:Portal</c>, <c>Platform__Portal</c>): business code that compares against one branches on the portal. A live
/// source that shares a name with a portal (CLAUDE.md §9: the upstream we read Live rounds from, not a deployment) is listed by file and
/// literal; an entry that no longer matches is red.</item>
/// <item>R2 — the portal's types (<c>Portal</c>, <c>WireDialect</c>, <c>WireDialects</c>) and every class declared in a <c>Dialects</c>
/// folder are named only in that layer. Business code sees <c>ISocketDialect</c>, never which dialect it is.</item>
/// </list>
/// Comments are not code: a comment may cite a portal.
/// </summary>
public sealed partial class PortalNeutralityTests
{
    private static readonly string[] PortalNames = ["sunwin", "hitclub", "go88"];

    private static readonly string[] PortalSettings = ["Platform:Portal", "Platform__Portal"];

    /// <summary>The portal layer: its files, then its folders.</summary>
    private static readonly string[] PortalLayerFiles =
    [
        "backend/src/Platform.Infrastructure/Hosting/Portal.cs",
        "backend/src/Platform.Infrastructure/Hosting/PortalGuard.cs",
        "backend/src/Platform.Infrastructure/Hosting/WireDialect.cs",
        "backend/src/Platform.Infrastructure/Hosting/PlatformHostingExtensions.cs",
        "backend/src/Platform.Infrastructure/Persistence/PortalStamp.cs",
        "backend/src/Platform.Infrastructure/Persistence/PlatformMigrator.cs",
        "backend/src/Platform.Migrator/Program.cs",
    ];

    private static readonly string[] PortalLayerFolders =
    [
        "backend/src/Platform.GameHost/Realtime/Dialects/",
        "backend/src/Platform.Api/Dialects/",
    ];

    /// <summary>Live sources named as a portal is (CLAUDE.md §9: "nguồn live"), by file and literal.</summary>
    private static readonly (string File, string Literal)[] LiveSources =
    [
        ("backend/src/Platform.Infrastructure/Games/Live/SunwinLiveProvider.cs", "Sunwin"),
        ("backend/src/Platform.Infrastructure/Games/Live/Hit/HitLiveProvider.cs", "HITCLUB"),
    ];

    private static readonly string[] PortalTypes = ["Portal", "WireDialect", "WireDialects"];

    private static readonly Lazy<IReadOnlyList<SourceFile>> Sources = new(ReadSources);

    [Fact]
    public void No_code_outside_the_portal_layer_names_a_portal_or_the_setting_that_names_it()
    {
        var sources = Sources.Value;
        var named = new List<string>();
        var liveSourcesSeen = new HashSet<(string, string)>();
        var portalLiteralsInLayer = 0;
        foreach (var source in sources)
        {
            foreach (var literal in source.Literals)
            {
                var isPortal = PortalNames.Any(name => string.Equals(literal, name, StringComparison.OrdinalIgnoreCase))
                    || PortalSettings.Any(setting => string.Equals(literal, setting, StringComparison.OrdinalIgnoreCase));
                if (!isPortal)
                {
                    continue;
                }

                if (InPortalLayer(source.Path))
                {
                    portalLiteralsInLayer++;
                }
                else if (LiveSources.Contains((source.Path, literal)))
                {
                    liveSourcesSeen.Add((source.Path, literal));
                }
                else
                {
                    named.Add($"{source.Path}: \"{literal}\"");
                }
            }
        }

        // The check saw the code: the whole of backend/src, the portal layer's own literals among it.
        Assert.True(sources.Count > 1000, $"Only {sources.Count} source files were read.");
        Assert.Contains(sources, source => source.Path == "backend/src/Platform.Infrastructure/Hosting/Portal.cs" && source.Literals.Contains("sunwin"));
        Assert.True(portalLiteralsInLayer >= 3, $"The portal layer's own literals (sunwin, hitclub, go88) were not all seen: {portalLiteralsInLayer}.");

        Assert.True(named.Count == 0, "Code outside the portal layer names a portal (CLAUDE.md §9):\n" + string.Join('\n', named));
        var stale = LiveSources.Where(entry => !liveSourcesSeen.Contains(entry)).Select(entry => $"{entry.File}: \"{entry.Literal}\"").ToList();
        Assert.True(stale.Count == 0, "A listed live source no longer matches; drop it from the list:\n" + string.Join('\n', stale));
    }

    [Fact]
    public void Only_the_portal_layer_names_the_portal_s_types_and_the_concrete_dialects()
    {
        var sources = Sources.Value;
        var dialects = sources
            .Where(source => PortalLayerFolders.Any(folder => source.Path.StartsWith(folder, StringComparison.Ordinal)))
            .SelectMany(source => ClassDeclaration().Matches(source.Code).Select(found => found.Groups[1].Value))
            .ToHashSet(StringComparer.Ordinal);

        // The check knows the dialects: both wires' socket dialects, and the registrations of each host.
        Assert.Contains("SunwinSocketDialect", dialects);
        Assert.Contains("SimmsJsonSocketDialect", dialects);
        Assert.Contains("SocketDialects", dialects);
        Assert.Contains("RestDialects", dialects);

        var restricted = new Regex(
            $@"\b(?:{string.Join('|', PortalTypes.Concat(dialects).Select(Regex.Escape))})\b",
            RegexOptions.CultureInvariant);
        var named = new List<string>();
        var namedInLayer = 0;
        foreach (var source in sources)
        {
            var found = restricted.Matches(source.Code).Select(match => match.Value).Distinct(StringComparer.Ordinal).ToList();
            if (found.Count == 0)
            {
                continue;
            }

            if (InPortalLayer(source.Path))
            {
                namedInLayer++;
            }
            else
            {
                named.Add($"{source.Path}: {string.Join(", ", found)}");
            }
        }

        // It saw them named where they may be: the hosting extensions read the portal, the registrations name the dialects.
        Assert.True(namedInLayer >= 6, $"The portal layer was seen naming its types in only {namedInLayer} files.");
        Assert.True(named.Count == 0, "Code outside the portal layer names a portal's type or a concrete dialect (CLAUDE.md §9):\n" + string.Join('\n', named));
    }

    [Fact]
    public void Every_file_the_portal_layer_lists_exists()
    {
        var paths = Sources.Value.Select(source => source.Path).ToHashSet(StringComparer.Ordinal);

        var missing = PortalLayerFiles.Where(file => !paths.Contains(file))
            .Concat(PortalLayerFolders.Where(folder => !paths.Any(path => path.StartsWith(folder, StringComparison.Ordinal))))
            .ToList();

        Assert.True(missing.Count == 0, "The portal layer lists what is not there any more:\n" + string.Join('\n', missing));
    }

    [Fact]
    public void The_lexer_reads_a_string_in_an_interpolation_hole_as_a_literal_and_a_name_there_as_code()
    {
        var file = SourceFile.Of("x.cs", """"
            var a = $"{(on ? "hitclub" : "")}{nameof(SimmsJsonSocketDialect)} {{x}} {n:#,0}";
            var b = $$"""{{Portal.Name}} {x}""";
            var c = @"say ""go88""" + 'x' + '"'; // "sunwin"
            """");

        Assert.Equal(["hitclub", "", "{}{} {x} {}", "{} {x}", "say \"go88\""], file.Literals);
        Assert.Contains("nameof(SimmsJsonSocketDialect)", file.Code, StringComparison.Ordinal);
        Assert.Contains("Portal.Name", file.Code, StringComparison.Ordinal);
        Assert.All(PortalNames, name => Assert.DoesNotContain(name, file.Code, StringComparison.OrdinalIgnoreCase));
    }

    private static bool InPortalLayer(string path) =>
        PortalLayerFiles.Contains(path) || PortalLayerFolders.Any(folder => path.StartsWith(folder, StringComparison.Ordinal));

    private static List<SourceFile> ReadSources()
    {
        var root = Path.Combine(RepositoryLayout.BackendRoot, "src");
        var separator = Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{separator}obj{separator}", StringComparison.Ordinal)
                && !file.Contains($"{separator}bin{separator}", StringComparison.Ordinal))
            .Select(file => SourceFile.Of(RepositoryLayout.Relative(file), File.ReadAllText(file)))
            .ToList();
    }

    [GeneratedRegex(@"\bclass\s+([A-Za-z_][A-Za-z0-9_]*)", RegexOptions.CultureInvariant)]
    private static partial Regex ClassDeclaration();

    /// <summary>A source file split into its code (comments dropped, every literal emptied) and the contents of its string literals.</summary>
    private sealed record SourceFile(string Path, string Code, IReadOnlyList<string> Literals)
    {
        public static SourceFile Of(string path, string source)
        {
            var lexer = new Lexer(source);
            lexer.ReadCode(hole: false);
            return new SourceFile(path, lexer.Code.ToString(), lexer.Literals);
        }
    }

    /// <summary>
    /// Splits C# into code and string literals. An interpolated string's holes are code — a string inside a hole is a literal of its
    /// own, a name inside one is code — and its text keeps a <c>{}</c> where each hole was.
    /// </summary>
    private sealed class Lexer(string source)
    {
        private int i;

        public StringBuilder Code { get; } = new(source.Length);

        public List<string> Literals { get; } = [];

        /// <summary>
        /// Reads code to the end of the source, or, in an interpolation hole, to the brace that closes the hole or the colon that opens
        /// its format, both left unread.
        /// </summary>
        public void ReadCode(bool hole)
        {
            var depth = 0;
            while (i < source.Length)
            {
                var c = source[i];
                var next = Peek(1);
                if (c == ':' && next == ':')
                {
                    Code.Append("::");
                    i += 2;
                }
                else if (hole && depth == 0 && c is '}' or ':')
                {
                    return;
                }
                else if (c == '/' && next == '/')
                {
                    while (i < source.Length && source[i] != '\n')
                    {
                        i++;
                    }
                }
                else if (c == '/' && next == '*')
                {
                    var end = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    i = end < 0 ? source.Length : end + 2;
                    Code.Append(' ');
                }
                else if (c == '\'')
                {
                    ReadChar();
                    Code.Append("' '");
                }
                else if (c == '"' || (c is '@' or '$' && StartsString()))
                {
                    ReadString();
                }
                else
                {
                    depth += c switch { '(' or '[' or '{' => 1, ')' or ']' or '}' => -1, _ => 0 };
                    Code.Append(c);
                    i++;
                }
            }
        }

        private char Peek(int ahead) => i + ahead < source.Length ? source[i + ahead] : '\0';

        private int Run(char c)
        {
            var run = 0;
            while (i + run < source.Length && source[i + run] == c)
            {
                run++;
            }

            return run;
        }

        /// <summary>Whether a run of <c>@</c> and <c>$</c> here opens a string.</summary>
        private bool StartsString()
        {
            var at = i;
            while (at < source.Length && source[at] is '@' or '$')
            {
                at++;
            }

            return at < source.Length && source[at] == '"';
        }

        private void ReadChar()
        {
            i++;
            while (i < source.Length && source[i] is not '\'' and not '\n')
            {
                i += source[i] == '\\' ? 2 : 1;
            }

            if (i < source.Length && source[i] == '\'')
            {
                i++;
            }
        }

        /// <summary>Reads one string literal: regular, verbatim or raw, interpolated or not.</summary>
        private void ReadString()
        {
            var dollars = 0;
            var verbatim = false;
            while (source[i] is '@' or '$')
            {
                dollars += source[i] == '$' ? 1 : 0;
                verbatim |= source[i] == '@';
                i++;
            }

            var quotes = Run('"');
            var raw = quotes >= 3;
            var fence = new string('"', raw ? quotes : 1);
            i += fence.Length;
            var text = new StringBuilder();
            Code.Append('"');
            while (i < source.Length)
            {
                var c = source[i];
                if (raw && string.CompareOrdinal(source, i, fence, 0, fence.Length) == 0)
                {
                    i += fence.Length;
                    break;
                }

                if (!raw && verbatim && c == '"' && Peek(1) == '"')
                {
                    text.Append('"');
                    i += 2;
                }
                else if (!raw && c == '"')
                {
                    i++;
                    break;
                }
                else if (!raw && !verbatim && c == '\n')
                {
                    break;
                }
                else if (!raw && !verbatim && c == '\\' && i + 1 < source.Length)
                {
                    text.Append(source, i, 2);
                    i += 2;
                }
                else if (dollars > 0 && c == '{')
                {
                    // Non-raw: "{{" is a brace and one left over opens a hole. Raw: a run of fewer braces than dollars is text; a longer
                    // run is text braces, then a hole opened by the last `dollars` of them.
                    var run = Run('{');
                    var opens = raw ? run >= dollars : run % 2 == 1;
                    text.Append('{', raw ? (opens ? run - dollars : run) : run / 2);
                    i += run;
                    if (opens)
                    {
                        ReadHole(raw ? dollars : 1);
                        text.Append("{}");
                    }
                }
                else if (dollars > 0 && !raw && c == '}' && Peek(1) == '}')
                {
                    text.Append('}');
                    i += 2;
                }
                else
                {
                    text.Append(c);
                    i++;
                }
            }

            Code.Append('"');
            Literals.Add(raw ? text.ToString().Trim() : text.ToString());
        }

        /// <summary>Reads an interpolation hole after its opening braces: its code, its format, then the braces that close it.</summary>
        private void ReadHole(int braces)
        {
            Code.Append(' ');
            ReadCode(hole: true);
            while (i < source.Length && source[i] != '}')
            {
                i++;
            }

            i += Math.Min(braces, Run('}'));
            Code.Append(' ');
        }
    }
}
