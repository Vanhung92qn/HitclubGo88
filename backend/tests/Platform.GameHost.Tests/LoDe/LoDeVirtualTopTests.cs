using System.Globalization;
using Microsoft.Extensions.Configuration;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.LoDe;
using Platform.GameHost.Games.LoDe.SieuToc;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests.LoDe;

/// <summary>
/// Lô Đề Nhanh's virtual top (owner 2026-10-29: "Xếp hạng ảo", docs/THIET-KE-LO-DE.md §18): the names the bot layer gives
/// game 303's top a day, twenty at most, the leader ending the day at 300 million to a billion, along 303's audience curve —
/// a pure function of the day and the time, the same on every host.
/// </summary>
public sealed class LoDeVirtualTopTests
{
    private const short Game = LoDeSieuTocOptions.GameId;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    // A crowd of 3,000 names, about twenty of them 303's racers a day — as production's 15,000 race twenty.
    private static readonly IReadOnlyList<LoDeCrowdName> Crowd =
        [.. Enumerable.Range(0, 3_000).Select(i => new LoDeCrowdName(1_000 + i, "crowd" + i.ToString(CultureInfo.InvariantCulture), DateTimeOffset.UnixEpoch))];

    private static readonly CrowdUses Uses = CrowdUses.From(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = "3000",
            [$"{CrowdUses.UsesKey}:{Game}:Racers:Size"] = "20",
        })
        .Build());

    private static readonly DateOnly FirstDay = new(2026, 10, 29);

    [Fact]
    public void A_days_racers_are_its_names_twenty_at_most_drawn_the_same_every_time_and_anew_the_next_day()
    {
        var names = LoDeVirtualTop.NamesOf(Game, FirstDay, Crowd, Uses, Calendar);
        var racers = RacersOn(FirstDay);

        Assert.InRange(names.Count, 10, 35);
        Assert.Equal(Math.Min(LoDeVirtualTop.Racers, names.Count), racers.Select(racer => racer.PlayerId).Distinct().Count());
        Assert.All(racers, racer => Assert.Contains(names, name => name.PlayerId == racer.PlayerId && name.DisplayName == racer.DisplayName));
        Assert.Equal(racers, RacersOn(FirstDay));
        Assert.NotEqual(racers.Select(racer => racer.PlayerId), RacersOn(FirstDay.AddDays(1)).Select(racer => racer.PlayerId));
        // Without a Racers line for the game, nobody races: the ranking is the real winners' alone.
        Assert.Empty(LoDeVirtualTop.NamesOf(Game, FirstDay, Crowd, CrowdUses.None, Calendar));
    }

    [Fact]
    public void The_leader_ends_the_day_between_300_million_and_a_billion_every_amount_in_whole_thousands_best_first()
    {
        for (var day = FirstDay; day < FirstDay.AddDays(100); day = day.AddDays(1))
        {
            var racers = RacersOn(day);
            var end = LoDeVirtualTop.Standings(Game, day, racers, 1, 1_439);

            Assert.Equal(racers.Count, end.Count);
            Assert.InRange(end[0].Net, 290_000_000, 1_030_000_000);
            Assert.All(end, winner => Assert.Equal(0, winner.Net % LoDeVirtualTop.Unit));
            Assert.Equal(end.OrderByDescending(winner => winner.Net).ThenBy(winner => winner.PlayerId), end);
        }
    }

    [Fact]
    public void The_day_goes_by_along_303s_audience_from_nothing_at_its_start_to_all_of_it_at_its_end()
    {
        var start = Calendar.StartOf(FirstDay);
        var end = Calendar.StartOf(FirstDay.AddDays(1));
        double Share(DateTimeOffset now) => LoDeVirtualTop.DayShare(Game, start, end, now, Calendar.TimeZone);

        Assert.True(BotAudience.HasAudience(Game));
        Assert.Equal(0, Share(start));
        Assert.Equal(1, Share(end));
        var noon = Share(start.AddHours(12));
        var evening = Share(start.AddHours(22));
        Assert.InRange(noon, 0.2, 0.6);
        Assert.True(evening > noon && evening < 1, $"{evening} at 22h, {noon} at noon");
        // Without an audience curve a top never moves: 303's curve is what gives its ranking a day.
        Assert.Equal(0, LoDeVirtualTop.DayShare(1_234, start, end, start.AddHours(12), Calendar.TimeZone));
    }

    [Fact]
    public void The_same_names_race_apart_in_another_games_top()
    {
        IReadOnlyList<LoDeCrowdName> names = [.. Crowd.Take(40)];
        var here = LoDeVirtualTop.RacersOf(Game, FirstDay, names, LoDeVirtualTop.Racers);
        var there = LoDeVirtualTop.RacersOf(302, FirstDay, names, LoDeVirtualTop.Racers);

        Assert.Equal(LoDeVirtualTop.Racers, here.Count);
        Assert.NotEqual(here.Select(racer => (racer.PlayerId, racer.Total)), there.Select(racer => (racer.PlayerId, racer.Total)));
    }

    private static IReadOnlyList<LoDeRacer> RacersOn(DateOnly day) =>
        LoDeVirtualTop.RacersOf(Game, day, LoDeVirtualTop.NamesOf(Game, day, Crowd, Uses, Calendar), Uses.Of(Game)!.Racers);
}
