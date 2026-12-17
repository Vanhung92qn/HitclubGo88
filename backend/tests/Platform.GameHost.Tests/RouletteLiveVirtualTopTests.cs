using Microsoft.Extensions.Configuration;
using Platform.Core.Time;
using Platform.GameHost.Games.Roulette.Live;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live.C5;
using Platform.Infrastructure.Games.Roulette.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Roulette C5's virtual top in its ranking (<see cref="RouletteLiveVirtualTop"/>; the owner's rule for the live pages, 200–800 million): the day's leader
/// ends it in the band, the same day gives the same racers on every host, a racer's amount only grows as the day's audience goes by — fastest in the
/// evening — in whole thousands; on only with its switch and the table. Pure.
/// </summary>
public sealed class RouletteLiveVirtualTopTests
{
    private static readonly BusinessCalendar Vietnam = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static readonly IReadOnlyList<RouletteLiveGuest> Drawn =
        [.. Enumerable.Range(1, RouletteLiveVirtualTop.Racers).Select(i => new RouletteLiveGuest(9_000 + i, "đua " + i))];

    [Fact]
    public void The_days_leader_ends_it_in_the_owners_band_and_the_same_day_gives_the_same_racers()
    {
        var day = new DateOnly(2026, 11, 13);
        for (var offset = 0; offset < 30; offset++)
        {
            var racers = RouletteLiveVirtualTop.RacersOf(day.AddDays(offset), Drawn, RouletteLiveVirtualTop.Racers);
            Assert.InRange(racers.Count, 1, RouletteLiveVirtualTop.Racers);
            Assert.InRange(racers.Max(racer => racer.Total), RouletteLiveVirtualTop.LeastLeaderTotal, RouletteLiveVirtualTop.MostLeaderTotal);
        }

        Assert.Equal(RouletteLiveVirtualTop.RacersOf(day, Drawn, RouletteLiveVirtualTop.Racers), RouletteLiveVirtualTop.RacersOf(day, Drawn, RouletteLiveVirtualTop.Racers));
        Assert.Empty(RouletteLiveVirtualTop.RacersOf(day, [], RouletteLiveVirtualTop.Racers));
    }

    [Fact]
    public void A_racers_amount_only_grows_through_the_day_in_whole_thousands()
    {
        var day = new DateOnly(2026, 11, 13);
        var racers = RouletteLiveVirtualTop.RacersOf(day, Drawn, RouletteLiveVirtualTop.Racers);
        Assert.Empty(RouletteLiveVirtualTop.Standings(day, racers, 0, 0));

        IReadOnlyList<LiveWinner>? before = null;
        foreach (var share in new[] { 0.1, 0.3, 0.6, 1.0 })
        {
            // The same minute: the same wobble, so only the share moves the amounts.
            var standings = RouletteLiveVirtualTop.Standings(day, racers, share, 600);
            Assert.All(standings, winner => Assert.Equal(0, winner.Amount % 1_000));
            Assert.Equal(standings.OrderByDescending(winner => winner.Amount).ThenBy(winner => winner.PlayerId), standings);
            if (before is not null)
            {
                Assert.All(before, earlier => Assert.True(standings.Single(winner => winner.PlayerId == earlier.PlayerId).Amount >= earlier.Amount));
            }

            before = standings;
        }

        Assert.InRange(before!.Max(winner => winner.Amount), RouletteLiveVirtualTop.LeastLeaderTotal * 0.97, RouletteLiveVirtualTop.MostLeaderTotal * 1.03);
    }

    [Fact]
    public void The_days_share_runs_from_nothing_to_all_fastest_in_the_evening()
    {
        var day = new DateOnly(2026, 11, 13);
        var start = Vietnam.StartOf(day);
        var end = Vietnam.StartOf(day.AddDays(1));
        double ShareAt(DateTimeOffset at) => RouletteLiveVirtualTop.DayShare(start, end, at, Vietnam.TimeZone);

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
    public void The_cores_ranking_gets_the_days_racers_by_name_and_amount_and_none_while_off()
    {
        var uses = CrowdUses.From(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [CrowdUses.ReserveKey] = "400",
                [$"{CrowdUses.UsesKey}:435:Racers:Size"] = "20",
            })
            .Build());
        var names = Enumerable.Range(1, 400).Select(i => new RouletteLiveCrowdName(5_000 + i, "khách " + i, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero))).ToList();
        var day = new DateOnly(2026, 11, 13);
        var evening = Vietnam.StartOf(day).AddHours(22);

        var on = Options(("Enabled", "true"), ("VirtualTopEnabled", "true"));
        var crowd = new RouletteLiveCrowd(on, uses, Vietnam);
        crowd.Know(names);
        IC5VirtualRacers top = new RouletteLiveVirtualTop(on, crowd, Vietnam);
        var racers = top.RacersOf(day, evening);

        Assert.Equal(435, top.GameId);
        Assert.InRange(racers.Count, 1, RouletteLiveVirtualTop.Racers);
        Assert.All(racers, racer => Assert.Contains(racer.DisplayName, names.Select(name => name.DisplayName)));
        Assert.All(racers, racer => Assert.True(racer.Amount > 0 && racer.Amount % 1_000 == 0, $"{racer.DisplayName}: {racer.Amount}"));

        var off = Options(("Enabled", "true"));
        var quiet = new RouletteLiveCrowd(off, uses, Vietnam);
        quiet.Know(names);
        Assert.Empty(new RouletteLiveVirtualTop(off, quiet, Vietnam).RacersOf(day, evening));
    }

    [Fact]
    public void The_top_is_on_only_with_its_switch_and_the_table()
    {
        Assert.False(Options(("Enabled", "false"), ("VirtualTopEnabled", "true")).VirtualTopEnabled);
        Assert.False(Options(("Enabled", "true")).VirtualTopEnabled);
        Assert.True(Options(("Enabled", "true"), ("VirtualTopEnabled", "true")).VirtualTopEnabled);
    }

    private static RouletteLiveBotOptions Options(params (string Key, string Value)[] values) =>
        RouletteLiveBotOptions.From(new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(value => new KeyValuePair<string, string?>(RouletteLiveBotOptions.Section + ":" + value.Key, value.Value)))
            .Build());
}
