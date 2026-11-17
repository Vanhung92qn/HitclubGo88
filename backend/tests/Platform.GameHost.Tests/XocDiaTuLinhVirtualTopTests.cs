using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.XocDia.TuLinh;
using Platform.Infrastructure.Games.XocDia;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// The rooms' virtual top (<see cref="XocDiaTuLinhVirtualTop"/>; owner, 2026-10-16: "chưa có top ảo"): the crowd's names game 14
/// races for the day, each in one room, twenty a room at most; a room's leader ends the day in the room's band and its tenth at
/// about a fifth of it; what a racer has staked only grows as the day goes; and the ranking ranks the real stakers among them
/// by amount, each with its own — on only with its switch and racers set aside.
/// </summary>
public sealed class XocDiaTuLinhVirtualTopTests
{
    private static readonly IReadOnlyList<XocDiaCrowdName> Crowd =
        [.. XocDiaTuLinhGuestsTests.Identities(3_000).Select(name => new XocDiaCrowdName(name.Id, name.CreatedAt, $"name{name.Id}"))];

    private static readonly CrowdUses Uses = XocDiaTuLinhGuestsTests.UsesOf(3_000);

    [Fact]
    public void Each_rooms_racers_are_game_14s_racers_of_the_day_each_in_one_room()
    {
        var calendar = XocDiaTuLinhGuestsTests.Calendar;
        var day = calendar.BusinessDayOf(XocDiaTuLinhGuestsTests.Peak);
        var rooms = XocDiaTuLinhVirtualTop.RacersOf(day, Crowd, Uses, calendar);
        List<long> all = [.. rooms.Values.SelectMany(racers => racers.Select(racer => racer.PlayerId))];

        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.All(rooms.Values, racers => Assert.InRange(racers.Count, 10, XocDiaTuLinhVirtualTop.RacersPerRoom));
        Assert.All(all, id => Assert.True(CrowdNames.Shows(id, 14, CrowdUseKind.Racers, calendar.StartOf(day), Uses, calendar)));
        // A racer of the day is in no seat and among no guests that day: no seat shows one with less than it is said to stake.
        foreach (var at in Enumerable.Range(0, 24).Select(hour => calendar.StartOf(day).AddHours(hour).AddMinutes(17)))
        {
            Assert.All(all, id => Assert.Null(CrowdNames.HeldBy(id, at, Uses, calendar)));
        }

        // The same day, the same racers: every host and colour shows the same.
        Assert.Equal(all, XocDiaTuLinhVirtualTop.RacersOf(day, Crowd, Uses, calendar).Values.SelectMany(racers => racers.Select(racer => racer.PlayerId)));
    }

    /// <summary>
    /// A room's leader ends the day in its band — Hoàng Kim Long's 3–8 billion, a small room's 200–500 million — and its tenth at
    /// about a fifth of it (k^-0.7), day after day: each racer's place is drawn from its own hash (CrowdRace), so the tenth's
    /// strays further on a day, a fifth as the days go.
    /// </summary>
    [Fact]
    public void A_rooms_leader_ends_the_day_in_its_band_and_its_tenth_at_about_a_fifth()
    {
        var calendar = XocDiaTuLinhGuestsTests.Calendar;
        var fifth = Math.Pow(10, -XocDiaTuLinhVirtualTop.Decay);
        var tenths = new List<double>();
        for (var offset = 0; offset < 30; offset++)
        {
            var day = calendar.BusinessDayOf(XocDiaTuLinhGuestsTests.Peak).AddDays(offset);
            foreach (var (room, racers) in XocDiaTuLinhVirtualTop.RacersOf(day, Crowd, Uses, calendar))
            {
                var (least, most) = XocDiaTuLinhVirtualTop.LeaderTotal(room);
                var ranked = racers.Select(racer => racer.Total).OrderDescending().ToList();
                Assert.InRange(racers[0].Total, least, most);
                Assert.Equal(racers[0].Total, ranked[0]);
                var tenth = (double)ranked[9] / ranked[0];
                Assert.InRange(tenth, fifth * 0.4, fifth * 2);
                tenths.Add(tenth);
            }
        }

        Assert.InRange(tenths.Order().ElementAt(tenths.Count / 2), fifth * 0.85, fifth * 1.15);

        Assert.Equal((3_000_000_000L, 8_000_000_000L), XocDiaTuLinhVirtualTop.LeaderTotal(XocDiaTuLinhRoom.HoangKimLong));
        Assert.Equal((200_000_000L, 500_000_000L), XocDiaTuLinhVirtualTop.LeaderTotal(XocDiaTuLinhRoom.PhongBachHo));
    }

    /// <summary>
    /// What a racer has staked today only grows — a stake is never taken back — from nothing at the day's start to its total at
    /// its end, in whole thousands; racers overtake one another as the day goes.
    /// </summary>
    [Fact]
    public void A_racers_stake_only_grows_through_the_day()
    {
        var calendar = XocDiaTuLinhGuestsTests.Calendar;
        var day = calendar.BusinessDayOf(XocDiaTuLinhGuestsTests.Peak);
        var racers = XocDiaTuLinhVirtualTop.RacersOf(day, Crowd, Uses, calendar)[XocDiaTuLinhRoom.HoangKimLong];
        var start = calendar.StartOf(day);
        var end = calendar.StartOf(day.AddDays(1));

        Assert.Empty(XocDiaTuLinhVirtualTop.Standings(racers, 0));
        var last = new Dictionary<long, long>();
        var orders = new HashSet<string>();
        for (var at = start; at <= end; at += TimeSpan.FromMinutes(7))
        {
            var standings = XocDiaTuLinhVirtualTop.Standings(racers, XocDiaTuLinhVirtualTop.DayShare(start, end, at, calendar.TimeZone));
            Assert.All(standings, racer =>
            {
                Assert.Equal(0, racer.Total % 1_000);
                Assert.True(racer.Total >= last.GetValueOrDefault(racer.PlayerId), $"racer {racer.PlayerId} went down to {racer.Total}");
                last[racer.PlayerId] = racer.Total;
            });
            Assert.Equal(standings.OrderByDescending(racer => racer.Total).ThenBy(racer => racer.PlayerId), standings);
            orders.Add(string.Join(',', standings.Take(5).Select(racer => racer.PlayerId)));
        }

        Assert.Equal(racers.Select(racer => racer.Total / 1_000 * 1_000).Order(), XocDiaTuLinhVirtualTop.Standings(racers, 1).Select(racer => racer.Total).Order());
        Assert.True(orders.Count > 3, "the racers overtake one another as the day goes");
    }

    [Fact]
    public void The_days_share_runs_from_nothing_to_all_fastest_in_the_evening()
    {
        var calendar = XocDiaTuLinhGuestsTests.Calendar;
        var day = calendar.BusinessDayOf(XocDiaTuLinhGuestsTests.Peak);
        var start = calendar.StartOf(day);
        var end = calendar.StartOf(day.AddDays(1));
        double Share(double hours) => XocDiaTuLinhVirtualTop.DayShare(start, end, start.AddHours(hours), calendar.TimeZone);

        Assert.Equal(0, Share(0));
        Assert.Equal(1, Share(24));
        Assert.All(Enumerable.Range(0, 96), quarter => Assert.True(Share((quarter + 1) / 4.0) >= Share(quarter / 4.0)));
        // 20:00–22:00 against 04:00–06:00 local time (the business day starts at midnight in Vietnam).
        Assert.True(Share(22) - Share(20) > 2.5 * (Share(6) - Share(4)), "the evening counts most");
    }

    /// <summary>The ranking: the ten biggest of the real stakers and the racers together, by amount — ties by id — each with its own amount.</summary>
    [Fact]
    public void The_ranking_ranks_the_real_stakers_among_the_racers_by_amount()
    {
        List<XocDiaTopBettor> real = [new(1, "real-small", 5_000), new(2, "real-big", 900_000_000)];
        List<XocDiaTopBettor> racers = [.. Enumerable.Range(0, 12).Select(i => new XocDiaTopBettor(100 + i, $"racer{i}", 1_000_000_000 - (i * 100_000_000L)))];

        var ranks = XocDiaTuLinhRankCommand.RanksOf(real, racers);

        Assert.Equal(XocDiaTuLinhRankCommand.Shown, ranks.Count);
        // 1,000 M, then the real 900 M tied with racer 1's 900 M — the lower id first —, then the racers down.
        Assert.Equal([100L, 2, 101, 102, 103, 104, 105, 106, 107, 108], ranks.Select(rank => rank.PlayerId));
        Assert.Equal(900_000_000, ranks.Single(rank => rank.PlayerId == 2).Total);
        Assert.Equal(real, XocDiaTuLinhRankCommand.RanksOf(real, []).OrderBy(rank => rank.PlayerId));
    }

    /// <summary>On only with its switch and racers set aside for game 14: switched on without them, it shows none.</summary>
    [Fact]
    public void The_top_is_on_only_with_its_switch_and_racers_set_aside()
    {
        var calendar = XocDiaTuLinhGuestsTests.Calendar;
        Assert.True(new XocDiaTuLinhVirtualTop(null!, null!, Uses, calendar, enabled: true).Enabled);
        Assert.False(new XocDiaTuLinhVirtualTop(null!, null!, Uses, calendar, enabled: false).Enabled);
        Assert.False(new XocDiaTuLinhVirtualTop(null!, null!, CrowdUses.None, calendar, enabled: true).Enabled);
    }
}
