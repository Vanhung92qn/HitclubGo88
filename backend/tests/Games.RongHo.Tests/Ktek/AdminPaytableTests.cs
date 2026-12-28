using System.Globalization;
using System.Text.RegularExpressions;
using Games.RongHo.Ktek;

namespace Games.RongHo.Tests.Ktek;

/// <summary>
/// The admin's Rồng Hổ board prints each gate's "1 ăn N" and works out what the house keeps from rates written in its own source
/// (Platform.Admin/web/src/RongHoKtek.tsx), because the board's answer carries none. 🔴 They are a COPY of
/// <see cref="RongHoKtekPaytable"/>, and the page first came with the Dual bundle's — a tie of nine where this version pays sixteen.
/// This holds the copy to the rules, gate by gate.
/// </summary>
public sealed class AdminPaytableTests
{
    [Fact]
    public void Every_gate_of_the_admin_page_prints_this_versions_rate()
    {
        var page = ReadPage();
        var written = Regex.Match(
            page,
            @"const PAYS = \{ main: (?<main>[\d_]+), tie: (?<tie>[\d_]+), colour: (?<colour>[\d_]+), highLow: (?<highLow>[\d_]+), suit: (?<suit>[\d_]+) \}");
        Assert.True(written.Success, "RongHoKtek.tsx: no PAYS table of the five rates");

        var boxes = Regex.Matches(page, @"\{ gate: (?<gate>\d+), face: '[^']+', cls: '[^']+', pays: PAYS\.(?<pays>\w+) \}")
            .Select(m => (Gate: int.Parse(m.Groups["gate"].Value, CultureInfo.InvariantCulture), Pays: Units(written, m.Groups["pays"].Value)))
            .OrderBy(b => b.Gate)
            .ToList();

        Assert.Equal(RongHoKtekGates.All.Select(g => ((int)g, RongHoKtekPaytable.ListedReturnUnits(g))), boxes);
    }

    [Fact]
    public void The_admin_page_gives_back_what_a_tie_gives_back()
    {
        var refund = Regex.Match(ReadPage(), @"const TIE_REFUND = (?<refund>[\d_]+)");
        Assert.True(refund.Success, "RongHoKtek.tsx: no TIE_REFUND");
        Assert.Equal(RongHoKtekPaytable.MainTieRefund, Units(refund, "refund"));
    }

    /// <summary>Every rate the page prints goes through the one function that reads that table: no "1:9" or "1 ăn 16" typed beside a gate.</summary>
    [Fact]
    public void The_admin_page_types_no_rate_of_its_own()
    {
        var code = Regex.Replace(ReadPage(), @"^\s*//.*$", string.Empty, RegexOptions.Multiline);
        Assert.Equal(["{rate(box.pays)}"], Regex.Matches(code, @"\{rate\([^)]*\)\}").Select(m => m.Value));
        Assert.DoesNotMatch(@"1 ăn \d|['""]1:\d", code);
    }

    private static long Units(Match written, string gates) =>
        long.Parse(written.Groups[gates].Value.Replace("_", string.Empty, StringComparison.Ordinal), CultureInfo.InvariantCulture);

    /// <summary>The page's source, read from the repository this test was built in.</summary>
    private static string ReadPage()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "backend", "src", "Platform.Admin", "web", "src", "RongHoKtek.tsx");
            if (File.Exists(Path.Combine(dir.FullName, "CLAUDE.md")) && File.Exists(path))
            {
                return File.ReadAllText(path);
            }
        }

        throw new InvalidOperationException($"Platform.Admin/web/src/RongHoKtek.tsx not found above {AppContext.BaseDirectory}.");
    }
}
