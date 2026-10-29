using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Games.LoDe;

namespace Platform.GameHost.Games.LoDe.Classic;

/// <summary>One station's sheet of one day as a source published it: the day, the station's name as the source writes it.</summary>
internal sealed record PublishedSheet(DateOnly Day, string Station, PrizeSheet Sheet);

/// <summary>
/// What one reading of a source page gave: the sheets it shows WHOLE, and what it shows that is not one (a station still
/// being drawn, a block that does not read) — never a sheet with a number missing or a digit too many.
/// </summary>
internal sealed record SourceReading(IReadOnlyList<PublishedSheet> Sheets, IReadOnlyList<string> Problems);

/// <summary>
/// The state lottery's results as xskt.com.vn's RSS feeds publish them (docs/THIET-KE-LO-DE.md §5.2, the main source): one
/// feed a region (<c>/rss-feed/mien-bac-xsmb.rss</c>, <c>mien-trung-xsmt</c>, <c>mien-nam-xsmn</c>), an item a day — its day
/// in its link (<c>/xsmn/ngay-28-10-2026</c>: the title has no year) —, its description a block a station ("[Cần Thơ]"; the
/// North has none), a line a prize ("ĐB: 155455", "4: 63510 - 35884 - …"). The feed glues the Central and South's seventh
/// and eighth prizes on one line, "7: 0438: 59" (= 043, then 59): read as such, or as two lines should it be fixed. Pure.
/// </summary>
internal static partial class XsktSheetReader
{
    /// <summary>The name a North sheet is published under: the feed names no station there.</summary>
    public const string NorthStation = "Miền Bắc";

    public static SourceReading Read(Region region, string xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var items = XDocument.Parse(xml).Descendants("item").ToList();
        if (items.Count == 0)
        {
            throw new FormatException("The xskt feed has no item: its shape changed.");
        }

        var layout = SheetLayout.Of(region);
        var sheets = new List<PublishedSheet>();
        var problems = new List<string>();
        foreach (var item in items)
        {
            var link = item.Element("link")?.Value ?? "";
            if (DayOfLink().Match(link) is not { Success: true } dated
                || !DateOnly.TryParseExact($"{dated.Groups[1].Value}-{dated.Groups[2].Value}-{dated.Groups[3].Value}", "d-M-yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            {
                problems.Add($"an item without a day in its link '{link}'");
                continue;
            }

            string? station = region == Region.North ? NorthStation : null;
            var prizes = new Dictionary<Prize, IReadOnlyList<string>>();
            var broken = false;
            foreach (var line in (item.Element("description")?.Value ?? "").Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0))
            {
                if (region != Region.North && StationLine().Match(line) is { Success: true } named)
                {
                    Close();
                    station = named.Groups[1].Value.Trim();
                    prizes = [];
                    broken = false;
                    continue;
                }

                if (station is null || PrizeLine().Match(line) is not { Success: true } prize)
                {
                    problems.Add($"{day:yyyy-MM-dd}: a line that is no prize of a station: '{line}'");
                    broken = true;
                    continue;
                }

                var label = prize.Groups[1].Value;
                var rest = prize.Groups[2].Value.Trim();
                if (label == "7" && region != Region.North && GluedEighth().Match(rest) is { Success: true } glued)
                {
                    broken |= !Put(prizes, Prize.Seventh, [glued.Groups[1].Value]) | !Put(prizes, Prize.Eighth, [glued.Groups[2].Value]);
                    continue;
                }

                broken |= !Put(prizes, PrizeOf(label), [.. rest.Split(" - ").Select(number => number.Trim())]);
            }

            Close();

            void Close()
            {
                if (station is null)
                {
                    return;
                }

                if (broken)
                {
                    problems.Add($"{day:yyyy-MM-dd} {station}: a prize read twice or a line that does not read");
                }
                else if (SheetReading.SheetOf(layout, prizes, out var problem) is { } sheet)
                {
                    sheets.Add(new PublishedSheet(day, station, sheet));
                }
                else
                {
                    problems.Add($"{day:yyyy-MM-dd} {station}: {problem}");
                }
            }
        }

        return new SourceReading(sheets, problems);
    }

    private static bool Put(Dictionary<Prize, IReadOnlyList<string>> prizes, Prize prize, IReadOnlyList<string> numbers) => prizes.TryAdd(prize, numbers);

    private static Prize PrizeOf(string label) => label switch
    {
        "ĐB" => Prize.Special,
        "1" => Prize.First,
        "2" => Prize.Second,
        "3" => Prize.Third,
        "4" => Prize.Fourth,
        "5" => Prize.Fifth,
        "6" => Prize.Sixth,
        "7" => Prize.Seventh,
        "8" => Prize.Eighth,
        _ => throw new FormatException($"'{label}' is no prize."),
    };

    [GeneratedRegex(@"ngay-(\d{1,2})-(\d{1,2})-(\d{4})")]
    private static partial Regex DayOfLink();

    [GeneratedRegex(@"^\[(.+)\]$")]
    private static partial Regex StationLine();

    [GeneratedRegex(@"^(ĐB|[1-8]):(.*)$")]
    private static partial Regex PrizeLine();

    [GeneratedRegex(@"^(\d{3})8:\s*(\d{2})$")]
    private static partial Regex GluedEighth();
}

/// <summary>
/// The state lottery's results as minhngoc.net.vn's region pages show them (docs/THIET-KE-LO-DE.md §5.2, the checking
/// source): <c>/ket-qua-xo-so/mien-bac.html</c>, <c>mien-trung</c>, <c>mien-nam</c>, the last seven days. A day begins at a
/// <c>td.ngay</c> cell (its date "28/10/2026"); in the Central and South a station is a table from its <c>td.tinh</c> cell (its
/// name) to that table's end, in the North the day's own table; a prize is a <c>td.giaidb</c>, <c>td.giai1</c> … <c>td.giai8</c>
/// cell (not the label cells <c>giaidbl</c>, <c>giai1l</c>…), a number a <c>&lt;div&gt;</c> of it. Pure.
/// </summary>
internal static partial class MinhNgocSheetReader
{
    /// <summary>The name a North sheet is published under: the page names no station there.</summary>
    public const string NorthStation = "Miền Bắc";

    public static SourceReading Read(Region region, string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        var days = DayCell().Matches(html).Select(match => (match.Index, Date: match.Groups[1].Value)).ToList();
        if (days.Count == 0)
        {
            throw new FormatException("The Minh Ngọc page has no day: its shape changed.");
        }

        var layout = SheetLayout.Of(region);
        var sheets = new List<PublishedSheet>();
        var problems = new List<string>();
        for (var k = 0; k < days.Count; k++)
        {
            var day = DateOnly.ParseExact(days[k].Date, "dd/MM/yyyy", CultureInfo.InvariantCulture);
            var block = html[days[k].Index..(k + 1 < days.Count ? days[k + 1].Index : html.Length)];
            if (region == Region.North)
            {
                Station(NorthStation, TableOf(block, 0));
                continue;
            }

            var stations = StationCell().Matches(block).ToList();
            if (stations.Count == 0)
            {
                problems.Add($"{day:yyyy-MM-dd}: a day with no station");
            }

            foreach (var station in stations)
            {
                var name = WebUtility.HtmlDecode(Tag().Replace(station.Groups[1].Value, "")).Trim();
                Station(name, TableOf(block, station.Index));
            }

            void Station(string name, string table)
            {
                var prizes = new Dictionary<Prize, IReadOnlyList<string>>();
                var broken = false;
                foreach (Match cell in PrizeCell().Matches(table))
                {
                    var numbers = Number().Matches(cell.Groups[2].Value).Select(number => Tag().Replace(number.Groups[1].Value, "").Trim()).ToList();
                    // Anything in the cell but its numbers' divs — a placeholder, a picture while it is drawn — is not a whole prize.
                    var rest = Tag().Replace(Number().Replace(cell.Groups[2].Value, ""), "").Trim();
                    broken |= rest.Length > 0 | !prizes.TryAdd(PrizeOf(cell.Groups[1].Value), numbers);
                }

                if (broken)
                {
                    problems.Add($"{day:yyyy-MM-dd} {name}: a prize read twice or a cell that is not numbers only");
                }
                else if (SheetReading.SheetOf(layout, prizes, out var problem) is { } sheet)
                {
                    sheets.Add(new PublishedSheet(day, name, sheet));
                }
                else
                {
                    problems.Add($"{day:yyyy-MM-dd} {name}: {problem}");
                }
            }
        }

        return new SourceReading(sheets, problems);
    }

    // From `from` in the block to the end of the table it is in: a station's cells, never the next one's.
    private static string TableOf(string block, int from)
    {
        var end = block.IndexOf("</table>", from, StringComparison.OrdinalIgnoreCase);
        return end < 0 ? block[from..] : block[from..end];
    }

    private static Prize PrizeOf(string cell) => cell switch
    {
        "giaidb" => Prize.Special,
        "giai1" => Prize.First,
        "giai2" => Prize.Second,
        "giai3" => Prize.Third,
        "giai4" => Prize.Fourth,
        "giai5" => Prize.Fifth,
        "giai6" => Prize.Sixth,
        "giai7" => Prize.Seventh,
        "giai8" => Prize.Eighth,
        _ => throw new FormatException($"'{cell}' is no prize."),
    };

    [GeneratedRegex(@"<td class=""ngay""[^>]*>(?:(?!</td>).){0,600}?(\d{2}/\d{2}/\d{4})", RegexOptions.Singleline)]
    private static partial Regex DayCell();

    [GeneratedRegex(@"<td class=""tinh""[^>]*>(.*?)</td>", RegexOptions.Singleline)]
    private static partial Regex StationCell();

    [GeneratedRegex(@"<td class=""(giaidb|giai[1-8])""[^>]*>(.*?)</td>", RegexOptions.Singleline)]
    private static partial Regex PrizeCell();

    [GeneratedRegex(@"<div[^>]*>(.*?)</div>", RegexOptions.Singleline)]
    private static partial Regex Number();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex Tag();
}

/// <summary>A sheet put together from a source's prizes, checked against its layout as the sheet's own constructor checks it.</summary>
internal static class SheetReading
{
    /// <summary>
    /// The sheet of <paramref name="prizes"/> — every prize of <paramref name="layout"/>, no other, each with its count of numbers
    /// of its digits — or null and what is wrong (CLAUDE.md rule 20: a sheet that does not read is no sheet, never a default).
    /// </summary>
    public static PrizeSheet? SheetOf(SheetLayout layout, IReadOnlyDictionary<Prize, IReadOnlyList<string>> prizes, out string? problem)
    {
        var numbers = new List<string>(layout.Positions);
        foreach (var tier in layout.Tiers)
        {
            if (!prizes.TryGetValue(tier.Prize, out var those))
            {
                problem = $"no {tier.Prize} prize";
                return null;
            }

            if (those.Count != tier.Count || those.Any(number => number.Length != tier.Digits || !number.All(char.IsAsciiDigit)))
            {
                problem = $"the {tier.Prize} prize reads '{string.Join(' ', those)}', not {tier.Count} number(s) of {tier.Digits} digits";
                return null;
            }

            numbers.AddRange(those);
        }

        foreach (var prize in prizes.Keys)
        {
            if (layout.TierOf(prize) is null)
            {
                problem = $"a {prize} prize, which a {layout.Name} sheet has not";
                return null;
            }
        }

        problem = null;
        return new PrizeSheet(layout, numbers);
    }
}
