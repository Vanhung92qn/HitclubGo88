using Microsoft.Extensions.Configuration;
using Platform.Core.Time;
using Platform.GameHost.Games.XocDia.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Protocol.XocDia.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// Xóc Đĩa Live's virtual top in its "BET" ranking (<see cref="XocDiaLiveVirtualTop"/>; Tài Xỉu Live's, the owner's 200–800 million): the day's
/// leader ends it in the band, a racer's amount only grows as the day's audience goes by, fastest in the evening; the ranking ranks the real winners
/// among the racers by amount, each with its own, ten rows; on only with its switch and the table. Pure.
/// </summary>
public sealed class XocDiaLiveVirtualTopTests
{
    private static readonly BusinessCalendar Vietnam = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static readonly IReadOnlyList<XocDiaLiveGuest> Drawn =
        [.. Enumerable.Range(1, XocDiaLiveVirtualTop.Racers).Select(i => new XocDiaLiveGuest(7_000 + i, "đua " + i))];

    [Fact]
    public void The_days_leader_ends_it_in_the_owners_band_and_the_same_day_gives_the_same_racers()
    {
        var day = new DateOnly(2026, 11, 13);
        for (var offset = 0; offset < 30; offset++)
        {
            var racers = XocDiaLiveVirtualTop.RacersOf(day.AddDays(offset), Drawn, XocDiaLiveVirtualTop.Racers);
            Assert.InRange(racers.Count, 1, XocDiaLiveVirtualTop.Racers);
            Assert.InRange(racers.Max(racer => racer.Total), XocDiaLiveVirtualTop.LeastLeaderTotal, XocDiaLiveVirtualTop.MostLeaderTotal);
        }

        Assert.Equal(XocDiaLiveVirtualTop.RacersOf(day, Drawn, XocDiaLiveVirtualTop.Racers), XocDiaLiveVirtualTop.RacersOf(day, Drawn, XocDiaLiveVirtualTop.Racers));
    }

    [Fact]
    public void A_racers_amount_only_grows_through_the_day_in_whole_thousands()
    {
        var day = new DateOnly(2026, 11, 13);
        var racers = XocDiaLiveVirtualTop.RacersOf(day, Drawn, XocDiaLiveVirtualTop.Racers);
        Assert.Empty(XocDiaLiveVirtualTop.Standings(day, racers, 0, 0));

        IReadOnlyList<LiveWinner>? before = null;
        foreach (var share in new[] { 0.1, 0.3, 0.6, 1.0 })
        {
            // The same minute: the same wobble, so only the share moves the amounts.
            var standings = XocDiaLiveVirtualTop.Standings(day, racers, share, 600);
            Assert.All(standings, winner => Assert.Equal(0, winner.Amount % 1_000));
            Assert.Equal(standings.OrderByDescending(winner => winner.Amount).ThenBy(winner => winner.PlayerId), standings);
            if (before is not null)
            {
                Assert.All(before, earlier => Assert.True(standings.Single(winner => winner.PlayerId == earlier.PlayerId).Amount >= earlier.Amount));
            }

            before = standings;
        }

        Assert.InRange(before!.Max(winner => winner.Amount), XocDiaLiveVirtualTop.LeastLeaderTotal * 0.97, XocDiaLiveVirtualTop.MostLeaderTotal * 1.03);
    }

    [Fact]
    public void The_days_share_runs_from_nothing_to_all_fastest_in_the_evening()
    {
        var day = new DateOnly(2026, 11, 13);
        var start = Vietnam.StartOf(day);
        var end = Vietnam.StartOf(day.AddDays(1));
        double ShareAt(DateTimeOffset at) => XocDiaLiveVirtualTop.DayShare(start, end, at, Vietnam.TimeZone);

        Assert.Equal(0, ShareAt(start));
        Assert.Equal(1, ShareAt(end));
        var last = 0.0;
        for (var at = start; at <= end; at += TimeSpan.FromMinutes(30))
        {
            var share = ShareAt(at);
            Assert.True(share >= last, $"{at}: {share} < {last}");
            last = share;
        }

        // 21:00–22:00 in Vietnam against 04:00–05:00: the evening's hour weighs more.
        Assert.True(ShareAt(start.AddHours(22)) - ShareAt(start.AddHours(21)) > ShareAt(start.AddHours(5)) - ShareAt(start.AddHours(4)));
    }

    [Fact]
    public void The_ranking_ranks_the_real_winners_among_the_racers_by_amount_each_with_its_own()
    {
        LiveWinner[] real = [new(11, "An", 95_000_000), new(12, "Bình", 1_000)];
        var racers = Enumerable.Range(1, 15).Select(i => new LiveWinner(7_000 + i, "đua " + i, i * 10_000_000L)).ToList();
        var rows = XocDiaLiveTopCommand.RanksOf(real, racers);

        Assert.Equal(10, rows.Count);
        Assert.Equal(Enumerable.Range(1, 10), rows.Select(row => row.Rank));
        Assert.Equal(rows.OrderByDescending(row => row.Amount), rows);
        Assert.Equal(new XocDiaLiveTopRow(7, "An", 95_000_000), rows.Single(row => row.DisplayName == "An")); // between 100 and 90 million
        Assert.DoesNotContain(rows, row => row.DisplayName == "Bình"); // below the tenth racer

        // A tie: the lower player id first.
        var tied = XocDiaLiveTopCommand.RanksOf([new(20, "Sau", 5_000)], [new(10, "Trước", 5_000)]);
        Assert.Equal(["Trước", "Sau"], tied.Select(row => row.DisplayName));

        // No racer: the real winners alone.
        Assert.Equal([new XocDiaLiveTopRow(1, "An", 95_000_000), new XocDiaLiveTopRow(2, "Bình", 1_000)], XocDiaLiveTopCommand.RanksOf(real, []));
    }

    [Fact]
    public void The_top_is_on_only_with_its_switch_and_the_table()
    {
        Assert.False(Options(("Enabled", "false"), ("VirtualTopEnabled", "true")).VirtualTopEnabled);
        Assert.False(Options(("Enabled", "true")).VirtualTopEnabled);
        Assert.True(Options(("Enabled", "true"), ("VirtualTopEnabled", "true")).VirtualTopEnabled);
    }

    private static XocDiaLiveBotOptions Options(params (string Key, string Value)[] values) =>
        XocDiaLiveBotOptions.From(new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(value => new KeyValuePair<string, string?>(XocDiaLiveBotOptions.Section + ":" + value.Key, value.Value)))
            .Build());
}
