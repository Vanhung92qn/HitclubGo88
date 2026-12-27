using Games.Sicbo;
using Microsoft.Extensions.Configuration;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Sicbo;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// The virtual table's top winners (owner, 2026-10-14: "top lấy từ bot như tài xỉu"): the names the bot layer gives Sicbo's
/// top a day, twenty at most, racing for the top, the leader ending the day at 300 million to a billion and the tenth at tens
/// of millions, overtaking one another as the day goes — a pure function of the day and the time.
/// </summary>
public sealed class SicboVirtualTopTests
{
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    // A crowd of 3,000 names, about twenty of them Sicbo's racers a day — as production's 15,000 race twenty.
    private static readonly IReadOnlyList<SicboCrowdName> Crowd =
        [.. Enumerable.Range(0, 3_000).Select(i => new SicboCrowdName(1_000 + i, "crowd" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), DateTimeOffset.UnixEpoch))];

    private static readonly CrowdUses Uses = CrowdUses.From(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = "3000",
            [$"{CrowdUses.UsesKey}:{SicboVariants.TaiPhuGameId}:Racers:Size"] = "20",
        })
        .Build());

    private static readonly DateOnly FirstDay = new(2026, 10, 14);

    [Fact]
    public void A_days_racers_are_its_names_twenty_at_most_drawn_the_same_every_time_and_anew_the_next_day()
    {
        var names = NamesOn(FirstDay);
        var racers = RacersOn(FirstDay);

        Assert.InRange(names.Count, 10, 35);
        Assert.Equal(Math.Min(SicboVirtualTop.Racers, names.Count), racers.Select(racer => racer.PlayerId).Distinct().Count());
        Assert.All(racers, racer => Assert.Contains(names, bot => bot.PlayerId == racer.PlayerId && bot.DisplayName == racer.DisplayName));
        Assert.Equal(racers, RacersOn(FirstDay));
        Assert.NotEqual(racers.Select(racer => racer.PlayerId), RacersOn(FirstDay.AddDays(1)).Select(racer => racer.PlayerId));
        IReadOnlyList<SicboBot> many = [.. Crowd.Take(500).Select(name => new SicboBot(name.PlayerId, name.DisplayName))];
        Assert.Equal(SicboVirtualTop.Racers, SicboVirtualTop.RacersOf(FirstDay, many, SicboVirtualTop.Racers).Count);
        Assert.Equal(3, SicboVirtualTop.RacersOf(FirstDay, [.. names.Take(3)], SicboVirtualTop.Racers).Count);
        Assert.Empty(SicboVirtualTop.RacersOf(FirstDay, [], SicboVirtualTop.Racers));
    }

    [Fact]
    public void The_leader_ends_the_day_between_300_million_and_a_billion_and_the_tenth_at_tens_of_millions()
    {
        var tensOfMillions = 0;
        var days = 0;
        for (var day = FirstDay; day < FirstDay.AddDays(200); day = day.AddDays(1))
        {
            var racers = RacersOn(day);
            var end = SicboVirtualTop.Standings(day, racers, 1, 1_439);

            Assert.Equal(racers.Count, end.Count);
            Assert.InRange(end[0].Net, 290_000_000, 1_030_000_000);
            Assert.All(end, winner => Assert.Equal(0, winner.Net % 1_000));
            Assert.Equal(end.OrderByDescending(winner => winner.Net).ThenBy(winner => winner.PlayerId), end);
            if (end.Count >= 10)
            {
                // The tenth's own place is drawn too: tens of millions on most days, never far off them.
                Assert.InRange(end[9].Net, 5_000_000, 200_000_000);
                tensOfMillions += end[9].Net is >= 10_000_000 and < 100_000_000 ? 1 : 0;
                days++;
            }
        }

        Assert.True(days >= 195, $"{days} days with ten racers");
        Assert.True(tensOfMillions >= days * 0.9, $"{tensOfMillions} of {days} days with the tenth at tens of millions");
    }

    [Fact]
    public void The_top_starts_the_day_near_nothing_and_racers_overtake_one_another_as_it_goes()
    {
        var reordered = 0;
        var newLeader = 0;
        for (var day = FirstDay; day < FirstDay.AddDays(100); day = day.AddDays(1))
        {
            var racers = RacersOn(day);
            var start = SicboVirtualTop.Standings(day, racers, 0.0001, 1);
            var midday = SicboVirtualTop.Standings(day, racers, 0.3, 700);
            var end = SicboVirtualTop.Standings(day, racers, 1, 1_439);

            Assert.True(start.Count == 0 || start[0].Net < end[0].Net / 20, $"{day}: {start[0].Net} at the start");
            reordered += midday.Take(10).Select(winner => winner.PlayerId).SequenceEqual(end.Take(10).Select(winner => winner.PlayerId)) ? 0 : 1;
            newLeader += midday[0].PlayerId != end[0].PlayerId ? 1 : 0;
        }

        // Fast starters and late winners cross: the top ten at midday is not the evening's on almost every day, and on some
        // days even the leader is overtaken.
        Assert.True(reordered >= 95, $"{reordered} days reordered");
        Assert.True(newLeader >= 5, $"{newLeader} days with a new leader");
    }

    [Fact]
    public void A_racer_moves_a_little_from_minute_to_minute_now_and_then_down()
    {
        var racers = RacersOn(FirstDay);
        var ups = 0;
        var downs = 0;
        for (var minute = 800; minute < 860; minute++)
        {
            var now = SicboVirtualTop.Standings(FirstDay, racers, 0.5, minute).ToDictionary(winner => winner.PlayerId, winner => winner.Net);
            var next = SicboVirtualTop.Standings(FirstDay, racers, 0.5, minute + 1).ToDictionary(winner => winner.PlayerId, winner => winner.Net);
            foreach (var (id, net) in now)
            {
                Assert.InRange(next[id], net * (1 - (3 * SicboVirtualTop.Wobble)), net * (1 + (3 * SicboVirtualTop.Wobble)));
                ups += next[id] > net ? 1 : 0;
                downs += next[id] < net ? 1 : 0;
            }
        }

        Assert.True(ups > 100 && downs > 100, $"{ups} up, {downs} down");
    }

    [Fact]
    public void The_days_share_runs_from_nothing_to_all_and_rises_fastest_in_the_evening()
    {
        var day = FirstDay;
        var start = Calendar.StartOf(day);
        var end = Calendar.StartOf(day.AddDays(1));
        double Share(int hour) => SicboVirtualTop.DayShare(SicboVariants.TaiPhuGameId, start, end, start.AddHours(hour), Calendar.TimeZone);

        Assert.Equal(0, SicboVirtualTop.DayShare(SicboVariants.TaiPhuGameId, start, end, start, Calendar.TimeZone));
        Assert.Equal(1, SicboVirtualTop.DayShare(SicboVariants.TaiPhuGameId, start, end, end, Calendar.TimeZone));
        Assert.Equal(1, SicboVirtualTop.DayShare(SicboVariants.TaiPhuGameId, start, end, end.AddHours(3), Calendar.TimeZone));
        Assert.All(Enumerable.Range(0, 24), hour => Assert.True(Share(hour + 1) > Share(hour)));
        // 21-22h, the fullest hour, weighs about three times 4-5h, the thinnest.
        Assert.InRange((Share(22) - Share(21)) / (Share(5) - Share(4)), 2.5, 4.5);
        Assert.InRange(Share(12), 0.35, 0.5);
    }

    /// <summary>
    /// With the crowd's names split (Crowd:Uses naming Sicbo's racers; owner, 2026-10-16: a name in ONE place at a time), a day
    /// races exactly the names CrowdNames gives Sicbo's top that day — about twenty of three hundred, none of them free for Tài
    /// Xỉu's crowd that day, others the next day; without Sicbo's racers named, none (server-2d, 2026-10-17: as Bầu Cua's and
    /// Xóc Đĩa's — production's compose names them, CrowdComposeTests).
    /// </summary>
    [Fact]
    public void With_the_crowd_split_a_day_races_the_names_crowdnames_gives_sicbos_top_and_without_it_none()
    {
        IReadOnlyList<SicboCrowdName> crowd =
            [.. Enumerable.Range(0, 300).Select(i => new SicboCrowdName(5_000 + i, "crowd" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), DateTimeOffset.UnixEpoch))];
        IEnumerable<long> Ids(IReadOnlyList<SicboBot> bots) => bots.Select(bot => bot.PlayerId);

        Assert.Empty(SicboVirtualTop.NamesOf(SicboVariants.TaiPhuGameId, FirstDay, crowd, CrowdUses.None, Calendar));

        var uses = CrowdUses.From(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [CrowdUses.ReserveKey] = "300",
                [$"{CrowdUses.UsesKey}:{SicboVariants.TaiPhuGameId}:Racers:Size"] = "20",
            })
            .Build());
        var names = SicboVirtualTop.NamesOf(SicboVariants.TaiPhuGameId, FirstDay, crowd, uses, Calendar);
        var evening = Calendar.StartOf(FirstDay).AddHours(20);
        Assert.Equal(
            crowd.Where(name => CrowdNames.Shows(name.PlayerId, SicboVariants.TaiPhuGameId, CrowdUseKind.Racers, evening, uses, Calendar)).Select(name => name.PlayerId),
            Ids(names));
        Assert.InRange(names.Count, 8, 35);
        Assert.All(names, bot => Assert.False(CrowdNames.IsFree(bot.PlayerId, evening, uses, Calendar)));
        Assert.NotEqual(Ids(names), Ids(SicboVirtualTop.NamesOf(SicboVariants.TaiPhuGameId, FirstDay.AddDays(1), crowd, uses, Calendar)));
        // The day's racers are then drawn from them, as before: as many as there are, twenty at most.
        Assert.Equal(Math.Min(SicboVirtualTop.Racers, names.Count), SicboVirtualTop.RacersOf(FirstDay, names, SicboVirtualTop.Racers).Count);
    }

    /// <summary>
    /// A name that comes into or goes out of the day's names — a crowd read anew, a host restarted with a name gone — moves its
    /// own row and no other: the others keep their totals and paces, the leader's alone excepted when it is the leader that
    /// goes, and past the most racers the next name drawn comes in (server-2d, 2026-10-17: drawn by index, one name out
    /// reshuffled the whole board).
    /// </summary>
    [Fact]
    public void A_name_come_or_gone_moves_its_own_row_and_no_other()
    {
        for (var day = FirstDay; day < FirstDay.AddDays(20); day = day.AddDays(1))
        {
            var names = NamesOn(day);
            var all = SicboVirtualTop.RacersOf(day, names, SicboVirtualTop.Racers);
            foreach (var gone in names)
            {
                var left = SicboVirtualTop.RacersOf(day, [.. names.Where(name => name.PlayerId != gone.PlayerId)], SicboVirtualTop.Racers);
                var moved = left.Except(all).Select(racer => racer.PlayerId).ToList();

                // Nobody else drops out; a row that moved is the next leader's, or the next name drawn's, come in.
                Assert.Empty(all.Select(racer => racer.PlayerId).Where(id => id != gone.PlayerId).Except(left.Select(racer => racer.PlayerId)));
                Assert.All(moved, id => Assert.True(
                    (all[0].PlayerId == gone.PlayerId && left[0].PlayerId == id) || all.All(racer => racer.PlayerId != id),
                    $"{day}: {gone.PlayerId} gone moved {id}"));
                Assert.True(moved.Count(id => all.All(racer => racer.PlayerId != id)) <= 1, $"{day}: {gone.PlayerId} gone brought in {string.Join(',', moved)}");
            }
        }
    }

    // The day's names (CrowdNames gives Sicbo's top about twenty of the 3,000) and its racers among them.
    private static IReadOnlyList<SicboBot> NamesOn(DateOnly day) => SicboVirtualTop.NamesOf(SicboVariants.TaiPhuGameId, day, Crowd, Uses, Calendar);

    private static IReadOnlyList<SicboRacer> RacersOn(DateOnly day) => SicboVirtualTop.RacersOf(day, NamesOn(day), SicboVirtualTop.Racers);
}
