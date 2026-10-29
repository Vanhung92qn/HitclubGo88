using System.IO.Compression;
using System.Text;
using Games.LoDe;
using Platform.GameHost.Games.LoDe.Classic;
using Platform.Ledger.Tests.LoDe;

namespace Platform.GameHost.Tests.LoDe.Classic;

/// <summary>
/// The two readers of the state lottery's results (docs/THIET-KE-LO-DE.md §5.2, §13 step 5) on the pages the two sources
/// served on 29 October 2026 at 12:51 (Pages/2026-10-29-*.gz, their sha256 beside them): every station of every day read
/// whole, the two sources agreeing number for number wherever both show a station, the 28 October sheets as published —
/// the feed's glued "7: 0438: 59" among them —, and a page with a number missing or its shape lost giving no sheet.
/// </summary>
public sealed class LoDeSheetReaderTests
{
    // The names the sources write differently, as the one the feed writes.
    private static readonly Dictionary<string, string> MinhNgocToXskt = new(StringComparer.Ordinal)
    {
        ["TP. HCM"] = "Hồ Chí Minh",
        ["Đà Lạt"] = "Lâm Đồng",
        ["Huế"] = "Thừa Thiên Huế",
    };

    public static TheoryData<Region, string, string, int, int> Regions => new()
    {
        // Region, the feed, the page, the stations the feed shows (5 days; 9 in the North), those the page shows (7 days).
        { Region.South, "xskt-mien-nam-xsmn.rss", "minhngoc-mien-nam.html", 16, 22 },
        { Region.Central, "xskt-mien-trung-xsmt.rss", "minhngoc-mien-trung.html", 12, 17 },
        { Region.North, "xskt-mien-bac-xsmb.rss", "minhngoc-mien-bac.html", 9, 7 },
    };

    [Theory]
    [MemberData(nameof(Regions))]
    public void Each_source_reads_every_station_of_its_days_whole_and_both_agree_number_for_number(Region region, string feed, string page, int feedStations, int pageStations)
    {
        var fromFeed = XsktSheetReader.Read(region, Saved(feed));
        var fromPage = MinhNgocSheetReader.Read(region, Saved(page));

        Assert.Empty(fromFeed.Problems);
        Assert.Empty(fromPage.Problems);
        Assert.Equal(feedStations, fromFeed.Sheets.Count);
        Assert.Equal(pageStations, fromPage.Sheets.Count);

        var feedSheets = fromFeed.Sheets.ToDictionary(sheet => (sheet.Day, sheet.Station));
        var compared = 0;
        foreach (var sheet in fromPage.Sheets)
        {
            var name = MinhNgocToXskt.GetValueOrDefault(sheet.Station, sheet.Station);
            if (feedSheets.TryGetValue((sheet.Day, name), out var same))
            {
                Assert.Equal(same.Sheet, sheet.Sheet);
                compared++;
            }
        }

        // Every station of the days both show: the feed's five (the North's seven of its nine) are all on the page.
        Assert.Equal(region == Region.North ? 7 : feedStations, compared);
    }

    [Fact]
    public void The_28_october_sheets_read_as_published_the_feeds_glued_seventh_and_eighth_among_them()
    {
        var day = new DateOnly(2026, 10, 28);
        var north = XsktSheetReader.Read(Region.North, Saved("xskt-mien-bac-xsmb.rss")).Sheets.Single(sheet => sheet.Day == day);
        Assert.Equal(LoDeWorld.North28Oct2026, north.Sheet);
        Assert.Equal(XsktSheetReader.NorthStation, north.Station);

        // "7: 0438: 59" in the feed: the seventh 043, the eighth 59 — Minh Ngọc's two cells say the same.
        var canTho = XsktSheetReader.Read(Region.South, Saved("xskt-mien-nam-xsmn.rss")).Sheets.Single(sheet => sheet.Day == day && sheet.Station == "Cần Thơ");
        Assert.Equal(
            ["155455", "71298", "81976", "02541", "36560", "63510", "35884", "14690", "59504", "54504", "43938", "42228", "2295", "7001", "1504", "3205", "043", "59"],
            canTho.Sheet.Numbers);
        Assert.Equal(canTho.Sheet, MinhNgocSheetReader.Read(Region.South, Saved("minhngoc-mien-nam.html")).Sheets.Single(sheet => sheet.Day == day && sheet.Station == "Cần Thơ").Sheet);
    }

    [Fact]
    public void A_station_with_a_number_missing_or_a_digit_off_gives_no_sheet_and_says_so()
    {
        // Minh Ngọc: Cần Thơ's fourth prize loses its last number (the page shows one fewer div).
        var page = Saved("minhngoc-mien-nam.html");
        var cut = page.Replace("<div>43938</div><div>42228</div>", "<div>43938</div>", StringComparison.Ordinal);
        Assert.NotEqual(page, cut);
        var reading = MinhNgocSheetReader.Read(Region.South, cut);
        Assert.DoesNotContain(reading.Sheets, sheet => sheet.Day == new DateOnly(2026, 10, 28) && sheet.Station == "Cần Thơ");
        Assert.Contains(reading.Problems, problem => problem.Contains("Cần Thơ", StringComparison.Ordinal) && problem.Contains("Fourth", StringComparison.Ordinal));
        Assert.Equal(21, reading.Sheets.Count);

        // A drawing station's placeholder: a cell that is not numbers only.
        var drawing = MinhNgocSheetReader.Read(Region.South, page.Replace("<div>155455</div>", "<div><img src=\"loading.gif\"/></div>", StringComparison.Ordinal));
        Assert.DoesNotContain(drawing.Sheets, sheet => sheet.Day == new DateOnly(2026, 10, 28) && sheet.Station == "Cần Thơ");

        // xskt: a special of five digits where the South's has six.
        var feed = Saved("xskt-mien-nam-xsmn.rss");
        var shortened = feed.Replace("ĐB: 155455", "ĐB: 15545", StringComparison.Ordinal);
        Assert.NotEqual(feed, shortened);
        var fromFeed = XsktSheetReader.Read(Region.South, shortened);
        Assert.DoesNotContain(fromFeed.Sheets, sheet => sheet.Station == "Cần Thơ" && sheet.Day == new DateOnly(2026, 10, 28));
        Assert.Contains(fromFeed.Problems, problem => problem.Contains("Special", StringComparison.Ordinal));
        Assert.Equal(15, fromFeed.Sheets.Count);
    }

    [Fact]
    public void A_page_that_lost_its_shape_throws_rather_than_reads_as_nothing_drawn()
    {
        Assert.Throws<FormatException>(() => MinhNgocSheetReader.Read(Region.South, "<html><body>Bảo trì</body></html>"));
        Assert.Throws<FormatException>(() => XsktSheetReader.Read(Region.North, "<rss><channel><title>x</title></channel></rss>"));
        Assert.ThrowsAny<System.Xml.XmlException>(() => XsktSheetReader.Read(Region.North, "<html>502 Bad Gateway"));
    }

    /// <summary>A page as the source served it on 29 October 2026 (Pages/2026-10-29-*.gz).</summary>
    internal static string Saved(string name)
    {
        using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "LoDe", "Classic", "Pages", "2026-10-29-" + name + ".gz"));
        using var unzipped = new GZipStream(file, CompressionMode.Decompress);
        using var reader = new StreamReader(unzipped, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
