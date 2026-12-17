using System.Globalization;
using Microsoft.Extensions.Configuration;
using Platform.Core.Time;
using Platform.GameHost.Games.LoDe;
using Platform.GameHost.Games.LoDe.Classic;
using Platform.GameHost.Games.LoDe.Md5;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests.LoDe;

/// <summary>
/// The family's racers of a Lô Đề day (owner 2026-10-29: "Xếp hạng ảo", docs/THIET-KE-LO-DE.md §18), on game 302: the names the
/// bot layer gives the game's top a day, twenty at most, the leader ending the day at 300 million to a billion — a pure
/// function of the day, the same on every host.
/// </summary>
public sealed class LoDeVirtualTopTests
{
    private const short Game = LoDeClassicOptions.GameId;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    // A crowd of 3,000 names, about twenty of them 302's racers a day — as production's 15,000 race twenty.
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
    public void The_leader_ends_the_day_between_300_million_and_a_billion_and_heads_the_others()
    {
        for (var day = FirstDay; day < FirstDay.AddDays(100); day = day.AddDays(1))
        {
            var racers = RacersOn(day);

            Assert.InRange(racers[0].Total, LoDeVirtualTop.LeastLeaderTotal, LoDeVirtualTop.MostLeaderTotal);
            Assert.All(racers.Skip(1), racer => Assert.True(racer.Total < racers[0].Total, $"{racer.Total} beside the leader's {racers[0].Total}"));
        }
    }

    [Fact]
    public void The_same_names_race_apart_in_another_games_top()
    {
        IReadOnlyList<LoDeCrowdName> names = [.. Crowd.Take(40)];
        var here = LoDeVirtualTop.RacersOf(Game, FirstDay, names, LoDeVirtualTop.Racers);
        var there = LoDeVirtualTop.RacersOf(LoDeMd5Options.GameId, FirstDay, names, LoDeVirtualTop.Racers);

        Assert.Equal(LoDeVirtualTop.Racers, here.Count);
        Assert.NotEqual(here.Select(racer => (racer.PlayerId, racer.Total)), there.Select(racer => (racer.PlayerId, racer.Total)));
    }

    private static IReadOnlyList<LoDeRacer> RacersOn(DateOnly day) =>
        LoDeVirtualTop.RacersOf(Game, day, LoDeVirtualTop.NamesOf(Game, day, Crowd, Uses, Calendar), Uses.Of(Game)!.Racers);
}
