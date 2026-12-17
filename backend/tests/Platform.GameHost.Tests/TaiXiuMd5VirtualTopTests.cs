using Platform.Core.Time;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.TaiXiu.Md5;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu MD5's virtual top (Phiếu B M4; HOP-DONG-TAI-XIU-MD5.md §8): the same racers and amounts for the same names and settings, at most 20 a
/// day and the leader in the day's range, the day's amounts rising through it, a week the sum of its days with a day gone by standing still,
/// nothing while 2100 hides its bots or its top is off, a change of the range waiting for the next day — and the cost the owner was told: a day's
/// racers are no game's seats or guests that day, nor free.
/// </summary>
public sealed class TaiXiuMd5VirtualTopTests
{
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    // Thursday: its week began on Monday the 14th.
    private static readonly DateOnly Day = new(2026, 12, 17);

    private static readonly DateTimeOffset DayStart = Calendar.StartOf(Day);

    // The instants the day's amounts are read at (a minute before each hour).
    private static readonly int[] Hours = [6, 12, 18, 22, 24];

    private static readonly IReadOnlyList<TaiXiuMd5CrowdName> Names =
        [.. Enumerable.Range(1, 5_000).Select(i => new TaiXiuMd5CrowdName(100_000 + i, $"crowd {i}", DayStart.AddDays(-30)))];

    private static BotGameSettings Md5(bool visible = true, bool? topOn = true, long racers = 20, long? least = 200_000_000, long? most = 800_000_000) =>
        new(2100, visible, CrowdPlace.None, new CrowdPlace(150, 15), CrowdDay.Shared, racers, BetPercent: 90, AudiencePeak: 100, ChatOn: true,
            ChatPerHour: 900, TalkUnwatched: true, TopOn: topOn, LeaderLeast: least, LeaderMost: most);

    // Two other games beside it, a seated one with guests (14) and Tài Xỉu Jackpot's top (327), so the names are split among them.
    private static BotGameSettings[] Games(BotGameSettings md5) =>
    [
        new(14, true, new CrowdPlace(20, 5), new CrowdPlace(30, 4), CrowdDay.Shared, 10),
        new(327, true, CrowdPlace.None, CrowdPlace.None, CrowdDay.Shared, 20, TopOn: true, LeaderLeast: 200_000_000, LeaderMost: 800_000_000),
        md5,
    ];

    // The settings since well before the week, then each further row of 2100 from its instant.
    private static BotSettingsHistory History(params (DateTimeOffset From, BotGameSettings Md5)[] later) => History(5_000, later);

    private static BotSettingsHistory History(long reserve, params (DateTimeOffset From, BotGameSettings Md5)[] later) =>
        new([
            new BotSettings(1, null, DayStart.AddDays(-10), reserve, Games(Md5())),
            .. later.Select((change, i) => new BotSettings(i + 2, i + 1, change.From, reserve, Games(change.Md5))),
        ]);

    [Fact]
    public void The_same_names_and_settings_give_the_same_racers_and_amounts_whatever_the_names_order()
    {
        var settings = History();
        var racers = TaiXiuMd5VirtualTop.RacersOf(Day, Names, settings, Calendar);
        var reversed = TaiXiuMd5VirtualTop.RacersOf(Day, [.. Names.Reverse()], settings, Calendar);
        Assert.Equal(racers, reversed);

        var at = DayStart.AddHours(20);
        Assert.Equal(Top(Day, Day, at, settings), Top(Day, Day, at, settings));
    }

    [Fact]
    public void At_most_twenty_racers_a_day_all_crowd_names_the_leader_ending_in_the_days_range()
    {
        var settings = History();
        var racers = TaiXiuMd5VirtualTop.RacersOf(Day, Names, settings, Calendar);
        Assert.InRange(racers.Count, 5, TaiXiuMd5VirtualTop.Racers);
        var names = Names.ToDictionary(name => name.PlayerId, name => name.DisplayName);
        Assert.All(racers, racer => Assert.Equal(names[racer.PlayerId], racer.DisplayName));
        Assert.Equal(racers.Count, racers.Select(racer => racer.PlayerId).Distinct().Count());

        // The day ended: the leader stands at its total, ± the 3 % wobble, in [200, 800] million; every other below the leader's total.
        var ended = Top(Day, Day, Calendar.StartOf(Day.AddDays(1)).AddHours(1), settings);
        Assert.Equal(racers.Count, ended.Count);
        Assert.InRange(ended[0].Won, 194_000_000, 824_000_000);
        Assert.Equal(racers[0].PlayerId, racers.MaxBy(racer => racer.Total)!.PlayerId);
        Assert.All(ended, winner => Assert.Equal(0, winner.Won % 1_000));
    }

    [Fact]
    public void The_days_amounts_rise_through_it_fastest_in_the_evening()
    {
        var settings = History();
        var sums = Hours.Select(hour => Top(Day, Day, DayStart.AddHours(hour).AddMinutes(-1), settings).Sum(winner => winner.Won)).ToList();
        Assert.True(sums[0] > 0, "nothing won by 06:00");
        Assert.True(sums.Zip(sums.Skip(1)).All(pair => pair.First < pair.Second), string.Join(", ", sums));

        // Weighted by the table's fullness: 18:00 to 22:00 adds more than midnight to 06:00, though four hours against six — the day's share
        // itself well off the clock's (the small hours under a quarter of the day, the evening's four hours over a sixth).
        Assert.True(sums[3] - sums[2] > sums[0], $"{sums[3] - sums[2]} vs {sums[0]}");
        var dayEnd = Calendar.StartOf(Day.AddDays(1));
        double ShareAt(int hour) => TaiXiuMd5VirtualTop.DayShare(DayStart, dayEnd, DayStart.AddHours(hour), Calendar.TimeZone, CrowdDay.Shared);
        Assert.InRange(ShareAt(6), 0.1, (6 / 24.0) - 0.05);
        Assert.InRange(ShareAt(22) - ShareAt(18), (4 / 24.0) + 0.05, 0.4);
        Assert.Equal(1, ShareAt(24));

        // Before the day: nothing.
        Assert.Empty(Top(Day, Day, DayStart, settings));
    }

    [Fact]
    public void A_week_is_its_days_summed_and_a_day_gone_by_stands_as_it_ended()
    {
        // A crowd of 200 names: a name races on more than one day of the week, so the sum is seen adding.
        var names = Names.Take(200).ToList();
        var settings = History(200);
        var monday = BusinessCalendar.WeekStartOf(Day);
        Assert.Equal(new DateOnly(2026, 12, 14), monday);
        var now = DayStart.AddHours(20);

        var sums = new Dictionary<long, long>();
        var days = new Dictionary<long, int>();
        for (var day = monday; day <= Day; day = day.AddDays(1))
        {
            var standings = TaiXiuMd5VirtualTop.StandingsAt(day, now, TaiXiuMd5VirtualTop.RacersOf(day, names, settings, Calendar), settings, Calendar);
            Assert.NotEmpty(standings);
            foreach (var winner in standings)
            {
                sums[winner.PlayerId] = sums.GetValueOrDefault(winner.PlayerId) + winner.Won;
                days[winner.PlayerId] = days.GetValueOrDefault(winner.PlayerId) + 1;
            }
        }

        var week = TaiXiuMd5VirtualTop.Over(monday, Day, now, day => TaiXiuMd5VirtualTop.RacersOf(day, names, settings, Calendar), settings, Calendar);
        Assert.Equal(sums.Count, week.Count);
        Assert.All(week, winner => Assert.Equal(sums[winner.PlayerId], winner.Won));
        Assert.Contains(days.Values, count => count >= 2);
        Assert.True(week.Count > TaiXiuMd5VirtualTop.Racers, $"{week.Count}: each day races its own names");
        Assert.Equal(week.OrderByDescending(winner => winner.Won).ThenBy(winner => winner.PlayerId), week);

        // Monday ended: an hour on, it reads the same; today has moved on.
        Assert.Equal(Top(monday, monday, now, settings), Top(monday, monday, now.AddHours(1), settings));
        Assert.NotEqual(Top(Day, Day, now, settings), Top(Day, Day, now.AddHours(1), settings));
    }

    [Fact]
    public void Nothing_shows_while_2100_hides_its_bots_its_top_is_off_or_it_races_no_name()
    {
        var at = DayStart.AddHours(20);
        Assert.NotEmpty(Top(Day, Day, at, History()));

        foreach (var off in new[] { Md5(topOn: false), Md5(topOn: null, least: null, most: null), Md5(visible: false) })
        {
            var settings = History((DayStart.AddHours(12), off));
            Assert.False(TaiXiuMd5VirtualTop.Shows(settings, at));
            Assert.Empty(Top(Day, Day, at, settings));

            // The switch goes by now: before noon the same settings showed the top.
            Assert.NotEmpty(Top(Day, Day, DayStart.AddHours(11), settings));
        }

        // No racer on the day's settings: none races, though the switch is on.
        var none = History((DayStart.AddDays(-1), Md5(racers: 0)));
        Assert.True(TaiXiuMd5VirtualTop.Shows(none, at));
        Assert.Empty(TaiXiuMd5VirtualTop.RacersOf(Day, Names, none, Calendar));
        Assert.Empty(Top(Day, Day, at, none));

        // No row for 2100 at all (a portal before V771): nothing.
        var without = new BotSettingsHistory([new BotSettings(1, null, DayStart.AddDays(-10), 5_000, Games(Md5()).Where(game => game.GameId != 2100))]);
        Assert.False(TaiXiuMd5VirtualTop.Shows(without, at));
        Assert.Empty(TaiXiuMd5VirtualTop.RacersOf(Day, Names, without, Calendar));
    }

    [Fact]
    public void A_new_range_or_racer_count_waits_for_the_next_day()
    {
        // At noon the leader's range becomes 1–2 million and the racers 5: today keeps its racers and amounts; tomorrow goes by the new ones.
        var before = History();
        var changed = History((DayStart.AddHours(12), Md5(racers: 5, least: 1_000_000, most: 2_000_000)));
        Assert.Equal(TaiXiuMd5VirtualTop.RacersOf(Day, Names, before, Calendar), TaiXiuMd5VirtualTop.RacersOf(Day, Names, changed, Calendar));
        Assert.Equal(Top(Day, Day, DayStart.AddHours(20), before), Top(Day, Day, DayStart.AddHours(20), changed));

        var tomorrow = TaiXiuMd5VirtualTop.RacersOf(Day.AddDays(1), Names, changed, Calendar);
        Assert.NotEmpty(tomorrow);
        Assert.InRange(tomorrow.Max(racer => racer.Total), 1_000_000, 2_000_000);
    }

    [Fact]
    public void A_days_racers_are_no_games_seats_or_guests_that_day_nor_free()
    {
        // The cost of the top (HOP-DONG-TAI-XIU-MD5.md §8): its racers leave the guests' names for the day, in every game.
        var settings = History();
        var racers = TaiXiuMd5VirtualTop.RacersOf(Day, Names, settings, Calendar);
        Assert.NotEmpty(racers);
        var identities = Names.Select(name => name.Identity).ToList();
        foreach (var at in Enumerable.Range(0, 24).Select(hour => DayStart.AddHours(hour).AddMinutes(17)))
        {
            var taken = new HashSet<long>();
            foreach (var game in new long[] { 14, 2100 })
            {
                foreach (var kind in new[] { CrowdUseKind.Seats, CrowdUseKind.Guests })
                {
                    taken.UnionWith(CrowdNames.InUse(identities, game, kind, at, settings, Calendar).Select(identity => identity.Id));
                }
            }

            Assert.True(taken.Count > 0, $"no seat or guest at {at}: the check saw nothing");
            Assert.All(racers, racer => Assert.DoesNotContain(racer.PlayerId, taken));
            Assert.All(racers, racer => Assert.False(CrowdNames.IsFree(racer.PlayerId, at, settings, Calendar)));
        }
    }

    private static IReadOnlyList<TaiXiuMd5TopWinner> Top(DateOnly first, DateOnly last, DateTimeOffset now, BotSettingsHistory settings) =>
        TaiXiuMd5VirtualTop.Over(first, last, now, day => TaiXiuMd5VirtualTop.RacersOf(day, Names, settings, Calendar), settings, Calendar);
}
