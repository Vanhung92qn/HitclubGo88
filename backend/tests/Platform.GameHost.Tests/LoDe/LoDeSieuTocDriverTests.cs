using Games.LoDe;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.LoDe.SieuToc;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.LoDe;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.LoDe;

namespace Platform.GameHost.Tests.LoDe;

/// <summary>
/// Lô Đề Nhanh's draw driver (LoDeSieuTocDriver; docs/THIET-KE-LO-DE.md §5.1) turned by hand against real PostgreSQL: what it
/// opens, closes, draws and settles, and when — the database's clock deciding, the lease fencing. A draw the test needs to
/// be due is opened by the test under the driver's own lease with a key of a day gone (28 October) and made due as the owner
/// (<see cref="LoDeWorld.MakeDueAsync"/>), so that the draw the schedule has open now is free to follow it.
/// </summary>
public sealed class LoDeSieuTocDriverTests(PostgresFixture fixture)
{
    private const short DeDacBiet = 9;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static readonly LeaseTiming Long = new(
        Lifetime: TimeSpan.FromMinutes(5), Renew: TimeSpan.FromSeconds(2), Acquire: TimeSpan.FromSeconds(1), SelfFence: TimeSpan.FromMinutes(4));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_driver_takes_the_lease_and_opens_in_each_stream_the_draw_the_schedule_has_open_now()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        await using var driver = Driver(world, "host-x", Long);

        await driver.TurnAsync(Ct);
        Assert.NotNull(driver.Lease);
        await driver.TurnAsync(Ct);

        var live = await world.Store.ReadLiveDrawsAsync(LoDeWorld.Nhanh, Ct);
        Assert.Equal(["180", "300", "60"], live.Draws.Select(draw => draw.Stream).Order(StringComparer.Ordinal));
        foreach (var draw in live.Draws)
        {
            var schedule = LoDeSieuTocOptions.Production.Streams.Single(stream => stream.Key == draw.Stream).Schedule;
            Assert.Equal(LoDeDrawStatus.Open, draw.Status);
            Assert.Equal(schedule.OpenAt(Calendar, draw.ClosesAt - TimeSpan.FromMilliseconds(1)).Key, draw.DrawKey);
            Assert.Equal(draw.ClosesAt - schedule.Period, draw.OpensAt);
            Assert.Equal(draw.ClosesAt + TimeSpan.FromSeconds(18), draw.SettlesAt);
            Assert.Equal(Calendar.BusinessDayOf(draw.OpensAt), draw.BusinessDay);
            // Taking tickets now — a minute's draw may have reached its close since the turn opened it.
            Assert.InRange(draw.ClosesAt, live.Now - TimeSpan.FromSeconds(5), live.Now + schedule.Period);
            Assert.Equal(Region.North, draw.Region);
        }
    }

    [Fact]
    public async Task A_due_draw_is_closed_and_drawn_its_stream_s_next_opened_in_the_same_turn_and_it_is_settled_after_its_reveal()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        await using var driver = Driver(world, "host-x", Long);
        await driver.TurnAsync(Ct);
        var due = await world.OpenAsync(driver.Lease!, LoDeWorld.Plan(754, "60"), Ct);
        var player = await world.Players.PlayerAsync(10_000, Ct);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(player, due.Id, DeDacBiet, 1_000, 1_000, "75"), Ct)).IsSold);
        await world.MakeDueAsync(due.Id, TimeSpan.FromSeconds(30), Ct);

        await driver.TurnAsync(Ct);

        var closed = await world.Store.ReadDrawAsync(due.Id, Ct);
        Assert.Equal(LoDeDrawStatus.Closed, closed!.Status);
        Assert.Equal(LoDeWorld.North28Oct2026, closed.Sheet);
        var next = Assert.Single((await world.Store.ReadLiveDrawsAsync(LoDeWorld.Nhanh, Ct)).Draws, draw => draw is { Stream: "60", Status: LoDeDrawStatus.Open });
        Assert.NotEqual(due.DrawKey, next.DrawKey);

        // Its reveal window is not over: another turn leaves it closed, its money in its escrow.
        await driver.TurnAsync(Ct);
        Assert.Equal(LoDeDrawStatus.Closed, (await world.Store.ReadDrawAsync(due.Id, Ct))!.Status);
        Assert.Equal(1_000, await world.EscrowAsync(due.Id, Ct));

        await world.MakeDueAsync(due.Id, cancellationToken: Ct);
        await driver.TurnAsync(Ct);

        Assert.Equal(LoDeDrawStatus.Settled, (await world.Store.ReadDrawAsync(due.Id, Ct))!.Status);
        Assert.Equal("20:1 21:1", await world.TransactionsAsync(due.Id));
        Assert.Equal(9_000 + 98_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_driver_that_dies_in_the_reveal_window_leaves_the_settlement_to_the_next_holder_and_it_happens_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        await using var first = Driver(world, "host-x", Long);
        await first.TurnAsync(Ct);
        var due = await world.OpenAsync(first.Lease!, LoDeWorld.Plan(754, "60"), Ct);
        var player = await world.Players.PlayerAsync(10_000, Ct);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(player, due.Id, DeDacBiet, 1_000, 1_000, "75"), Ct)).IsSold);
        await world.MakeDueAsync(due.Id, TimeSpan.FromSeconds(1), Ct);
        await first.TurnAsync(Ct);
        Assert.Equal(LoDeDrawStatus.Closed, (await world.Store.ReadDrawAsync(due.Id, Ct))!.Status);

        // The first host stops renewing — dead, or cut off — in the middle of the reveal; its lease lapses (as the owner, at once).
        Assert.Equal(1, await db.ScalarAsync<int>("UPDATE game.lease SET expires_at = clock_timestamp() - interval '1 second' WHERE game_id = 303 RETURNING 1"));
        await using var second = Driver(world, "host-y", Long);
        await second.TurnAsync(Ct);
        Assert.NotNull(second.Lease);
        await WaitUntilAsync(async () => await db.ScalarAsync<bool>($"SELECT settles_at <= clock_timestamp() FROM game.lode_draw WHERE id = {due.Id}"));
        await second.TurnAsync(Ct);

        // The first one comes back believing it still drives: fenced by its epoch, it settles nothing again.
        await first.TurnAsync(Ct);
        await second.TurnAsync(Ct);

        Assert.Equal(LoDeDrawStatus.Settled, (await world.Store.ReadDrawAsync(due.Id, Ct))!.Status);
        Assert.Equal("20:1 21:1", await world.TransactionsAsync(due.Id));
        Assert.Equal(9_000 + 98_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task With_the_game_closed_by_its_switch_no_draw_is_opened_and_the_ones_in_play_still_end()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var switches = new GameSwitchStore(db.App);
        await using var driver = Driver(world, "host-x", Long, switches);
        await driver.TurnAsync(Ct);
        var due = await world.OpenAsync(driver.Lease!, LoDeWorld.Plan(754, "60"), Ct);
        Assert.NotNull(await switches.SetAsync(LoDeWorld.Nhanh, open: false, "the tests", "maintenance", Ct));
        await world.MakeDueAsync(due.Id, cancellationToken: Ct);

        var wait = await driver.TurnAsync(Ct);
        await driver.TurnAsync(Ct);

        Assert.Equal(LoDeDrawStatus.Settled, (await world.Store.ReadDrawAsync(due.Id, Ct))!.Status);
        Assert.Empty((await world.Store.ReadLiveDrawsAsync(LoDeWorld.Nhanh, Ct)).Draws);
        Assert.Equal(LoDeSieuTocDriver.PausedPoll, wait);

        Assert.NotNull(await switches.SetAsync(LoDeWorld.Nhanh, open: true, "the tests", "open again", Ct));
        await driver.TurnAsync(Ct);
        Assert.Equal(3, (await world.Store.ReadLiveDrawsAsync(LoDeWorld.Nhanh, Ct)).Draws.Count);
    }

    [Fact]
    public async Task A_draw_of_a_stream_the_game_no_longer_has_is_closed_when_due_settled_and_followed_by_none()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        await using var driver = Driver(world, "host-x", Long);
        await driver.TurnAsync(Ct);
        // A two-minute stream an earlier version had, its draw still open with a ticket on it (review of step 3, LOW 2).
        var retired = await world.OpenAsync(driver.Lease!, LoDeWorld.Plan(754, "120"), Ct);
        var player = await world.Players.PlayerAsync(10_000, Ct);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(player, retired.Id, DeDacBiet, 1_000, 1_000, "75"), Ct)).IsSold);
        await world.MakeDueAsync(retired.Id, TimeSpan.FromSeconds(30), Ct);

        await driver.TurnAsync(Ct);

        Assert.Equal(LoDeDrawStatus.Closed, (await world.Store.ReadDrawAsync(retired.Id, Ct))!.Status);
        Assert.DoesNotContain((await world.Store.ReadLiveDrawsAsync(LoDeWorld.Nhanh, Ct)).Draws, draw => draw is { Stream: "120", Status: LoDeDrawStatus.Open });

        await world.MakeDueAsync(retired.Id, cancellationToken: Ct);
        await driver.TurnAsync(Ct);

        Assert.Equal(LoDeDrawStatus.Settled, (await world.Store.ReadDrawAsync(retired.Id, Ct))!.Status);
        Assert.Equal("20:1 21:1", await world.TransactionsAsync(retired.Id));
        Assert.Equal(9_000 + 98_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_settlement_waiting_on_a_lock_holds_up_no_close_of_the_turn()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        await using var driver = Driver(world, "host-x", Long);
        await driver.TurnAsync(Ct);
        var settling = await world.OpenAsync(driver.Lease!, LoDeWorld.Plan(754, "60"), Ct);
        var closing = await world.OpenAsync(driver.Lease!, LoDeWorld.Plan(100, "180"), Ct);
        var player = await world.Players.PlayerAsync(10_000, Ct);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(player, settling.Id, DeDacBiet, 1_000, 1_000, "75"), Ct)).IsSold);
        await world.MakeDueAsync(settling.Id, TimeSpan.FromSeconds(30), Ct);
        await driver.TurnAsync(Ct);
        Assert.Equal(LoDeDrawStatus.Closed, (await world.Store.ReadDrawAsync(settling.Id, Ct))!.Status);
        await world.MakeDueAsync(settling.Id, cancellationToken: Ct);
        await world.MakeDueAsync(closing.Id, TimeSpan.FromSeconds(30), Ct);

        // The buyer's account held by another transaction: the settlement of draw 754 waits on its lock (review of step 3, LOW 3).
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var holding = await connection.BeginTransactionAsync(Ct);
        await using (var hold = new NpgsqlCommand($"SELECT 1 FROM ledger.account WHERE id = {player.Main.Value} FOR UPDATE", connection, holding))
        {
            await hold.ExecuteScalarAsync(Ct);
        }

        var turn = driver.TurnAsync(Ct);

        // The three-minute stream's due draw is closed meanwhile: closes come before settlements.
        await WaitUntilAsync(async () => (await world.Store.ReadDrawAsync(closing.Id, Ct))!.Status == LoDeDrawStatus.Closed, TimeSpan.FromSeconds(3));
        Assert.False(turn.IsCompleted, "the settlement was not waiting on the lock: the test proves nothing");
        await holding.RollbackAsync(Ct);
        await turn;
    }

    private static LoDeSieuTocDriver Driver(LoDeWorld world, string host, LeaseTiming timing, IGameSwitches? switches = null) =>
        new(
            world.Store,
            LoDeSieuTocOptions.Production,
            new FixedSheet(LoDeWorld.North28Oct2026),
            Calendar,
            TimeProvider.System,
            NullLogger.Instance,
            host,
            timing,
            switches);

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, TimeSpan? within = null)
    {
        var deadline = DateTimeOffset.UtcNow + (within ?? TimeSpan.FromSeconds(30));
        while (!await condition())
        {
            Assert.True(DateTimeOffset.UtcNow < deadline, "the condition never held");
            await Task.Delay(50, Ct);
        }
    }
}
