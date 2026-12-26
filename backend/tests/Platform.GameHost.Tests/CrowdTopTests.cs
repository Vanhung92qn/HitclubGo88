using Platform.Core.Time;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// The virtual top every game's ranking shares (<see cref="CrowdTop"/>; the owner, 2026-12-26): the same racers and amounts for the same names
/// and settings, a full twenty at any instant of the day, the leader ending in the row's range, no amount ever going down, a week the sum of
/// its days with a day gone by standing still, each game and board its own racers, nothing while the game hides its bots, races no name or has
/// its top off; a change waiting for the next day, and a board new today full at once — and the cost the owner was told: a day's racers are no
/// game's seats or guests that day, nor free.
/// </summary>
public sealed class CrowdTopTests
{
    private const short Md5Id = 2100;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    // Thursday: its week began on Monday the 14th.
    private static readonly DateOnly Day = new(2026, 12, 17);

    private static readonly DateTimeOffset DayStart = Calendar.StartOf(Day);

    private static readonly DateTimeOffset DayEnd = Calendar.StartOf(Day.AddDays(1));

    private static readonly IReadOnlyList<CrowdName> Names =
        [.. Enumerable.Range(1, 5_000).Select(i => new CrowdName(100_000 + i, $"crowd {i}", DayStart.AddDays(-30)))];

    private static BotGameSettings Row(
        short gameId = Md5Id, bool visible = true, bool? topOn = true, long racers = 20, long? least = 200_000_000, long? most = 800_000_000) =>
        new(gameId, visible, CrowdPlace.None, gameId == Md5Id ? new CrowdPlace(150, 15) : CrowdPlace.None, CrowdDay.Shared, racers,
            TopOn: topOn, LeaderLeast: least, LeaderMost: most);

    // Two other games beside them, a seated one with guests (14) and one with racers of its own (327), so the names are split among them.
    private static BotGameSettings[] Games(params BotGameSettings[] ranked) =>
    [
        new(14, true, new CrowdPlace(20, 5), new CrowdPlace(30, 4), CrowdDay.Shared, 10),
        new(327, true, CrowdPlace.None, CrowdPlace.None, CrowdDay.Shared, 20, TopOn: true, LeaderLeast: 200_000_000, LeaderMost: 800_000_000),
        .. ranked,
    ];

    // The settings since well before the week, then each further row of 2100 from its instant.
    private static BotSettingsHistory History(params (DateTimeOffset From, BotGameSettings Row)[] later) => HistoryOf(Row(), later);

    private static BotSettingsHistory HistoryOf(BotGameSettings first, params (DateTimeOffset From, BotGameSettings Row)[] later) =>
        new([
            new BotSettings(1, null, DayStart.AddDays(-10), 5_000, Games(first)),
            .. later.Select((change, i) => new BotSettings(i + 2, i + 1, change.From, 5_000, Games(change.Row))),
        ]);

    private static CrowdTopDay DayOf(DateOnly day, BotSettingsHistory settings, short gameId = Md5Id, CrowdTopBoard board = CrowdTopBoard.Wins) =>
        CrowdTop.DayOf(gameId, board, day, Names, settings, Calendar);

    private static IReadOnlyList<CrowdTopWinner> Top(DateOnly first, DateOnly last, DateTimeOffset now, BotSettingsHistory settings) =>
        CrowdTop.Over(Md5Id, first, last, now, day => DayOf(day, settings), settings, Calendar);

    [Fact]
    public void The_same_names_and_settings_give_the_same_racers_and_amounts_whatever_the_names_order()
    {
        var settings = History();
        Assert.Equal(DayOf(Day, settings).Racers, CrowdTop.DayOf(Md5Id, CrowdTopBoard.Wins, Day, [.. Names.Reverse()], settings, Calendar).Racers);

        var at = DayStart.AddHours(20);
        Assert.Equal(Top(Day, Day, at, settings), Top(Day, Day, at, settings));
    }

    [Fact]
    public void A_day_is_twenty_crowd_names_on_every_day_the_leader_ending_in_the_rows_range()
    {
        var settings = History();
        var names = Names.ToDictionary(name => name.PlayerId, name => name.DisplayName);
        for (var day = Day.AddDays(-5); day <= Day; day = day.AddDays(1))
        {
            // The split alone draws 20 on some days and 12 on others: the board has its 20 on each.
            var racers = DayOf(day, settings).Racers;
            Assert.Equal(CrowdTop.Most, racers.Count);
            Assert.Equal(racers.Count, racers.Select(racer => racer.PlayerId).Distinct().Count());
            Assert.All(racers, racer => Assert.Equal(names[racer.PlayerId], racer.DisplayName));
            Assert.InRange(racers.Max(racer => racer.Total), 200_000_000, 800_000_000);
        }

        // The day ended: each stands at its own total, in whole thousands.
        var totals = DayOf(Day, settings).Racers.ToDictionary(racer => racer.PlayerId, racer => racer.Total / 1_000 * 1_000);
        var ended = Top(Day, Day, DayEnd.AddHours(1), settings);
        Assert.Equal(CrowdTop.Most, ended.Count);
        Assert.All(ended, winner => Assert.Equal(totals[winner.PlayerId], winner.Won));
        Assert.Equal(ended.OrderByDescending(winner => winner.Won).ThenBy(winner => winner.PlayerId), ended);

        // Fewer asked for, fewer shown.
        Assert.Equal(7, DayOf(Day, HistoryOf(Row(racers: 7))).Racers.Count);
    }

    [Fact]
    public void No_amount_ever_goes_down_and_the_board_is_full_from_the_days_first_second()
    {
        var settings = History();
        var day = DayOf(Day, settings);
        var before = new Dictionary<long, long>();
        var moves = 0;
        for (var at = DayStart; at <= DayEnd.AddMinutes(10); at = at.AddMinutes(7))
        {
            var standings = CrowdTop.StandingsAt(Day, at, day, Calendar);
            Assert.Equal(CrowdTop.Most, standings.Count);
            foreach (var winner in standings)
            {
                Assert.True(winner.Won >= 1_000 && winner.Won % 1_000 == 0, $"{winner.Won}");
                if (before.TryGetValue(winner.PlayerId, out var known))
                {
                    Assert.True(winner.Won >= known, $"{winner.PlayerId}: {known} then {winner.Won} at {at}");
                    moves += winner.Won > known ? 1 : 0;
                }

                before[winner.PlayerId] = winner.Won;
            }
        }

        Assert.True(moves > 1_000, $"{moves} moves: the amounts hardly moved");
        Assert.Empty(CrowdTop.StandingsAt(Day, DayStart.AddSeconds(-1), day, Calendar));

        // A total moves at the racer's own moments, not all of them with the clock.
        var noon = CrowdTop.StandingsAt(Day, DayStart.AddHours(12), day, Calendar).ToDictionary(winner => winner.PlayerId, winner => winner.Won);
        var soon = CrowdTop.StandingsAt(Day, DayStart.AddHours(12).AddSeconds(30), day, Calendar);
        Assert.Contains(soon, winner => winner.Won == noon[winner.PlayerId]);
    }

    [Fact]
    public void The_day_is_shared_out_by_the_rooms_fullness_fastest_in_the_evening()
    {
        double ShareAt(double hour) => CrowdTop.DayShare(DayStart, DayEnd, DayStart.AddHours(hour), Calendar.TimeZone, CrowdDay.Shared);
        Assert.InRange(ShareAt(6), 0.1, (6 / 24.0) - 0.05);
        Assert.InRange(ShareAt(22) - ShareAt(18), (4 / 24.0) + 0.05, 0.4);
        Assert.Equal(0, ShareAt(0));
        Assert.Equal(1, ShareAt(24));

        long SumAt(int hour) => Top(Day, Day, DayStart.AddHours(hour), History()).Sum(winner => winner.Won);
        Assert.True(SumAt(22) - SumAt(18) > SumAt(6) - SumAt(0));
    }

    [Fact]
    public void A_week_is_its_days_summed_and_a_day_gone_by_stands_as_it_ended()
    {
        // A crowd of 60 names: a name races on more than one day of the week, so the sum is seen adding.
        var names = Names.Take(60).ToList();
        var settings = History();
        CrowdTopDay Of(DateOnly day) => CrowdTop.DayOf(Md5Id, CrowdTopBoard.Wins, day, names, settings, Calendar);
        var monday = BusinessCalendar.WeekStartOf(Day);
        Assert.Equal(new DateOnly(2026, 12, 14), monday);
        var now = DayStart.AddHours(20);

        var sums = new Dictionary<long, long>();
        var days = new Dictionary<long, int>();
        for (var day = monday; day <= Day; day = day.AddDays(1))
        {
            foreach (var winner in CrowdTop.StandingsAt(day, now, Of(day), Calendar))
            {
                sums[winner.PlayerId] = sums.GetValueOrDefault(winner.PlayerId) + winner.Won;
                days[winner.PlayerId] = days.GetValueOrDefault(winner.PlayerId) + 1;
            }
        }

        var week = CrowdTop.Over(Md5Id, monday, Day, now, Of, settings, Calendar);
        Assert.Equal(sums.Count, week.Count);
        Assert.All(week, winner => Assert.Equal(sums[winner.PlayerId], winner.Won));
        Assert.Contains(days.Values, count => count >= 2);
        Assert.Equal(week.OrderByDescending(winner => winner.Won).ThenBy(winner => winner.PlayerId), week);

        // Monday ended: an hour on, it reads the same; today has moved on.
        Assert.Equal(Top(monday, monday, now, settings), Top(monday, monday, now.AddHours(1), settings));
        Assert.NotEqual(Top(Day, Day, now, settings), Top(Day, Day, now.AddHours(1), settings));
    }

    [Fact]
    public void Each_game_and_each_board_has_its_own_racers_and_the_jackpot_boards_totals_are_smaller()
    {
        var settings = new BotSettingsHistory([new BotSettings(1, null, DayStart.AddDays(-10), 5_000, Games(Row(), Row(2009), Row(100)))]);
        HashSet<long> Ids(short gameId, CrowdTopBoard board) => [.. DayOf(Day, settings, gameId, board).Racers.Select(racer => racer.PlayerId)];
        var boards = new[] { Ids(2100, CrowdTopBoard.Wins), Ids(2009, CrowdTopBoard.Wins), Ids(100, CrowdTopBoard.Wins) };
        Assert.All(boards, board => Assert.Equal(CrowdTop.Most, board.Count));
        Assert.Equal(boards.Sum(board => board.Count), boards.SelectMany(board => board).Distinct().Count());

        var wins = DayOf(Day, settings, 2009).Racers.ToDictionary(racer => racer.PlayerId, racer => racer.Total);
        var jackpots = DayOf(Day, settings, 2009, CrowdTopBoard.Jackpots).Racers;
        Assert.Equal(CrowdTop.Most, jackpots.Count);
        Assert.InRange(jackpots.Max(racer => racer.Total), 50_000_000, 200_000_000);
        Assert.Contains(jackpots, racer => wins.TryGetValue(racer.PlayerId, out var won) && won != racer.Total);
    }

    [Fact]
    public void Who_takes_a_virtual_jackpot_races_the_whole_day_and_goes_up_by_it_when_it_pops()
    {
        var day = DayOf(Day, History());
        var racer = day.Racers.MaxBy(each => each.Total)!;
        var stranger = Names.First(name => day.Racers.All(each => each.PlayerId != name.PlayerId));
        var at = DayStart.AddHours(15);
        var with = day.With([new CrowdTopPop(stranger.PlayerId, stranger.DisplayName, 5_012_345, at), new CrowdTopPop(racer.PlayerId, racer.DisplayName, 700_001, at)]);

        // The stranger has the place of the least racer; everyone else races as before.
        var least = day.Racers.OrderBy(each => each.Total).ThenBy(each => each.PlayerId).First();
        Assert.Equal(day.Racers.Select(each => each.PlayerId == least.PlayerId ? stranger.PlayerId : each.PlayerId), with.Racers.Select(each => each.PlayerId));
        Assert.Equal(day.Racers.Select(each => (each.Total, each.Pace, each.Every, each.First)), with.Racers.Select(each => (each.Total, each.Pace, each.Every, each.First)));

        long WonBy(long id, DateTimeOffset now, CrowdTopDay of) => CrowdTop.StandingsAt(Day, now, of, Calendar).Single(winner => winner.PlayerId == id).Won;
        Assert.Equal(WonBy(least.PlayerId, at.AddTicks(-1), day), WonBy(stranger.PlayerId, at.AddTicks(-1), with));
        Assert.Equal(WonBy(least.PlayerId, at, day) + 5_012_345, WonBy(stranger.PlayerId, at, with));
        Assert.Equal(WonBy(racer.PlayerId, DayEnd, day) + 700_001, WonBy(racer.PlayerId, DayEnd, with));
        Assert.Empty(CrowdTopDay.None.With([new CrowdTopPop(1, "x", 1, at)]).Racers);
    }

    [Fact]
    public void Nothing_shows_while_the_game_hides_its_bots_its_top_is_off_or_it_races_no_name()
    {
        var at = DayStart.AddHours(20);
        Assert.NotEmpty(Top(Day, Day, at, History()));

        // A switch never thrown is on: the page's own default.
        Assert.NotEmpty(Top(Day, Day, at, HistoryOf(Row(topOn: null, least: null, most: null))));

        foreach (var off in new[] { Row(topOn: false), Row(visible: false), Row(racers: 0) })
        {
            var settings = History((DayStart.AddHours(12), off));
            Assert.False(CrowdTop.Shows(Md5Id, settings, at));
            Assert.Empty(Top(Day, Day, at, settings));

            // The switch goes by now: before noon the same settings showed the top.
            Assert.NotEmpty(Top(Day, Day, DayStart.AddHours(11), settings));
        }

        // No row for the game at all: nothing.
        var without = new BotSettingsHistory([new BotSettings(1, null, DayStart.AddDays(-10), 5_000, Games())]);
        Assert.False(CrowdTop.Shows(Md5Id, without, at));
        Assert.Empty(DayOf(Day, without).Racers);
        Assert.Empty(Top(Day, Day, at, without));
    }

    [Fact]
    public void A_new_range_or_racer_count_waits_for_the_next_day()
    {
        // At noon the leader's range becomes 1–2 million and the racers 5: today keeps its racers and amounts; tomorrow goes by the new ones.
        var before = History();
        var changed = History((DayStart.AddHours(12), Row(racers: 5, least: 1_000_000, most: 2_000_000)));
        Assert.Equal(DayOf(Day, before).Racers, DayOf(Day, changed).Racers);
        Assert.Equal(Top(Day, Day, DayStart.AddHours(20), before), Top(Day, Day, DayStart.AddHours(20), changed));

        var tomorrow = DayOf(Day.AddDays(1), changed).Racers;
        Assert.Equal(5, tomorrow.Count);
        Assert.InRange(tomorrow.Max(racer => racer.Total), 1_000_000, 2_000_000);
    }

    [Fact]
    public void A_board_new_today_is_full_at_once_its_week_too_and_the_day_after_changes_nothing_of_it()
    {
        // The game's first racers ever come on Thursday at noon.
        var noon = DayStart.AddHours(12);
        var settings = HistoryOf(Row(racers: 0, topOn: null, least: null, most: null), (noon, Row()));
        var monday = BusinessCalendar.WeekStartOf(Day);
        Assert.Empty(Top(Day, Day, noon.AddSeconds(-1), settings));
        Assert.Equal(CrowdTop.Most, Top(Day, Day, noon, settings).Count);
        Assert.True(Top(monday, Day, noon, settings).Count > CrowdTop.Most);
        var today = Top(Day, Day, DayEnd, settings);

        // A further change tomorrow leaves the days gone by as they were; one that raced before its row lost its racers has none those days.
        var later = HistoryOf(Row(racers: 0, topOn: null, least: null, most: null), (noon, Row()), (DayEnd.AddHours(1), Row(racers: 3)));
        Assert.Equal(today, Top(Day, Day, DayEnd, later));
        var paused = History((DayStart.AddDays(-3), Row(racers: 0)), (noon, Row()));
        Assert.Empty(DayOf(Day.AddDays(-1), paused).Racers);
        Assert.Equal(CrowdTop.Most, DayOf(Day, paused).Racers.Count);
    }

    [Fact]
    public void A_days_racers_drawn_by_the_split_are_no_games_seats_or_guests_that_day_nor_free()
    {
        // The cost of the top (HOP-DONG-TAI-XIU-MD5.md §8): the names the split gives it leave the guests' names for the day, in every game.
        var settings = History();
        var identities = Names.Select(name => name.Identity).ToList();
        var split = CrowdNames.InUse(identities, Md5Id, CrowdUseKind.Racers, DayStart, settings, Calendar).Select(identity => identity.Id).ToHashSet();
        var racers = DayOf(Day, settings).Racers.Where(racer => split.Contains(racer.PlayerId)).ToList();
        Assert.NotEmpty(racers);
        foreach (var at in Enumerable.Range(0, 24).Select(hour => DayStart.AddHours(hour).AddMinutes(17)))
        {
            var taken = new HashSet<long>();
            foreach (var game in new long[] { 14, Md5Id })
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
}
