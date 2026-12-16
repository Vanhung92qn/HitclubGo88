using Games.LoDe;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.LoDe.Md5;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Games.LoDe.Md5;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.LoDe;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.GameHost.Tests.LoDe;

/// <summary>
/// Siêu Tốc MD5's draw driver (LoDeMd5Driver; docs/cong/go88/HOP-DONG-LO-DE.md §6-§8) turned by hand against real PostgreSQL. The cases a
/// host that dies leaves behind ("chết giữa chừng"): a draw scheduled by tickets bought ahead whose opening came while no host drove is
/// opened late with its tickets; one whose close came too is voided and every buyer refunded. And the stream's rhythm: a due draw is
/// closed with the sheet it was opened with, settled at once, and the stream's next draw opened in the same turn.
/// </summary>
public sealed class LoDeMd5DriverTests(PostgresFixture fixture)
{
    private const short Game = 2303;
    private const short Lo2 = 1;
    private const short DeDacBiet = 9;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static readonly LeaseTiming Long = new(
        Lifetime: TimeSpan.FromMinutes(5), Renew: TimeSpan.FromSeconds(2), Acquire: TimeSpan.FromSeconds(1), SelfFence: TimeSpan.FromMinutes(4));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_driver_opens_in_each_stream_the_draw_the_schedule_has_open_now_each_with_its_sheet_and_md5()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, md5) = await CreateAsync(db);
        await using var driver = Driver(world, md5, "host-x");

        await driver.TurnAsync(Ct);
        Assert.NotNull(driver.Lease);
        await driver.TurnAsync(Ct);

        var live = await world.Store.ReadLiveDrawsAsync(Game, Ct);
        Assert.Equal(["1", "3", "5"], live.Draws.Select(draw => draw.Stream).Order(StringComparer.Ordinal));
        foreach (var draw in live.Draws)
        {
            var stream = LoDeMd5Options.Production.StreamOf(int.Parse(draw.Stream, System.Globalization.CultureInfo.InvariantCulture))!;
            Assert.Equal(LoDeDrawStatus.Open, draw.Status);
            Assert.Equal(stream.Schedule.OpenAt(Calendar, draw.ClosesAt - TimeSpan.FromMilliseconds(1)).Key, draw.DrawKey);
            Assert.Equal(draw.ClosesAt - stream.Schedule.Period, draw.OpensAt);
            Assert.Equal(draw.ClosesAt, draw.SettlesAt);
            Assert.Equal(27, draw.Sheet!.Numbers.Count);
            Assert.Matches("^[0-9a-f]{32}$", await db.ScalarAsync<string>($"SELECT md5 FROM game.lode_draw WHERE id = {draw.Id}"));
        }
    }

    [Fact]
    public async Task A_due_draw_is_closed_with_its_sheet_settled_at_once_and_its_streams_next_opened_in_the_same_turn()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, md5) = await CreateAsync(db);
        await using var driver = Driver(world, md5, "host-x");
        await driver.TurnAsync(Ct);
        var due = (await md5.OpenAsync(driver.Lease!, Plan(754, "1"), new CryptoRandomSource(), leversOn: false, Ct))!;
        var player = await world.Players.PlayerAsync(10_000, Ct);
        var special = due.Draw.Sheet!.Numbers[0][^2..];
        Assert.True((await world.Store.SellAsync(Order(player, due.Draw.Id, DeDacBiet, 1_000, 1_000, special), Ct)).IsSold);
        await world.MakeDueAsync(due.Draw.Id, cancellationToken: Ct);

        await driver.TurnAsync(Ct);

        var settled = (await world.Store.ReadDrawAsync(due.Draw.Id, Ct))!;
        Assert.Equal(LoDeDrawStatus.Settled, settled.Status);
        Assert.Equal(due.Draw.Sheet, settled.Sheet);
        Assert.Equal(due.Md5, await db.ScalarAsync<string>($"SELECT md5 FROM game.lode_draw WHERE id = {due.Draw.Id}"));
        Assert.Equal("20:1 21:1", await world.TransactionsAsync(due.Draw.Id));
        // Đề đặc biệt on the special's last two digits: 98 times the stake.
        Assert.Equal(9_000 + 98_000, await world.BalanceAsync(player.Main, Ct));
        var next = Assert.Single((await world.Store.ReadLiveDrawsAsync(Game, Ct)).Draws, draw => draw is { Stream: "1", Status: LoDeDrawStatus.Open });
        Assert.NotEqual(due.Draw.DrawKey, next.DrawKey);
    }

    /// <summary>
    /// Tickets bought ahead scheduled the draw; the host died before its opening (the test's driver starts only now). The next driver
    /// opens the SAME row late — its sheet and commitment drawn now, before its close — and the tickets stay in its escrow.
    /// </summary>
    [Fact]
    public async Task A_scheduled_draw_whose_opening_came_while_no_host_drove_is_opened_late_with_its_tickets()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, md5) = await CreateAsync(db);
        var stream = LoDeMd5Options.Production.StreamOf(5)!;
        var plan = await CurrentPlanAsync(stream);
        var scheduled = (await md5.ScheduleAsync(Game, plan, Ct))!;
        var player = await world.Players.PlayerAsync(100_000, Ct);
        Assert.True((await world.Store.SellAsync(Order(player, scheduled.Id, Lo2, 1_000, 27_000, "75"), Ct)).IsSold);
        Assert.Equal(LoDeDrawStatus.Scheduled, scheduled.Status);

        await using var driver = Driver(world, md5, "host-next");
        await driver.TurnAsync(Ct);
        await driver.TurnAsync(Ct);

        var opened = (await world.Store.ReadDrawAsync(scheduled.Id, Ct))!;
        Assert.Equal(LoDeDrawStatus.Open, opened.Status);
        Assert.NotNull(opened.Sheet);
        Assert.Single(await world.Store.ReadTicketsAsync(scheduled.Id, Ct));
        Assert.Equal(27_000, await world.EscrowAsync(scheduled.Id, Ct));
        Assert.Equal(73_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Single((await world.Store.ReadLiveDrawsAsync(Game, Ct)).Draws, draw => draw.Stream == stream.Key);
    }

    /// <summary>
    /// The same, but its close came too before any host drove again: the driver voids it — the refund is the void's one ledger
    /// transaction — and opens the stream's draw of now. Mutation: take the void of missed draws out of the stream's step ⇒ the draw
    /// stays scheduled with the buyer's money, red.
    /// </summary>
    [Fact]
    public async Task A_scheduled_draw_whose_close_came_while_no_host_drove_is_voided_and_refunds_its_buyers()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, md5) = await CreateAsync(db);
        var plan = Plan(700, "1", opensIn: TimeSpan.FromMinutes(1));
        var scheduled = (await md5.ScheduleAsync(Game, plan, Ct))!;
        var first = await world.Players.PlayerAsync(100_000, Ct);
        var second = await world.Players.PlayerAsync(100_000, Ct);
        Assert.True((await world.Store.SellAsync(Order(first, scheduled.Id, Lo2, 1_000, 54_000, "75", "41"), Ct)).IsSold);
        Assert.True((await world.Store.SellAsync(Order(second, scheduled.Id, DeDacBiet, 2_000, 2_000, "75"), Ct)).IsSold);
        await MoveToThePastAsync(db, scheduled.Id);

        await using var driver = Driver(world, md5, "host-next");
        await driver.TurnAsync(Ct);
        await driver.TurnAsync(Ct);

        var voided = (await world.Store.ReadDrawAsync(scheduled.Id, Ct))!;
        Assert.Equal((LoDeDrawStatus.Voided, (PrizeSheet?)null), (voided.Status, voided.Sheet));
        Assert.Equal("20:2 22:1", await world.TransactionsAsync(scheduled.Id));
        Assert.Equal(100_000, await world.BalanceAsync(first.Main, Ct));
        Assert.Equal(100_000, await world.BalanceAsync(second.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(scheduled.Id, Ct));
        Assert.Single((await world.Store.ReadLiveDrawsAsync(Game, Ct)).Draws, draw => draw is { Stream: "1", Status: LoDeDrawStatus.Open });
    }

    private static async Task<(LoDeWorld World, LoDeMd5Store Md5)> CreateAsync(TestDatabase db)
    {
        var world = await LoDeWorld.CreateAsync(db, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Game, open: true, "the tests", "open for the tests", Ct));
        return (world, new LoDeMd5Store(db.App));
    }

    private static LoDeMd5Driver Driver(LoDeWorld world, LoDeMd5Store md5, string host) =>
        new(world.Store, md5, LoDeMd5Options.Production, new CryptoRandomSource(), leversOn: false, Calendar, TimeProvider.System, NullLogger.Instance, host, Long);

    /// <summary>A draw of a day gone (28 October 2026) in <paramref name="stream"/>, opening <paramref name="opensIn"/> from now (a second ago).</summary>
    private static LoDeDrawPlan Plan(int sequence, string stream, TimeSpan? opensIn = null)
    {
        var opens = DateTimeOffset.UtcNow + (opensIn ?? TimeSpan.FromSeconds(-1));
        var closes = opens + TimeSpan.FromMinutes(5);
        return new LoDeDrawPlan(stream, DrawStreamSchedule.KeyOf(new DateOnly(2026, 10, 28), sequence), new DateOnly(2026, 10, 28), Region.North, opens, closes, closes);
    }

    /// <summary>The plan of the draw <paramref name="stream"/>'s schedule has open now, with 20 seconds of it left at least: else the next's.</summary>
    private static async Task<LoDeDrawPlan> CurrentPlanAsync(LoDeMd5Stream stream)
    {
        var draw = stream.Schedule.OpenAt(Calendar, DateTimeOffset.UtcNow);
        var plan = LoDeMd5Options.PlanOf(stream, draw);
        var left = plan.ClosesAt - DateTimeOffset.UtcNow;
        if (left >= TimeSpan.FromSeconds(20))
        {
            return plan;
        }

        await Task.Delay(left + TimeSpan.FromSeconds(1), Ct);
        return LoDeMd5Options.PlanOf(stream, stream.Schedule.OpenAt(Calendar, DateTimeOffset.UtcNow));
    }

    private static LoDeTicketOrder Order(TestPlayer player, long drawId, short category, long unit, long total, params string[] numbers) =>
        new(Guid.NewGuid(), Game, drawId, player.Id, player.LoginId, category, numbers, unit, total);

    /// <summary>The draw's opening and close moved into the past, as the owner with the triggers off: it was never opened in its time.</summary>
    private static async Task MoveToThePastAsync(TestDatabase db, long drawId)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var move = new NpgsqlCommand(
            $"UPDATE game.lode_draw SET opens_at = now() - interval '2 minutes', closes_at = now() - interval '1 minute', settles_at = now() - interval '1 minute' WHERE id = {drawId}",
            connection,
            transaction))
        {
            Assert.Equal(1, await move.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }
}
