using Games.LoDe;
using Platform.GameHost.Games.LoDe;
using Platform.GameHost.Games.LoDe.Classic;
using Platform.Infrastructure.Games.LoDe;

namespace Platform.GameHost.Tests.LoDe.Classic;

/// <summary>
/// Lô Đề's virtual winners (LoDeClassicVirtualTop; docs/THIET-KE-LO-DE.md §19), pure: each of a day's racers won its whole total
/// on one station drawing that day, and shows once that station's sheet is kept.
/// </summary>
public sealed class LoDeClassicVirtualTopTests
{
    // Wednesday 28 October 2026, as V132's calendar has it: the North, Đà Nẵng and Khánh Hòa, Đồng Nai, Cần Thơ and Sóc Trăng.
    private static readonly DateOnly Wednesday = new(2026, 10, 28);

    private static readonly string[] Drawing = ["mienbac", "danang", "khanhhoa", "dongnai", "cantho", "soctrang"];

    private static readonly LoDeStation[] Stations =
    [
        Station("mienbac", "Miền Bắc", Region.North, 1, 2, 3, 4, 5, 6, 7),
        Station("danang", "Đà Nẵng", Region.Central, 3, 6),
        Station("khanhhoa", "Khánh Hòa", Region.Central, 3, 7),
        Station("dongnai", "Đồng Nai", Region.South, 3),
        Station("cantho", "Cần Thơ", Region.South, 3),
        Station("soctrang", "Sóc Trăng", Region.South, 3),
        Station("tayninh", "Tây Ninh", Region.South, 4),
    ];

    private static readonly IReadOnlyList<LoDeRacer> Racers = LoDeVirtualTop.RacersOf(
        LoDeClassicOptions.GameId,
        Wednesday,
        [.. Enumerable.Range(1, 40).Select(i => new LoDeCrowdName(1_000 + i, $"ten{i:D2}", DateTimeOffset.UnixEpoch))],
        LoDeVirtualTop.Racers);

    [Fact]
    public void Each_racer_wins_its_whole_total_on_one_station_drawing_that_day_whatever_order_the_stations_come_in()
    {
        var all = LoDeClassicVirtualTop.Standings(Wednesday, Racers, Stations, kept: null);

        Assert.Equal(LoDeVirtualTop.Racers, all.Count);
        Assert.All(all, winner =>
        {
            Assert.Contains(winner.Station, Drawing);
            var total = Racers.Single(racer => racer.PlayerId == winner.PlayerId).Total;
            Assert.Equal(0, winner.Net % LoDeVirtualTop.Unit);
            Assert.InRange(total - winner.Net, 0, LoDeVirtualTop.Unit - 1);
        });
        Assert.Equal(all.Select(winner => winner.Net).OrderByDescending(net => net), all.Select(winner => winner.Net));
        Assert.True(all.Select(winner => winner.Station).Distinct().Count() >= 3, "the racers fall on several stations");
        Assert.Equal(all, LoDeClassicVirtualTop.Standings(Wednesday, Racers, [.. Stations.Reverse()], kept: null));
    }

    [Fact]
    public void Of_today_only_the_racers_of_the_stations_whose_sheet_is_kept_show()
    {
        var all = LoDeClassicVirtualTop.Standings(Wednesday, Racers, Stations, kept: null);
        var south = LoDeClassicVirtualTop.Standings(Wednesday, Racers, Stations, new HashSet<string>(StringComparer.Ordinal) { "dongnai", "cantho", "soctrang" });

        Assert.NotEmpty(south);
        Assert.Equal(all.Where(winner => winner.Station is "dongnai" or "cantho" or "soctrang"), south);
        Assert.Empty(LoDeClassicVirtualTop.Standings(Wednesday, Racers, Stations, new HashSet<string>(StringComparer.Ordinal)));
    }

    private static LoDeStation Station(string code, string name, Region region, params int[] weekdays) =>
        new(code, name, region, weekdays.ToHashSet(), 0, name, name);
}
