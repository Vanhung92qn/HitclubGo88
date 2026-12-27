using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Games.Baccarat.Tests;

/// <summary>
/// The admin's chỉnh cầu page reckons every number it shows — a box's "1 ăn N", the twelve classes' grid, what the house would
/// keep if the round came out of a class — from rates written in its own source (Platform.Admin/web/src/baccaratRoads.ts), because
/// the board's answer carries none. 🔴 Those rates are a COPY of this family's, and a copy that drifts steers the owner by figures
/// that are not the game's: a version whose tie pays ten shown as paying nine makes a losing class look like the house's best. This
/// holds the copy to <see cref="Paytable"/>, version by version, and demands a row for every version the family banks.
/// </summary>
public sealed class AdminPaytableTests
{
    /// <summary>The constant each banked version's rates are written as on the page; a new version must be named here too.</summary>
    private static readonly Dictionary<short, string> Named = new()
    {
        [BaccaratVariants.KimTaiGameId] = "PAYS_KIM_TAI",
        [BaccaratVariants.ClassicGameId] = "PAYS_CLASSIC",
    };

    /// <summary>Every game id <see cref="BaccaratVariants"/> declares — the versions the house banks, read from the source itself.</summary>
    private static readonly short[] Banked =
        [.. typeof(BaccaratVariants).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(short))
            .Select(field => (short)field.GetRawConstantValue()!)
            .Order()];

    [Fact]
    public void The_admin_pages_rates_are_this_familys_rates_version_by_version()
    {
        // The check saw the versions, and they are the ones this family banks.
        Assert.True(Banked.Length >= 2, $"{Banked.Length} banked versions found on BaccaratVariants");
        Assert.All(Banked, gameId => Assert.True(BaccaratVariants.Has(gameId), $"{gameId} is no banked version"));
        Assert.Equal(Banked, Named.Keys.Order().ToArray());

        var source = ReadAdmin("baccaratRoads.ts");
        var written = Regex.Matches(
            source,
            @"export const (?<name>PAYS_\w+): Paytable = \{ player: (?<player>[\d_]+), banker: (?<banker>[\d_]+), tie: (?<tie>[\d_]+), pair: (?<pair>[\d_]+) \}")
            .ToDictionary(m => m.Groups["name"].Value, m => new Paytable(
                Units(m.Groups["player"].Value), Units(m.Groups["banker"].Value), Units(m.Groups["tie"].Value), Units(m.Groups["pair"].Value)),
                StringComparer.Ordinal);

        // The check read the page's rates, all of them: one table a banked version and no table over.
        Assert.Equal(Named.Values.Order(StringComparer.Ordinal).ToArray(), written.Keys.Order(StringComparer.Ordinal).ToArray());
        foreach (var gameId in Banked)
        {
            Assert.Equal(BaccaratVariants.PaytableOf(gameId), written[Named[gameId]]);
        }
    }

    /// <summary>The page picks a version's rates by its game id, and has a row for every version the family banks.</summary>
    [Fact]
    public void The_admin_page_knows_every_banked_version()
    {
        var page = ReadAdmin("Baccarat.tsx");
        var table = Regex.Match(page, @"const PAYS: Record<number, R\.Paytable> = \{(?<rows>[^}]*)\}");
        Assert.True(table.Success, "Baccarat.tsx: no PAYS record");

        var rows = Regex.Matches(table.Groups["rows"].Value, @"(?<gameId>\d+): R\.(?<name>PAYS_\w+)")
            .ToDictionary(m => short.Parse(m.Groups["gameId"].Value, CultureInfo.InvariantCulture), m => m.Groups["name"].Value);
        Assert.Equal(Named, rows);

        // A gid the page has no rates for gets no page at all: the money path takes no default (CLAUDE.md rule 20).
        Assert.Contains("throw new Error(`Baccarat ${gameId}: this page has no paytable for that version.`)", page, StringComparison.Ordinal);
    }

    private static int Units(string written) => int.Parse(written.Replace("_", string.Empty, StringComparison.Ordinal), CultureInfo.InvariantCulture);

    /// <summary>A source of the admin's web app, read from the repository this test was built in.</summary>
    private static string ReadAdmin(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "backend", "src", "Platform.Admin", "web", "src", name);
            if (File.Exists(Path.Combine(dir.FullName, "CLAUDE.md")) && File.Exists(path))
            {
                return File.ReadAllText(path);
            }
        }

        throw new InvalidOperationException($"Platform.Admin/web/src/{name} not found above {AppContext.BaseDirectory}.");
    }
}
