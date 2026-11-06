using Games.SunRong;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.SunRong;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.SunRong;

/// <summary>
/// Sun Rồng's admin levers on real PostgreSQL (docs/THIET-KE-SUN-RONG.md §9, V232): a colour set for the round taking bets is laid at
/// its close — a segment of that colour —, an order of another round is cancelled with its reason, auto-lose lays the colour that keeps
/// the house the most and only with bets on the table, a set result wins over auto-lose, the levers rest while public sign-up is open,
/// and a lever the database refuses leaves the wheel's own turn. The money goes through the settlement as any round's.
/// </summary>
public sealed class SunRongLeverTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_colour_set_for_the_round_taking_bets_is_laid_at_its_close_and_paid_as_any_result()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct, SunRongWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Purple, 5_000)), Ct)).Taken);

        Assert.Contains($"\"gn\": {round.Gn}", await world.SetResultAsync(Gem.Purple), StringComparison.Ordinal);
        var turn = await world.CloseAsync(lease, round.Id, SunRongWorld.On(Gem.White), Ct);

        Assert.Equal((Gem.Purple, SunRongTurnSource.SetResult), (turn.Gem, turn.Source));
        Assert.Contains(turn.Spin.Segment, Wheel.SegmentsOf(Gem.Purple));
        Assert.False(turn.Spin.PopsJackpot);
        Assert.Equal([((short)1, (short)2, (short)Gem.Purple, (short?)(short)Gem.White, (string?)null, round.Id)], await world.OrdersAsync());
        await world.ShiftAsync(round.Id, RoundSchedule.LongestSpin, Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        // Purple returns 12 x the stake.
        Assert.Equal(95_000 + 60_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task The_set_function_takes_only_a_colour_for_a_round_taking_bets_and_one_order_waits()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct, SunRongWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        Assert.Equal("""{"refused": "closed"}""", await world.SetResultAsync(Gem.Red));
        var round = await world.OpenAsync(lease, Ct);
        Assert.Equal("""{"refused": "gem"}""", await db.ScalarAsync<string>("SELECT game.admin_set_sunrong_result(501::smallint, 8::smallint, 'admin:tester', NULL)::text"));

        await world.SetResultAsync(Gem.Red);
        await world.SetResultAsync(Gem.Blue);
        var orders = await world.OrdersAsync();
        Assert.Equal([((short)3, "Thay bằng lệnh mới."), ((short)1, (string?)null)], orders.Select(o => (o.Status, o.Reason)));
        Assert.Equal((short)Gem.Blue, orders[1].Gem);

        // In its last second the round takes no order: its close may be under way.
        await world.ShiftAsync(round.Id, SunRongWorld.Schedule.Betting - TimeSpan.FromMilliseconds(500), Ct);
        Assert.Equal("""{"refused": "closed"}""", await world.SetResultAsync(Gem.Pink));
    }

    /// <summary>An order names the round it was set in: refunded before its close, that round never applies it, and the next close cancels it.</summary>
    [Fact]
    public async Task An_order_of_another_round_is_cancelled_with_its_reason_at_the_next_close()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct, SunRongWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var refunded = await world.OpenAsync(lease, Ct);
        await world.SetResultAsync(Gem.Yellow);
        Assert.True(await world.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        var next = await world.OpenAsync(lease, Ct);

        var turn = await world.CloseAsync(lease, next.Id, SunRongWorld.On(Gem.Green), Ct);

        Assert.Equal((Gem.Green, SunRongTurnSource.Wheel), (turn.Gem, turn.Source));
        var order = Assert.Single(await world.OrdersAsync());
        Assert.Equal((short)3, order.Status);
        Assert.Equal($"Phiên #{refunded.Gn} đã chốt khi lệnh chưa áp — lệnh bị huỷ, không tác dụng.", order.Reason);
    }

    /// <summary>
    /// Red 10,000 and White 1,000 on the table: Red would pay 180,000, White 2,000, any of the five colours nobody bet pays nothing —
    /// auto-lose lays one of those five (the house keeps 11,000), and writes what it did. With no bet, the wheel's own.
    /// </summary>
    [Fact]
    public async Task Auto_lose_lays_a_colour_that_keeps_the_house_the_most_and_only_with_bets_on_the_table()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct, SunRongWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var big = await world.Players.PlayerAsync(100_000, Ct);
        var small = await world.Players.PlayerAsync(100_000, Ct);
        await world.ArmAutoLoseAsync(100);

        var empty = await world.OpenAsync(lease, Ct);
        Assert.Equal(SunRongTurnSource.Wheel, (await world.CloseAsync(lease, empty.Id, SunRongWorld.On(Gem.Red), Ct)).Source);
        Assert.Empty(await world.OrdersAsync());
        await world.ShiftAsync(empty.Id, RoundSchedule.LongestSpin, Ct);
        Assert.True(await world.Store.SettleAsync(lease, empty.Id, Ct));
        await world.ShiftAsync(empty.Id, SunRongWorld.Schedule.Result, Ct);

        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(SunRongWorld.Bet(big, round, (Gem.Red, 10_000)), Ct);
        await world.Store.PlaceBetAsync(SunRongWorld.Bet(small, round, (Gem.White, 1_000)), Ct);
        var turn = await world.CloseAsync(lease, round.Id, SunRongWorld.On(Gem.Red), Ct);

        Assert.Equal(SunRongTurnSource.AutoLose, turn.Source);
        Assert.DoesNotContain(turn.Gem, new[] { Gem.Red, Gem.White });
        Assert.Equal([((short)2, (short)2, (short)turn.Gem, (short?)(short)Gem.Red, (string?)null, round.Id)], await world.OrdersAsync());
        await world.ShiftAsync(round.Id, RoundSchedule.LongestSpin, Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal((90_000L, 99_000L), (await world.BalanceAsync(big.Main, Ct), await world.BalanceAsync(small.Main, Ct)));
    }

    /// <summary>M11: a colour the admin set wins over auto-lose — even one that costs the house — and auto-lose writes nothing.</summary>
    [Fact]
    public async Task A_set_result_wins_over_auto_lose()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct, SunRongWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.ArmAutoLoseAsync(100);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Red, 10_000)), Ct);
        await world.SetResultAsync(Gem.Red);

        var turn = await world.CloseAsync(lease, round.Id, SunRongWorld.On(Gem.White), Ct);

        Assert.Equal((Gem.Red, SunRongTurnSource.SetResult), (turn.Gem, turn.Source));
        Assert.Equal([(short)1], (await world.OrdersAsync()).Select(order => order.Kind));
    }

    /// <summary>Public sign-up open (the store without the lab gate): no lever acts — the wheel's own, the order left waiting.</summary>
    [Fact]
    public async Task The_levers_rest_while_public_sign_up_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.ArmAutoLoseAsync(100);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Red, 10_000)), Ct);
        await world.SetResultAsync(Gem.Blue);

        var turn = await world.CloseAsync(lease, round.Id, SunRongWorld.On(Gem.Red), Ct);

        Assert.Equal((Gem.Red, SunRongTurnSource.Wheel), (turn.Gem, turn.Source));
        Assert.Equal([(short)1], (await world.OrdersAsync()).Select(order => order.Status));
    }

    /// <summary>A brake that fails stays shut (CLAUDE.md rule 16): auto-lose's record refused, the close goes on with the wheel's own.</summary>
    [Fact]
    public async Task A_lever_the_database_refuses_leaves_the_wheels_own_turn()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct, SunRongWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.ArmAutoLoseAsync(100);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Red, 10_000)), Ct);
        await using (var revoke = db.Admin.CreateCommand("REVOKE INSERT ON game.sunrong_result_override FROM platform_app"))
        {
            await revoke.ExecuteNonQueryAsync(Ct);
        }

        var turn = await world.CloseAsync(lease, round.Id, SunRongWorld.On(Gem.Red), Ct);

        Assert.Equal((Gem.Red, SunRongTurnSource.Wheel), (turn.Gem, turn.Source));
        Assert.Empty(await world.OrdersAsync());
        Assert.Equal(SunRongRoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    /// <summary>An order only ever leaves pending, once, and keeps what it names (V232's trigger).</summary>
    [Fact]
    public async Task An_order_only_leaves_pending_once_and_keeps_what_it_names()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct, SunRongWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.OpenAsync(lease, Ct);
        await world.SetResultAsync(Gem.Red);

        var kept = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.ScalarAsync<int>(
            "WITH x AS (UPDATE game.sunrong_result_override SET gem = 4 WHERE status = 1 RETURNING 1) SELECT count(*)::int FROM x"));
        Assert.Equal("GAM01", kept.SqlState);
        var renamed = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.ScalarAsync<int>(
            "WITH x AS (UPDATE game.sunrong_result_override SET status = 3, reason = 'test', gem = 4 WHERE status = 1 RETURNING 1) SELECT count(*)::int FROM x"));
        Assert.Equal("GAM02", renamed.SqlState);
        Assert.Equal(1, await db.ScalarAsync<int>(
            "WITH x AS (UPDATE game.sunrong_result_override SET status = 3, reason = 'test' WHERE status = 1 RETURNING 1) SELECT count(*)::int FROM x"));
        var revived = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.ScalarAsync<int>(
            "WITH x AS (UPDATE game.sunrong_result_override SET status = 1, reason = NULL RETURNING 1) SELECT count(*)::int FROM x"));
        Assert.Equal("GAM01", revived.SqlState);
    }
}
