using Games.LoDe;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Time;
using Platform.GameHost.Games.LoDe.Classic;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.LoDe;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.LoDe;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.GameHost.Tests.LoDe.Classic;

/// <summary>
/// Lô Đề's draw driver (LoDeClassicDriver; docs/THIET-KE-LO-DE.md §5.2) turned by hand against real PostgreSQL, the two sources
/// set by the test (<see cref="SetSources"/>): the week it opens, the cutoff it closes at, the sheet it keeps and settles on only
/// when the two sources agree, and the void a day later when they never did. A draw the test needs to be due is one of a day
/// gone (28 October 2026), opened by the test under the driver's lease and made due as the owner
/// (<see cref="LoDeWorld.MakeDueAsync"/>): the driver itself opens only today's and the next six days'.
/// </summary>
public sealed class LoDeClassicDriverTests(PostgresFixture fixture)
{
    // Đề Đặc Biệt: the North's 9 (as Lô Đề Nhanh's), the South's 10 (V132).
    private const short NorthDe = 9;
    private const short SouthDe = 10;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static readonly LeaseTiming Long = new(
        Lifetime: TimeSpan.FromMinutes(5), Renew: TimeSpan.FromSeconds(2), Acquire: TimeSpan.FromSeconds(1), SelfFence: TimeSpan.FromMinutes(4));

    /// <summary>The sources read at every turn: a test needs no wait for the next reading.</summary>
    private static readonly LoDeClassicOptions Eager = LoDeClassicOptions.Production with { ReadEvery = TimeSpan.Zero, ReadLaterEvery = TimeSpan.Zero };

    /// <summary>No region has drawn yet today, whatever the hour the test runs at: only the draws a test makes due are read for.</summary>
    private static readonly LoDeClassicOptions NotYetDrawn = LoDeClassicOptions.Production with
    {
        DrawsAt = LoDeClassicOptions.Production.DrawsAt.ToDictionary(pair => pair.Key, _ => TimeOnly.MaxValue),
    };

    /// <summary>Every region drew at midnight: none of today's draws was ever on sale, and every region's results are due.</summary>
    private static readonly LoDeClassicOptions DrawnAtMidnight = Eager with
    {
        DrawsAt = LoDeClassicOptions.Production.DrawsAt.ToDictionary(pair => pair.Key, _ => TimeOnly.MinValue),
    };

    private static readonly DateOnly Day = new(2026, 10, 28);

    /// <summary>Cần Thơ's sheet of 28 October 2026 as published (special 155455).</summary>
    private static readonly PrizeSheet CanTho = new(
        SheetLayout.CentralAndSouth,
        ["155455", "71298", "81976", "02541", "36560", "63510", "35884", "14690", "59504", "54504", "43938", "42228", "2295", "7001", "1504", "3205", "043", "59"]);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_driver_opens_every_station_s_draw_of_today_and_the_next_seven_days_but_those_past_their_cutoff()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var stations = await new LoDeClassicStore(db.App).ReadStationsAsync(Ct);
        await using var driver = Driver(world, new SetSources());
        await driver.TurnAsync(Ct);
        Assert.NotNull(driver.Lease);

        var before = (await world.Store.ReadLiveDrawsAsync(LoDeWorld.Classic, Ct)).Now;
        await driver.TurnAsync(Ct);
        var live = await world.Store.ReadLiveDrawsAsync(LoDeWorld.Classic, Ct);

        // Between what was still on sale before the turn and what still is after it (a cutoff may pass in between).
        var opened = live.Draws.Select(draw => (draw.Stream, draw.DrawKey)).ToHashSet();
        var after = OnSale(stations, live.Now);
        Assert.Subset(OnSale(stations, before), opened);
        Assert.Superset(after, opened);
        // Eight days: a week's 7 + 17 + 22 station days and today's weekday's again, today's past their cutoff left out.
        Assert.InRange(after.Count, 46, 54);
        Assert.Contains(("mienbac", LoDeClassicOptions.KeyOf(Calendar.BusinessDayOf(live.Now).AddDays(1))), opened);
        foreach (var draw in live.Draws)
        {
            var station = stations.Single(station => station.Code == draw.Stream);
            var drawsAt = LoDeClassicOptions.Production.DrawTimeOf(station.Region, draw.BusinessDay, Calendar);
            Assert.Equal(LoDeDrawStatus.Open, draw.Status);
            Assert.Equal(station.Region, draw.Region);
            Assert.Equal(LoDeClassicOptions.KeyOf(draw.BusinessDay), draw.DrawKey);
            Assert.Equal(drawsAt - TimeSpan.FromMinutes(15), draw.ClosesAt);
            Assert.Equal(drawsAt, draw.SettlesAt);
            Assert.True(draw.OpensAt <= live.Now);
        }

        // Another turn opens nothing more.
        await driver.TurnAsync(Ct);
        Assert.Equal(live.Draws.Count, (await world.Store.ReadLiveDrawsAsync(LoDeWorld.Classic, Ct)).Draws.Count);
    }

    [Fact]
    public async Task A_draw_closes_at_its_cutoff_without_a_sheet_and_its_sources_are_not_read_before_its_time()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var sources = new SetSources();
        await using var driver = Driver(world, sources, NotYetDrawn);
        await driver.TurnAsync(Ct);
        var due = await world.OpenAsync(driver.Lease!, Plan("mienbac", Region.North), Ct);
        await world.MakeDueAsync(due.Id, TimeSpan.FromSeconds(30), Ct);

        await driver.TurnAsync(Ct);
        await driver.TurnAsync(Ct);

        var closed = (await world.Store.ReadDrawAsync(due.Id, Ct))!;
        Assert.Equal(LoDeDrawStatus.Closed, closed.Status);
        Assert.Null(closed.Sheet);
        Assert.Equal(0, sources.Reads);

        // Its time come, both sources are read; nothing on them yet: it waits.
        await world.MakeDueAsync(due.Id, cancellationToken: Ct);
        await driver.TurnAsync(Ct);
        Assert.Equal(2, sources.Reads);
        Assert.Null((await world.Store.ReadDrawAsync(due.Id, Ct))!.Sheet);
    }

    [Fact]
    public async Task When_the_two_sources_agree_the_sheet_is_kept_the_draw_written_it_and_settled_on_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var classic = new LoDeClassicStore(db.App);
        var sources = new SetSources();
        await using var driver = Driver(world, sources);
        await driver.TurnAsync(Ct);
        var due = await world.OpenAsync(driver.Lease!, Plan("mienbac", Region.North), Ct);
        var player = await world.Players.PlayerAsync(10_000, Ct);
        Assert.True((await world.Store.SellAsync(Order(player, due.Id, NorthDe, "75"), Ct)).IsSold);
        Assert.True((await world.Store.SellAsync(Order(player, due.Id, NorthDe, "11"), Ct)).IsSold);
        await world.MakeDueAsync(due.Id, cancellationToken: Ct);
        // The pages show the day before too: kept as well, for the results calendar.
        var dayBefore = new PrizeSheet(SheetLayout.North, ["12345", .. LoDeWorld.North28Oct2026.Numbers.Skip(1)]);
        sources.Show(Region.North, new PublishedSheet(Day.AddDays(-1), XsktSheetReader.NorthStation, dayBefore), new PublishedSheet(Day, XsktSheetReader.NorthStation, LoDeWorld.North28Oct2026));

        await driver.TurnAsync(Ct);   // closed
        await driver.TurnAsync(Ct);   // read, kept, written
        Assert.Equal(LoDeWorld.North28Oct2026, (await world.Store.ReadDrawAsync(due.Id, Ct))!.Sheet);
        await driver.TurnAsync(Ct);   // settled

        var settled = (await world.Store.ReadDrawAsync(due.Id, Ct))!;
        Assert.Equal(LoDeDrawStatus.Settled, settled.Status);
        Assert.Equal(LoDeSheetSource.Sources, settled.SheetFrom);
        Assert.Equal(new LoDeKeptSheet("mienbac", Day, LoDeWorld.North28Oct2026, LoDeSheetSource.Sources), await classic.ReadSheetAsync("mienbac", Day, Ct));
        Assert.Equal(dayBefore, (await classic.ReadSheetAsync("mienbac", Day.AddDays(-1), Ct))!.Sheet);
        Assert.Equal("20:2 21:1", await world.TransactionsAsync(due.Id));
        Assert.Equal(8_000 + 98_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task When_the_two_sources_differ_by_a_number_nothing_is_kept_and_the_draw_waits_until_they_agree()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var classic = new LoDeClassicStore(db.App);
        var sources = new SetSources();
        await using var driver = Driver(world, sources, Eager);
        await driver.TurnAsync(Ct);
        var due = await world.OpenAsync(driver.Lease!, Plan("mienbac", Region.North), Ct);
        var player = await world.Players.PlayerAsync(10_000, Ct);
        Assert.True((await world.Store.SellAsync(Order(player, due.Id, NorthDe, "75"), Ct)).IsSold);
        await world.MakeDueAsync(due.Id, cancellationToken: Ct);
        // Minh Ngọc's seventh prize ends in 42 where the feed's ends in 41 — the feed's 75 is the special either way.
        var other = new PrizeSheet(SheetLayout.North, [.. LoDeWorld.North28Oct2026.Numbers.Take(26), "42"]);
        sources.Show(LoDeResultSource.Xskt, Region.North, new PublishedSheet(Day, XsktSheetReader.NorthStation, LoDeWorld.North28Oct2026));
        sources.Show(LoDeResultSource.MinhNgoc, Region.North, new PublishedSheet(Day, MinhNgocSheetReader.NorthStation, other));

        for (var turn = 0; turn < 4; turn++)
        {
            await driver.TurnAsync(Ct);
        }

        Assert.Null(await classic.ReadSheetAsync("mienbac", Day, Ct));
        var waiting = (await world.Store.ReadDrawAsync(due.Id, Ct))!;
        Assert.Equal(LoDeDrawStatus.Closed, waiting.Status);
        Assert.Null(waiting.Sheet);
        Assert.Equal(1_000, await world.EscrowAsync(due.Id, Ct));
        Assert.Equal(9_000, await world.BalanceAsync(player.Main, Ct));
        Assert.True(sources.Reads >= 6, "the sources were not read again");

        // Minh Ngọc corrected: the two agree, and it is settled.
        sources.Show(LoDeResultSource.MinhNgoc, Region.North, new PublishedSheet(Day, MinhNgocSheetReader.NorthStation, LoDeWorld.North28Oct2026));
        await driver.TurnAsync(Ct);
        await driver.TurnAsync(Ct);
        Assert.Equal(LoDeDrawStatus.Settled, (await world.Store.ReadDrawAsync(due.Id, Ct))!.Status);
        Assert.Equal(9_000 + 98_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_source_that_does_not_read_or_does_not_show_the_station_yet_keeps_the_draw_waiting()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var classic = new LoDeClassicStore(db.App);
        var sources = new SetSources();
        await using var driver = Driver(world, sources, Eager);
        await driver.TurnAsync(Ct);
        var due = await world.OpenAsync(driver.Lease!, Plan("cantho", Region.South), Ct);
        await world.MakeDueAsync(due.Id, cancellationToken: Ct);
        await driver.TurnAsync(Ct);

        // Minh Ngọc's page did not read.
        sources.Show(LoDeResultSource.Xskt, Region.South, new PublishedSheet(Day, "Cần Thơ", CanTho));
        sources.Unread(LoDeResultSource.MinhNgoc, Region.South);
        await driver.TurnAsync(Ct);
        Assert.Null(await classic.ReadSheetAsync("cantho", Day, Ct));

        // It reads, and shows the day's other stations, not Cần Thơ yet.
        sources.Show(LoDeResultSource.MinhNgoc, Region.South, new PublishedSheet(Day, "Đồng Nai", CanTho));
        await driver.TurnAsync(Ct);
        Assert.Null(await classic.ReadSheetAsync("cantho", Day, Ct));
        Assert.Null((await world.Store.ReadDrawAsync(due.Id, Ct))!.Sheet);

        sources.Show(LoDeResultSource.MinhNgoc, Region.South, new PublishedSheet(Day, "Cần Thơ", CanTho));
        await driver.TurnAsync(Ct);
        Assert.Equal(CanTho, (await world.Store.ReadDrawAsync(due.Id, Ct))!.Sheet);
        // Đồng Nai's, on one source only, was never kept.
        Assert.Null(await classic.ReadSheetAsync("dongnai", Day, Ct));
    }

    [Fact]
    public async Task A_draw_with_no_sheet_a_day_after_its_time_is_voided_and_refunded_but_one_confirmed_by_hand_is_settled()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var classic = new LoDeClassicStore(db.App);
        var sources = new SetSources();
        sources.Unread(LoDeResultSource.Xskt, Region.North);
        sources.Unread(LoDeResultSource.Xskt, Region.South);
        // A day is no time at all here: whatever waits past its time is stale.
        await using var driver = Driver(world, sources, Eager with { VoidAfter = TimeSpan.Zero });
        await driver.TurnAsync(Ct);
        var lost = await world.OpenAsync(driver.Lease!, Plan("mienbac", Region.North), Ct);
        var confirmed = await world.OpenAsync(driver.Lease!, Plan("cantho", Region.South), Ct);
        var player = await world.Players.PlayerAsync(10_000, Ct);
        Assert.True((await world.Store.SellAsync(Order(player, lost.Id, NorthDe, "75"), Ct)).IsSold);
        Assert.True((await world.Store.SellAsync(Order(player, confirmed.Id, SouthDe, "55"), Ct)).IsSold);
        await world.MakeDueAsync(lost.Id, cancellationToken: Ct);
        await world.MakeDueAsync(confirmed.Id, cancellationToken: Ct);
        await driver.TurnAsync(Ct);   // both closed
        // The sources dead, an operator confirms Cần Thơ's sheet by hand.
        await classic.KeepSheetAsync("cantho", Region.South, Day, CanTho, LoDeSheetSource.Confirmed, Ct);

        await driver.TurnAsync(Ct);
        await driver.TurnAsync(Ct);

        Assert.Equal(LoDeDrawStatus.Voided, (await world.Store.ReadDrawAsync(lost.Id, Ct))!.Status);
        Assert.Equal("20:1 22:1", await world.TransactionsAsync(lost.Id));
        Assert.Equal(0, await world.EscrowAsync(lost.Id, Ct));
        var settled = (await world.Store.ReadDrawAsync(confirmed.Id, Ct))!;
        Assert.Equal(LoDeDrawStatus.Settled, settled.Status);
        Assert.Equal(LoDeSheetSource.Confirmed, settled.SheetFrom);
        Assert.Equal(10_000 - 1_000 + 98_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_kept_sheet_the_two_sources_later_contradict_stands_and_the_region_s_other_days_go_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var classic = new LoDeClassicStore(db.App);
        var sources = new SetSources();
        await using var driver = Driver(world, sources);
        await driver.TurnAsync(Ct);
        var due = await world.OpenAsync(driver.Lease!, Plan("mienbac", Region.North), Ct);
        await world.MakeDueAsync(due.Id, cancellationToken: Ct);
        var keptBefore = new PrizeSheet(SheetLayout.North, ["12345", .. LoDeWorld.North28Oct2026.Numbers.Skip(1)]);
        await classic.KeepSheetAsync("mienbac", Region.North, Day.AddDays(-1), keptBefore, LoDeSheetSource.Sources, Ct);
        var readNow = new PrizeSheet(SheetLayout.North, ["54321", .. LoDeWorld.North28Oct2026.Numbers.Skip(1)]);
        // The day before first, as the feeds list it: its mismatch meets the reading before the day the draw waits for.
        sources.Show(Region.North, new PublishedSheet(Day.AddDays(-1), XsktSheetReader.NorthStation, readNow), new PublishedSheet(Day, XsktSheetReader.NorthStation, LoDeWorld.North28Oct2026));

        await driver.TurnAsync(Ct);
        await driver.TurnAsync(Ct);
        await driver.TurnAsync(Ct);

        Assert.Equal(keptBefore, (await classic.ReadSheetAsync("mienbac", Day.AddDays(-1), Ct))!.Sheet);
        Assert.Equal(LoDeDrawStatus.Settled, (await world.Store.ReadDrawAsync(due.Id, Ct))!.Status);
    }

    [Fact]
    public async Task With_the_game_closed_by_its_switch_no_draw_is_opened_and_the_ones_in_play_still_end()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var switches = new GameSwitchStore(db.App);
        var sources = new SetSources();
        sources.Show(Region.South, new PublishedSheet(Day, "Cần Thơ", CanTho));
        await using var driver = Driver(world, sources, switches: switches);
        await driver.TurnAsync(Ct);
        var due = await world.OpenAsync(driver.Lease!, Plan("cantho", Region.South), Ct);
        Assert.NotNull(await switches.SetAsync(LoDeWorld.Classic, open: false, "the tests", "maintenance", Ct));
        await world.MakeDueAsync(due.Id, cancellationToken: Ct);

        await driver.TurnAsync(Ct);   // closed
        await driver.TurnAsync(Ct);   // read, kept, written
        var wait = await driver.TurnAsync(Ct);   // settled

        Assert.Equal(LoDeDrawStatus.Settled, (await world.Store.ReadDrawAsync(due.Id, Ct))!.Status);
        Assert.Empty((await world.Store.ReadLiveDrawsAsync(LoDeWorld.Classic, Ct)).Draws);
        Assert.Equal(LoDeClassicDriver.PausedPoll, wait);

        Assert.NotNull(await switches.SetAsync(LoDeWorld.Classic, open: true, "the tests", "open again", Ct));
        await driver.TurnAsync(Ct);
        Assert.InRange((await world.Store.ReadLiveDrawsAsync(LoDeWorld.Classic, Ct)).Draws.Count, 46, 54);
    }

    [Fact]
    public async Task An_opening_refused_while_the_lease_had_lapsed_is_asked_again_once_the_lease_is_renewed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        await using var driver = Driver(world, new SetSources());
        await driver.TurnAsync(Ct);
        Assert.NotNull(driver.Lease);

        // The lease lapses for a while (a host paused past its expiry), as the owner: every opening of the turn is refused.
        Assert.Equal(1, await db.ScalarAsync<int>("UPDATE game.lease SET expires_at = clock_timestamp() - interval '1 second' WHERE game_id = 302 RETURNING 1"));
        await driver.TurnAsync(Ct);
        Assert.Empty((await world.Store.ReadLiveDrawsAsync(LoDeWorld.Classic, Ct)).Draws);

        // Renewed under the same epoch, as its keeper renews it: the week opens after all (review of step 5b, MEDIUM).
        Assert.Equal(1, await db.ScalarAsync<int>("UPDATE game.lease SET expires_at = clock_timestamp() + interval '5 minutes' WHERE game_id = 302 RETURNING 1"));
        await driver.TurnAsync(Ct);
        Assert.InRange((await world.Store.ReadLiveDrawsAsync(LoDeWorld.Classic, Ct)).Draws.Count, 46, 54);
    }

    [Fact]
    public async Task A_region_is_read_from_its_draw_time_with_no_draw_waiting_until_every_station_of_its_day_has_its_sheet_kept()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var classic = new LoDeClassicStore(db.App);
        var switches = new GameSwitchStore(db.App);
        Assert.NotNull(await switches.SetAsync(LoDeWorld.Classic, open: true, "the tests", "open", Ct));
        var sources = new SetSources();
        await using var driver = Driver(world, sources, DrawnAtMidnight, switches);
        await driver.TurnAsync(Ct);
        var today = Calendar.BusinessDayOf((await world.Store.ReadLiveDrawsAsync(LoDeWorld.Classic, Ct)).Now);
        sources.Show(Region.North, new PublishedSheet(today, XsktSheetReader.NorthStation, LoDeWorld.North28Oct2026));

        await driver.TurnAsync(Ct);   // the week opened, today's draws past their sale; every region read all the same

        Assert.DoesNotContain((await world.Store.ReadLiveDrawsAsync(LoDeWorld.Classic, Ct)).Draws, draw => draw.BusinessDay == today);
        Assert.Equal(new LoDeKeptSheet("mienbac", today, LoDeWorld.North28Oct2026, LoDeSheetSource.Sources), await classic.ReadSheetAsync("mienbac", today, Ct));
        Assert.Equal(2, sources.ReadsOf(Region.North));
        Assert.Equal(2, sources.ReadsOf(Region.South));

        // Its one station kept, the North is read no more; the South, whose pages show none of today's stations, still is.
        await driver.TurnAsync(Ct);
        Assert.Equal(2, sources.ReadsOf(Region.North));
        Assert.Equal(4, sources.ReadsOf(Region.South));

        // Closed by its switch, the game reads on its own no more — nor does a test's host, its switch closed by V130.
        Assert.NotNull(await switches.SetAsync(LoDeWorld.Classic, open: false, "the tests", "maintenance", Ct));
        await driver.TurnAsync(Ct);
        Assert.Equal(4, sources.ReadsOf(Region.South));
    }

    [Fact]
    public async Task A_source_that_does_not_answer_holds_up_no_settlement_of_the_turn()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var classic = new LoDeClassicStore(db.App);
        var sources = new SetSources();
        await using var driver = Driver(world, sources, Eager);
        await driver.TurnAsync(Ct);
        // Cần Thơ's sheet is kept, Đồng Nai still waits for its results: each turn reads the South.
        var settling = await world.OpenAsync(driver.Lease!, Plan("cantho", Region.South), Ct);
        var reading = await world.OpenAsync(driver.Lease!, Plan("dongnai", Region.South), Ct);
        var player = await world.Players.PlayerAsync(10_000, Ct);
        Assert.True((await world.Store.SellAsync(Order(player, settling.Id, SouthDe, "55"), Ct)).IsSold);
        await world.MakeDueAsync(settling.Id, cancellationToken: Ct);
        await world.MakeDueAsync(reading.Id, cancellationToken: Ct);
        await driver.TurnAsync(Ct);   // both closed
        await classic.KeepSheetAsync("cantho", Region.South, Day, CanTho, LoDeSheetSource.Sources, Ct);
        await driver.TurnAsync(Ct);   // Cần Thơ's written
        Assert.Equal(CanTho, (await world.Store.ReadDrawAsync(settling.Id, Ct))!.Sheet);

        // The South's pages answer nothing: the settlement does not wait for them (review of step 5b, HIGH).
        sources.Hold();
        var turn = driver.TurnAsync(Ct);
        await WaitUntilAsync(async () => (await world.Store.ReadDrawAsync(settling.Id, Ct))!.Status == LoDeDrawStatus.Settled, TimeSpan.FromSeconds(5));
        Assert.False(turn.IsCompleted, "the turn did not wait on the sources: the test proves nothing");
        sources.Release();
        await turn;
        Assert.Equal(9_000 + 98_000, await world.BalanceAsync(player.Main, Ct));
    }

    private static LoDeClassicDriver Driver(LoDeWorld world, ILoDeSheetSources sources, LoDeClassicOptions? options = null, IGameSwitches? switches = null) =>
        new(
            world.Store,
            new LoDeClassicStore(world.Db.App),
            sources,
            options ?? LoDeClassicOptions.Production,
            Calendar,
            TimeProvider.System,
            NullLogger.Instance,
            "host-x",
            Long,
            switches);

    /// <summary>A station's draw of 28 October 2026, on sale since an hour ago, closing in five minutes.</summary>
    private static LoDeDrawPlan Plan(string station, Region region)
    {
        var now = DateTimeOffset.UtcNow;
        return new LoDeDrawPlan(station, LoDeClassicOptions.KeyOf(Day), Day, region, now - TimeSpan.FromHours(1), now + TimeSpan.FromMinutes(5), now + TimeSpan.FromMinutes(5));
    }

    private static LoDeTicketOrder Order(TestPlayer player, long drawId, short category, string number) =>
        LoDeWorld.Order(player, drawId, category, 1_000, 1_000, number) with { GameId = LoDeWorld.Classic };

    /// <summary>Every station day of the week from <paramref name="now"/>'s business day still on sale at <paramref name="now"/>.</summary>
    private static HashSet<(string Station, string Key)> OnSale(IReadOnlyList<LoDeStation> stations, DateTimeOffset now)
    {
        var today = Calendar.BusinessDayOf(now);
        var onSale = new HashSet<(string, string)>();
        for (var day = today; day < today.AddDays(LoDeClassicOptions.Production.DaysAhead); day = day.AddDays(1))
        {
            foreach (var station in stations.Where(station => station.DrawsOn(day)))
            {
                if (now < LoDeClassicOptions.Production.PlanOf(station, day, now, Calendar).ClosesAt)
                {
                    onSale.Add((station.Code, LoDeClassicOptions.KeyOf(day)));
                }
            }
        }

        return onSale;
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, TimeSpan within)
    {
        var deadline = DateTimeOffset.UtcNow + within;
        while (!await condition())
        {
            Assert.True(DateTimeOffset.UtcNow < deadline, "the condition never held");
            await Task.Delay(50, Ct);
        }
    }
}

/// <summary>
/// The two sources as a test sets them: each one's reading of each region — an empty page until set, null for a page that did
/// not read —, every read counted.
/// </summary>
internal sealed class SetSources : ILoDeSheetSources
{
    private readonly Dictionary<(LoDeResultSource Source, Region Region), SourceReading?> _readings = [];
    private readonly Dictionary<Region, int> _readsOf = [];
    private TaskCompletionSource? _held;

    public int Reads { get; private set; }

    /// <summary>The pages of <paramref name="region"/> read so far, both sources'.</summary>
    public int ReadsOf(Region region) => _readsOf.GetValueOrDefault(region);

    /// <summary>Every page asked from now on answers only once <see cref="Release"/> is called: a source that does not answer.</summary>
    public void Hold() => _held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Release() => _held?.TrySetResult();

    /// <summary>The same sheets on both sources' pages of <paramref name="region"/>, each under that source's name for its station.</summary>
    public void Show(Region region, params PublishedSheet[] sheets)
    {
        Show(LoDeResultSource.Xskt, region, sheets);
        Show(LoDeResultSource.MinhNgoc, region, [.. sheets.Select(sheet => sheet with { Station = MinhNgocNameOf(sheet.Station) })]);
    }

    public void Show(LoDeResultSource source, Region region, params PublishedSheet[] sheets) => _readings[(source, region)] = new SourceReading(sheets, []);

    public void Unread(LoDeResultSource source, Region region) => _readings[(source, region)] = null;

    public async Task<SourceReading?> ReadAsync(LoDeResultSource source, Region region, CancellationToken cancellationToken)
    {
        Reads++;
        _readsOf[region] = ReadsOf(region) + 1;
        if (_held is { } held)
        {
            await held.Task.WaitAsync(cancellationToken);
        }

        return _readings.TryGetValue((source, region), out var reading) ? reading : new SourceReading([], []);
    }

    // The three stations Minh Ngọc names otherwise than the feed (V132).
    private static string MinhNgocNameOf(string xsktName) => xsktName switch
    {
        "Hồ Chí Minh" => "TP. HCM",
        "Lâm Đồng" => "Đà Lạt",
        "Thừa Thiên Huế" => "Huế",
        _ => xsktName,
    };
}
