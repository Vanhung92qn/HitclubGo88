using System.Globalization;
using Microsoft.Extensions.Configuration;
using Platform.Core.Time;
using Platform.GameHost.Games.BauCua;
using Platform.GameHost.Games.BauCua.LocThu;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Sicbo;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Protocol.BauCua;
using Platform.Protocol.BauCua.LocThu;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bầu Cua's virtual top (owner, 2026-10-15: bots in the day's top as in Tài Xỉu): the names the bot layer gives game 16's
/// top a day, twenty at most, racing for the top at the live table's scale — the leader ending the day at 15 to 40 million,
/// the tenth at about a fifth of it — a pure function of the day and the time; and the ranking FETCH_TOP answers, the real
/// winners among the racers by amount, each with its own.
/// </summary>
public sealed class BauCuaLocThuVirtualTopTests
{
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    // A crowd of 3,000 names, about twenty of them game 16's racers a day — as production's 15,000 race twenty.
    private static readonly IReadOnlyList<BauCuaCrowdName> Crowd =
        [.. Enumerable.Range(0, 3_000).Select(i => new BauCuaCrowdName(1_000 + i, "crowd" + i.ToString(CultureInfo.InvariantCulture), DateTimeOffset.UnixEpoch))];

    private static readonly CrowdUses Uses = CrowdUses.From(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            [CrowdUses.ReserveKey] = "3000",
            [$"{CrowdUses.UsesKey}:{BauCuaLocThuOptions.GameId}:Racers:Size"] = "20",
        })
        .Build());

    private static readonly DateOnly FirstDay = new(2026, 10, 15);

    [Fact]
    public void A_days_racers_are_its_names_twenty_at_most_drawn_the_same_every_time_and_anew_the_next_day()
    {
        var names = NamesOn(FirstDay);
        var racers = RacersOn(FirstDay);

        Assert.InRange(names.Count, 10, 35);
        Assert.Equal(Math.Min(BauCuaLocThuVirtualTop.Racers, names.Count), racers.Select(racer => racer.PlayerId).Distinct().Count());
        Assert.All(racers, racer => Assert.Contains(names, bot => bot.PlayerId == racer.PlayerId && bot.DisplayName == racer.DisplayName));
        Assert.Equal(racers, RacersOn(FirstDay));
        Assert.NotEqual(racers.Select(racer => racer.PlayerId), RacersOn(FirstDay.AddDays(1)).Select(racer => racer.PlayerId));
        IReadOnlyList<BauCuaBot> many = [.. Crowd.Take(500).Select(name => new BauCuaBot(name.Id, name.DisplayName))];
        Assert.Equal(BauCuaLocThuVirtualTop.Racers, BauCuaLocThuVirtualTop.RacersOf(FirstDay, many, BauCuaLocThuVirtualTop.Racers).Count);
        Assert.Equal(3, BauCuaLocThuVirtualTop.RacersOf(FirstDay, [.. names.Take(3)], BauCuaLocThuVirtualTop.Racers).Count);
        Assert.Empty(BauCuaLocThuVirtualTop.RacersOf(FirstDay, [], BauCuaLocThuVirtualTop.Racers));
        // Without game 16's racers named, none.
        Assert.Empty(BauCuaLocThuVirtualTop.NamesOf(FirstDay, Crowd, CrowdUses.None, Calendar));

        // A draw of its own: not Sicbo's racers of the same day from the same names.
        IReadOnlyList<SicboBot> sameCrowd = [.. many.Select(bot => new SicboBot(bot.PlayerId, bot.DisplayName))];
        Assert.NotEqual(
            SicboVirtualTop.RacersOf(FirstDay, sameCrowd, SicboVirtualTop.Racers).Select(racer => racer.PlayerId),
            BauCuaLocThuVirtualTop.RacersOf(FirstDay, many, BauCuaLocThuVirtualTop.Racers).Select(racer => racer.PlayerId));
    }

    [Fact]
    public void The_leader_ends_the_day_at_15_to_40_million_and_the_tenth_at_about_a_fifth_of_it()
    {
        // The live table at 22:00: 13.2 million the leader, 2.6 million the tenth — rank^-0.7. The tenth's own place is drawn
        // too (CrowdRace): about a fifth of the leader's on the median day, never far off it.
        var tenth = Math.Pow(10, -BauCuaLocThuVirtualTop.Decay);
        var tenths = new List<double>();
        for (var day = FirstDay; day < FirstDay.AddDays(200); day = day.AddDays(1))
        {
            var racers = RacersOn(day);
            Assert.InRange(racers[0].Total, BauCuaLocThuVirtualTop.LeastLeaderTotal, BauCuaLocThuVirtualTop.MostLeaderTotal);

            var end = BauCuaLocThuVirtualTop.Standings(day, racers, 1, 1_439);
            Assert.Equal(racers.Count, end.Count);
            Assert.InRange(end[0].Net, 14_550_000, 41_200_000);
            Assert.All(end, winner => Assert.Equal(0, winner.Net % 1_000));
            Assert.Equal(end.OrderByDescending(winner => winner.Net).ThenBy(winner => winner.PlayerId), end);
            if (racers.Count >= 10)
            {
                var ratio = (double)racers[9].Total / racers[0].Total;
                Assert.InRange(ratio, 0.4 * tenth, 2 * tenth);
                tenths.Add(ratio);
            }
        }

        Assert.True(tenths.Count >= 195, $"{tenths.Count} days with ten racers");
        Assert.InRange(tenths.Order().ElementAt(tenths.Count / 2), 0.8 * tenth, 1.25 * tenth);
    }

    [Fact]
    public void Nothing_is_won_as_the_business_day_starts_and_more_as_it_goes()
    {
        for (var day = FirstDay; day < FirstDay.AddDays(100); day = day.AddDays(1))
        {
            var racers = RacersOn(day);
            var start = Calendar.StartOf(day);
            var end = Calendar.StartOf(day.AddDays(1));
            var won = Enumerable.Range(0, 9)
                .Select(step => BauCuaLocThuVirtualTop.Standings(
                    day, racers, BauCuaLocThuVirtualTop.DayShare(start, end, start.AddHours(3 * step), Calendar.TimeZone), 180L * step))
                .ToList();

            Assert.Empty(won[0]);
            Assert.All(Enumerable.Range(1, 8), step => Assert.True(
                won[step].Sum(winner => winner.Net) > won[step - 1].Sum(winner => winner.Net),
                $"{day}, {3 * step} h: {won[step].Sum(winner => winner.Net)} after {won[step - 1].Sum(winner => winner.Net)}"));
        }
    }

    [Fact]
    public void The_top_starts_the_day_near_nothing_and_racers_overtake_one_another_as_it_goes()
    {
        var reordered = 0;
        var newLeader = 0;
        for (var day = FirstDay; day < FirstDay.AddDays(100); day = day.AddDays(1))
        {
            var racers = RacersOn(day);
            var start = BauCuaLocThuVirtualTop.Standings(day, racers, 0.0001, 1);
            var midday = BauCuaLocThuVirtualTop.Standings(day, racers, 0.3, 700);
            var end = BauCuaLocThuVirtualTop.Standings(day, racers, 1, 1_439);

            Assert.True(start.Count == 0 || start[0].Net < end[0].Net / 20, $"{day}: {(start.Count == 0 ? 0 : start[0].Net)} at the start");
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
            var now = BauCuaLocThuVirtualTop.Standings(FirstDay, racers, 0.5, minute).ToDictionary(winner => winner.PlayerId, winner => winner.Net);
            var next = BauCuaLocThuVirtualTop.Standings(FirstDay, racers, 0.5, minute + 1).ToDictionary(winner => winner.PlayerId, winner => winner.Net);
            foreach (var (id, net) in now)
            {
                Assert.InRange(next[id], net * (1 - (3 * BauCuaLocThuVirtualTop.Wobble)), net * (1 + (3 * BauCuaLocThuVirtualTop.Wobble)));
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
        double Share(int hour) => BauCuaLocThuVirtualTop.DayShare(start, end, start.AddHours(hour), Calendar.TimeZone);

        Assert.Equal(0, BauCuaLocThuVirtualTop.DayShare(start, end, start, Calendar.TimeZone));
        Assert.Equal(1, BauCuaLocThuVirtualTop.DayShare(start, end, end, Calendar.TimeZone));
        Assert.Equal(1, BauCuaLocThuVirtualTop.DayShare(start, end, end.AddHours(3), Calendar.TimeZone));
        Assert.All(Enumerable.Range(0, 24), hour => Assert.True(Share(hour + 1) > Share(hour)));
        // 21-22h, the fullest hour, weighs about three times 4-5h, the thinnest.
        Assert.InRange((Share(22) - Share(21)) / (Share(5) - Share(4)), 2.5, 4.5);
        Assert.InRange(Share(12), 0.33, 0.37);
    }

    [Fact]
    public void The_ranking_is_the_ten_best_of_the_real_winners_and_the_racers_together_by_amount_ties_by_id()
    {
        BauCuaWinner[] real = [new(7, "real7", 12_000_000), new(3, "real3", 5_000_000), new(9, "real9", 1_000)];
        BauCuaWinner[] racers =
        [
            new(1_000, "crowd0", 20_000_000), new(1_001, "crowd1", 12_000_000), new(1_002, "crowd2", 9_000_000),
            new(1_003, "crowd3", 6_000_000), new(1_004, "crowd4", 5_000_000), new(1_005, "crowd5", 4_000_000),
            new(1_006, "crowd6", 3_000_000), new(1_007, "crowd7", 2_500_000), new(1_008, "crowd8", 2_000_000),
            new(1_009, "crowd9", 1_500_000),
        ];
        BauCuaLocThuRank[] expected =
        [
            new(1, "crowd0", 20_000_000), new(2, "real7", 12_000_000), new(3, "crowd1", 12_000_000), new(4, "crowd2", 9_000_000),
            new(5, "crowd3", 6_000_000), new(6, "real3", 5_000_000), new(7, "crowd4", 5_000_000), new(8, "crowd5", 4_000_000),
            new(9, "crowd6", 3_000_000), new(10, "crowd7", 2_500_000),
        ];

        Assert.Equal(expected, BauCuaLocThuTop.RanksOf(real, racers));
        Assert.Equal(expected, BauCuaLocThuTop.RanksOf([.. Enumerable.Reverse(real)], [.. Enumerable.Reverse(racers)]));
    }

    /// <summary>The virtual top off: no racers — the real winners alone, as read, ranked from 1.</summary>
    [Fact]
    public void With_the_virtual_top_off_the_ranking_is_the_real_winners_alone()
    {
        BauCuaWinner[] real = [new(7, "real7", 12_000_000), new(3, "real3", 5_000_000), new(9, "real9", 1_000)];
        BauCuaLocThuRank[] expected = [new(1, "real7", 12_000_000), new(2, "real3", 5_000_000), new(3, "real9", 1_000)];

        Assert.Equal(expected, BauCuaLocThuTop.RanksOf(real, []));
        Assert.Empty(BauCuaLocThuTop.RanksOf([], []));
    }

    [Fact]
    public void A_real_winner_keeps_its_own_amount_among_the_racers_and_the_racers_theirs()
    {
        var standings = BauCuaLocThuVirtualTop.Standings(FirstDay, RacersOn(FirstDay), 1, 1_439);
        Assert.True(standings[3].Net > standings[4].Net + 1_000, "the fourth racer is ahead of the fifth");
        BauCuaWinner[] real = [new(1, "big", 50_000_000), new(2, "middle", standings[4].Net + 1_000), new(3, "small", standings[^1].Net - 1_000)];

        var ranks = BauCuaLocThuTop.RanksOf(real, standings);

        Assert.Equal(BauCuaLocThuTop.Count, ranks.Count);
        Assert.Equal(Enumerable.Range(1, BauCuaLocThuTop.Count), ranks.Select(rank => rank.Rank));
        Assert.Equal(new BauCuaLocThuRank(1, "big", 50_000_000), ranks[0]);
        Assert.Equal(new BauCuaLocThuRank(6, "middle", standings[4].Net + 1_000), ranks[5]);
        Assert.DoesNotContain(ranks, rank => rank.DisplayName == "small");
        // Every other line a racer's, with its own amount: the racers' best eight.
        Assert.Equal(
            standings.Take(BauCuaLocThuTop.Count - 2).Select(racer => (racer.DisplayName, Amount: racer.Net)),
            ranks.Where(rank => rank.DisplayName is not ("big" or "middle")).Select(rank => (rank.DisplayName, rank.Amount)));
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
            var all = BauCuaLocThuVirtualTop.RacersOf(day, names, BauCuaLocThuVirtualTop.Racers);
            foreach (var gone in names)
            {
                var left = BauCuaLocThuVirtualTop.RacersOf(day, [.. names.Where(name => name.PlayerId != gone.PlayerId)], BauCuaLocThuVirtualTop.Racers);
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

    // The day's names (CrowdNames gives game 16's top about twenty of the 3,000) and its racers among them.
    private static IReadOnlyList<BauCuaBot> NamesOn(DateOnly day) => BauCuaLocThuVirtualTop.NamesOf(day, Crowd, Uses, Calendar);

    private static IReadOnlyList<BauCuaLocThuRacer> RacersOn(DateOnly day) => BauCuaLocThuVirtualTop.RacersOf(day, NamesOn(day), BauCuaLocThuVirtualTop.Racers);
}
