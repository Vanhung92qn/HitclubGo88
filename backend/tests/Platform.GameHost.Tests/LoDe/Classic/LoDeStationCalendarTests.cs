using Games.LoDe;
using Platform.GameHost.Games.LoDe.Classic;
using Platform.Infrastructure.Games.LoDe;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests.LoDe.Classic;

/// <summary>
/// The stations' calendar (V132, game.lode_station) against the pages the two sources served on 29 October 2026
/// (<see cref="LoDeSheetReaderTests"/>): on every day a page shows, the stations it shows are exactly those the calendar has
/// drawing that day, each under the name that source gives it — Minh Ngọc's seven days of every region, the feeds' five (nine
/// in the North). A station the calendar puts on the wrong day, or names otherwise than a source, is a draw opened that never
/// gets a sheet.
/// </summary>
public sealed class LoDeStationCalendarTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_day_the_two_sources_show_has_exactly_the_stations_the_calendar_draws_on_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var stations = await new LoDeClassicStore(db.App).ReadStationsAsync(Ct);
        var days = 0;
        var seen = new HashSet<(string Station, DateOnly Day)>();
        foreach (var (region, feed, page) in new[]
                 {
                     (Region.South, "xskt-mien-nam-xsmn.rss", "minhngoc-mien-nam.html"),
                     (Region.Central, "xskt-mien-trung-xsmt.rss", "minhngoc-mien-trung.html"),
                     (Region.North, "xskt-mien-bac-xsmb.rss", "minhngoc-mien-bac.html"),
                 })
        {
            var readings = new (SourceReading Reading, LoDeResultSource Source)[]
            {
                (XsktSheetReader.Read(region, LoDeSheetReaderTests.Saved(feed)), LoDeResultSource.Xskt),
                (MinhNgocSheetReader.Read(region, LoDeSheetReaderTests.Saved(page)), LoDeResultSource.MinhNgoc),
            };
            foreach (var (reading, source) in readings)
            {
                foreach (var day in reading.Sheets.Select(sheet => sheet.Day).Distinct())
                {
                    var drawing = stations.Where(station => station.Region == region && station.DrawsOn(day)).ToList();
                    Assert.Equal(
                        drawing.Select(station => SheetAgreement.Normalized(SheetAgreement.NameOf(station, source))).Order(StringComparer.Ordinal),
                        reading.Sheets.Where(sheet => sheet.Day == day).Select(sheet => SheetAgreement.Normalized(sheet.Station)).Order(StringComparer.Ordinal));
                    seen.UnionWith(drawing.Select(station => (station.Code, day)));
                    days++;
                }
            }
        }

        // Seven days of each region on Minh Ngọc's pages, five of the feeds' (nine in the North): every station drawn at least once.
        Assert.Equal(7 * 3 + 5 + 5 + 9, days);
        Assert.Contains(("cantho", new DateOnly(2026, 10, 28)), seen);
        Assert.Equal(stations.Select(station => station.Code).Order(StringComparer.Ordinal), seen.Select(pair => pair.Station).Distinct().Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Every_station_of_the_calendar_has_one_code_on_each_live_feed_and_no_feed_code_is_another_s()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var stations = await new LoDeClassicStore(db.App).ReadStationsAsync(Ct);
        var codes = stations.Where(station => station.Region != Region.North).Select(station => station.Code).Order(StringComparer.Ordinal).ToList();

        Assert.Equal(35, codes.Count);
        Assert.Equal(codes, LiveStations.Xskt.Values.Order(StringComparer.Ordinal));
        Assert.Equal(codes, LiveStations.MinhNgoc.Values.Order(StringComparer.Ordinal));
        Assert.Contains(stations, station => station.Code == LiveStations.North && station.Region == Region.North);
    }
}
