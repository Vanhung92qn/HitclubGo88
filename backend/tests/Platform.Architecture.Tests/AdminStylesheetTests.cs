using System.Text.RegularExpressions;

namespace Platform.Architecture.Tests;

/// <summary>
/// The admin panel's pages are React over plain stylesheets, bundled into one: a class no stylesheet has fails without a word — the
/// page builds, and its layout falls apart. Bầu Cua's page was redrawn on 2026-12-26 and took <c>bc-section-head</c>, <c>bc-tab</c>
/// and <c>grid-2</c> with it; Trên Dưới's and Rồng Hổ's, which had borrowed them, broke, and nothing said so for two days.
/// </summary>
public sealed partial class AdminStylesheetTests
{
    /// <summary>Handles with no rule on purpose: a page or a reader finds the element by them, its neighbours give it its look.</summary>
    private static readonly HashSet<string> Handles = new(StringComparer.Ordinal)
    {
        "bc-people", "bc-setter", "kn-box-name", "ldc-result-panel", "ldc-st-special", "ldc-upcoming", "mn-hrow", "mt-hero-title",
        "mt-nights", "mt-removed", "ng-box-name", "nm-lines-card", "th-box-name", "tp-medal-wrap", "txp-set",
    };

    private static string Pages => Path.Combine(RepositoryLayout.BackendRoot, "src", "Platform.Admin", "web", "src");

    [Fact]
    public void Every_class_an_admin_page_names_has_a_rule_in_some_stylesheet()
    {
        var ruled = Directory.EnumerateFiles(Pages, "*.css", SearchOption.AllDirectories)
            .SelectMany(file => Selector().Matches(Block().Replace(Comment().Replace(File.ReadAllText(file), string.Empty), "{}")))
            .Select(match => match.Groups["name"].Value)
            .ToHashSet(StringComparer.Ordinal);
        var named = Directory.EnumerateFiles(Pages, "*.tsx", SearchOption.AllDirectories)
            .SelectMany(file => ClassesOf(File.ReadAllText(file)).Select(name => (Page: Path.GetFileName(file), Name: name)))
            .Distinct()
            .ToList();

        // It has looked at something: a page's own class, one inside a template, one of a ternary.
        Assert.Contains(("RongHoKtek.tsx", "rhk-board"), named);
        Assert.Contains(("RongHoKtek.tsx", "rhk-gate"), named);
        Assert.Contains(("TrenDuoi.tsx", "td-tab"), named);
        Assert.True(named.Count > 1_500, $"only {named.Count} class names read off the pages");

        // One word is as often a state (on, win) as a class of its own: only the names with a dash are a page's.
        Assert.Empty(named.Where(n => n.Name.Contains('-', StringComparison.Ordinal) && !ruled.Contains(n.Name) && !Handles.Contains(n.Name)).Select(n => $"{n.Page}: {n.Name}").Order());
        Assert.Empty(Handles.Where(h => ruled.Contains(h) || named.All(n => n.Name != h)).Order());
    }

    /// <summary>The class names written out in a page: className="a b", {`a b${…}`} and {x ? 'a' : 'b'}. A name put together from pieces is not read.</summary>
    private static IEnumerable<string> ClassesOf(string page)
    {
        foreach (Match attribute in ClassName().Matches(page))
        {
            if (attribute.Groups["plain"].Success)
            {
                foreach (var name in Names(attribute.Groups["plain"].Value))
                {
                    yield return name;
                }

                continue;
            }

            var end = attribute.Index + attribute.Length;
            for (var depth = 1; depth > 0 && end < page.Length; end++)
            {
                depth += page[end] switch { '{' => 1, '}' => -1, _ => 0 };
            }

            var expression = page[(attribute.Index + attribute.Length)..(end - 1)];
            var words = Quoted().Matches(expression).Select(m => m.Groups["text"].Value)
                // A hole is marked, so that the piece touching it ("dot-" before ${…}) is not taken for a name.
                .Concat(Template().Matches(Hole().Replace(expression, "\u0001")).Select(m => m.Groups["text"].Value));
            foreach (var name in words.SelectMany(Names))
            {
                yield return name;
            }
        }
    }

    private static IEnumerable<string> Names(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).SelectMany(Whole);

    /// <summary>A word's names: itself, or what stands before a hole that adds a second word ("chip${on ? ' on' : ''}").</summary>
    private static IEnumerable<string> Whole(string word)
    {
        var name = word.TrimEnd('\u0001');
        if (Name().IsMatch(name) && !name.EndsWith('-'))
        {
            yield return name;
        }
    }

    [GeneratedRegex(@"className=(?:""(?<plain>[^""]*)""|\{)")]
    private static partial Regex ClassName();

    [GeneratedRegex(@"\$\{[^{}]*\}")]
    private static partial Regex Hole();

    [GeneratedRegex(@"`(?<text>[^`]*)`")]
    private static partial Regex Template();

    [GeneratedRegex(@"'(?<text>[^']*)'")]
    private static partial Regex Quoted();

    [GeneratedRegex(@"^-?[_a-zA-Z][\w-]*$")]
    private static partial Regex Name();

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();

    [GeneratedRegex(@"\{[^{}]*\}")]
    private static partial Regex Block();

    [GeneratedRegex(@"\.(?<name>-?[_a-zA-Z][\w-]*)")]
    private static partial Regex Selector();
}
