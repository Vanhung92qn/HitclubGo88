using Games.Qilin;
using Platform.Infrastructure.Games.Qilin;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Qilin;

/// <summary>
/// Kỳ Lân's admin levers on real PostgreSQL (docs/THIET-KE-QILIN.md §10, V292): a tile set for the round taking bets — with three alike
/// or not — is where the qilin stops at its close, by a throw drawn among those that stop there; the set function takes only a tile the
/// qilin can reach from the round's start; an order of another round is cancelled with its reason; auto-lose lays the throw that keeps
/// the house the most and only with bets on the table; a set result wins over auto-lose; the levers rest while public sign-up is open;
/// and a lever the database refuses leaves the dice's own throw. The money goes through the settlement as any round's.
/// </summary>
public sealed class QilinLeverTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The game's first round starts on tile 1; tile 10 is Lam and even, nine steps on; the dice would have said tile 12.</summary>
    [Fact]
    public async Task A_tile_set_for_the_round_taking_bets_is_where_the_qilin_stops_at_its_close_and_paid_as_any_result()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct, QilinWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Blue, 5_000)), Ct)).Taken);

        Assert.Contains($"\"gn\": {round.Gn}", await world.SetResultAsync(10), StringComparison.Ordinal);
        var thrown = await world.CloseAsync(lease, round.Id, QilinWorld.DiceTo(1, 12), Ct);

        Assert.Equal((1, 10, false, QilinThrowSource.SetResult), (thrown.Walk.Start, thrown.Walk.End, thrown.Walk.Dice.IsTriple, thrown.Source));
        Assert.False(thrown.PopsJackpot);
        Assert.Equal([((short)1, (short)2, (short)10, false, (short?)12, (string?)null, round.Id)], await world.OrdersAsync());
        await world.ShiftAsync(round.Id, QilinWorld.Schedule.Reveal, Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        // Lam returns 3 x the stake.
        Assert.Equal(95_000 + 15_000, await world.BalanceAsync(player.Main, Ct));
        await world.AssertBooksBalanceAsync();
    }

    /// <summary>Tile 7 by three alike from tile 1: six steps, 2-2-2 the only throw; Lẻ 2,000 x 2 x 1.5 = 6,000 back.</summary>
    [Fact]
    public async Task A_tile_set_with_three_alike_is_reached_by_a_triple_and_pays_the_winning_gates_half_again()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct, QilinWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Odd, 2_000)), Ct)).Taken);

        await world.SetResultAsync(7, triple: true);
        var thrown = await world.CloseAsync(lease, round.Id, QilinWorld.DiceTo(1, 12), Ct);

        Assert.Equal((new Dice(2, 2, 2), 7, QilinThrowSource.SetResult), (thrown.Walk.Dice, thrown.Walk.End, thrown.Source));
        Assert.Equal([((short)1, (short)2, (short)7, true, (short?)12, (string?)null, round.Id)], await world.OrdersAsync());
        await world.ShiftAsync(round.Id, QilinWorld.Schedule.Reveal, Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(98_000 + 6_000, await world.BalanceAsync(player.Main, Ct));
    }

    /// <summary>From tile 1: three alike walk 3, 6 .. 18 steps (tiles 4, 7 .. 19), any other throw 4..17 (tiles 5..18).</summary>
    [Fact]
    public async Task The_set_function_takes_only_a_tile_the_qilin_can_reach_in_a_round_taking_bets_and_one_order_waits()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct, QilinWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        Assert.Equal("""{"refused": "closed"}""", await world.SetResultAsync(10));
        var round = await world.OpenAsync(lease, Ct);
        Assert.Equal("""{"refused": "tile"}""", await world.SetResultAsync(33));
        Assert.Equal("""{"refused": "tile"}""", await world.SetResultAsync(0));
        var unreachable = $$"""{"gn": {{round.Gn}}, "refused": "tile"}""";
        foreach (var (tile, triple) in new[] { (2, false), (2, true), (4, false), (5, true), (19, false), (20, false), (20, true), (1, false) })
        {
            Assert.Equal(unreachable, await world.SetResultAsync(tile, triple));
        }

        Assert.Empty(await world.OrdersAsync());
        foreach (var (tile, triple) in new[] { (4, true), (19, true), (5, false), (18, false) })
        {
            Assert.Contains($"\"gn\": {round.Gn}", await world.SetResultAsync(tile, triple), StringComparison.Ordinal);
        }

        var orders = await world.OrdersAsync();
        Assert.Equal(
            [((short)3, "Thay bằng lệnh mới."), ((short)3, "Thay bằng lệnh mới."), ((short)3, "Thay bằng lệnh mới."), ((short)1, (string?)null)],
            orders.Select(o => (o.Status, o.Reason)));
        Assert.Equal(((short)18, false), (orders[3].Tile, orders[3].Triple));

        // In its last second the round takes no order: its close may be under way.
        await world.ShiftAsync(round.Id, QilinWorld.Schedule.Betting - TimeSpan.FromMilliseconds(500), Ct);
        Assert.Equal("""{"refused": "closed"}""", await world.SetResultAsync(10));
    }

    /// <summary>An order names the round it was set in: refunded before its close, that round never applies it, and the next close cancels it.</summary>
    [Fact]
    public async Task An_order_of_another_round_is_cancelled_with_its_reason_at_the_next_close()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct, QilinWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var refunded = await world.OpenAsync(lease, Ct);
        await world.SetResultAsync(10);
        Assert.True(await world.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        var next = await world.OpenAsync(lease, Ct);

        var thrown = await world.CloseAsync(lease, next.Id, QilinWorld.DiceTo(1, 12), Ct);

        Assert.Equal((12, QilinThrowSource.Dice), (thrown.Walk.End, thrown.Source));
        var order = Assert.Single(await world.OrdersAsync());
        Assert.Equal((short)3, order.Status);
        Assert.Equal($"Phiên #{refunded.Gn} đã chốt khi lệnh chưa áp — lệnh bị huỷ, không tác dụng.", order.Reason);
    }

    /// <summary>
    /// Lam 10,000 and Chẵn 1,000 on the table, the round starting on tile 10: any odd tile that is not Lam pays nothing — auto-lose stops
    /// the qilin on one of them (the house keeps 11,000), and writes what it did. With no bet, the dice's own.
    /// </summary>
    [Fact]
    public async Task Auto_lose_lays_a_throw_that_keeps_the_house_the_most_and_only_with_bets_on_the_table()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct, QilinWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var big = await world.Players.PlayerAsync(100_000, Ct);
        var small = await world.Players.PlayerAsync(100_000, Ct);
        await world.ArmAutoLoseAsync(100);

        var empty = await world.OpenAsync(lease, Ct);
        Assert.Equal(QilinThrowSource.Dice, (await world.CloseAsync(lease, empty.Id, QilinWorld.DiceTo(1, 10), Ct)).Source);
        Assert.Empty(await world.OrdersAsync());
        await world.ShiftAsync(empty.Id, QilinWorld.Schedule.Reveal, Ct);
        Assert.True(await world.Store.SettleAsync(lease, empty.Id, Ct));
        await world.ShiftAsync(empty.Id, QilinWorld.Schedule.Rest, Ct);

        var round = await world.OpenAsync(lease, Ct);
        Assert.Equal(10, round.StartPosition);
        await world.Store.PlaceBetAsync(QilinWorld.Bet(big, round, (Gate.Blue, 10_000)), Ct);
        await world.Store.PlaceBetAsync(QilinWorld.Bet(small, round, (Gate.Even, 1_000)), Ct);
        var thrown = await world.CloseAsync(lease, round.Id, QilinWorld.DiceTo(10, 20), Ct);

        Assert.Equal(QilinThrowSource.AutoLose, thrown.Source);
        Assert.False(Board.Wins(Gate.Blue, thrown.Walk.End) || Board.Wins(Gate.Even, thrown.Walk.End));
        Assert.Equal(
            [((short)2, (short)2, (short)thrown.Walk.End, thrown.Walk.Dice.IsTriple, (short?)20, (string?)null, round.Id)],
            await world.OrdersAsync());
        await world.ShiftAsync(round.Id, QilinWorld.Schedule.Reveal, Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal((90_000L, 99_000L), (await world.BalanceAsync(big.Main, Ct), await world.BalanceAsync(small.Main, Ct)));
        await world.AssertBooksBalanceAsync();
    }

    /// <summary>M11: a tile the admin set wins over auto-lose — even one that costs the house — and auto-lose writes nothing.</summary>
    [Fact]
    public async Task A_set_result_wins_over_auto_lose()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct, QilinWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.ArmAutoLoseAsync(100);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Blue, 10_000)), Ct);
        await world.SetResultAsync(10);

        var thrown = await world.CloseAsync(lease, round.Id, QilinWorld.DiceTo(1, 12), Ct);

        Assert.Equal((10, QilinThrowSource.SetResult), (thrown.Walk.End, thrown.Source));
        Assert.Equal([(short)1], (await world.OrdersAsync()).Select(order => order.Kind));
    }

    /// <summary>Public sign-up open (the store without the lab gate): no lever acts — the dice's own, the order left waiting.</summary>
    [Fact]
    public async Task The_levers_rest_while_public_sign_up_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.ArmAutoLoseAsync(100);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Blue, 10_000)), Ct);
        await world.SetResultAsync(5);

        var thrown = await world.CloseAsync(lease, round.Id, QilinWorld.DiceTo(1, 10), Ct);

        Assert.Equal((10, QilinThrowSource.Dice), (thrown.Walk.End, thrown.Source));
        Assert.Equal([(short)1], (await world.OrdersAsync()).Select(order => order.Status));
    }

    /// <summary>A brake that fails stays shut (CLAUDE.md rule 16): auto-lose's record refused, the close goes on with the dice's own.</summary>
    [Fact]
    public async Task A_lever_the_database_refuses_leaves_the_dices_own_throw()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct, QilinWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.ArmAutoLoseAsync(100);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Blue, 10_000)), Ct);
        await using (var revoke = db.Admin.CreateCommand("REVOKE INSERT ON game.qilin_result_override FROM platform_app"))
        {
            await revoke.ExecuteNonQueryAsync(Ct);
        }

        var thrown = await world.CloseAsync(lease, round.Id, QilinWorld.DiceTo(1, 10), Ct);

        Assert.Equal((10, QilinThrowSource.Dice), (thrown.Walk.End, thrown.Source));
        Assert.Empty(await world.OrdersAsync());
        Assert.Equal(QilinRoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    /// <summary>An order only ever leaves pending, once, and keeps what it names (V292's trigger).</summary>
    [Fact]
    public async Task An_order_only_leaves_pending_once_and_keeps_what_it_names()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct, QilinWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.OpenAsync(lease, Ct);
        await world.SetResultAsync(10);

        var kept = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.ScalarAsync<int>(
            "WITH x AS (UPDATE game.qilin_result_override SET tile = 12 WHERE status = 1 RETURNING 1) SELECT count(*)::int FROM x"));
        Assert.Equal("GAM01", kept.SqlState);
        var renamed = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.ScalarAsync<int>(
            "WITH x AS (UPDATE game.qilin_result_override SET status = 3, reason = 'test', triple = true WHERE status = 1 RETURNING 1) SELECT count(*)::int FROM x"));
        Assert.Equal("GAM02", renamed.SqlState);
        Assert.Equal(1, await db.ScalarAsync<int>(
            "WITH x AS (UPDATE game.qilin_result_override SET status = 3, reason = 'test' WHERE status = 1 RETURNING 1) SELECT count(*)::int FROM x"));
        var revived = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.ScalarAsync<int>(
            "WITH x AS (UPDATE game.qilin_result_override SET status = 1, reason = NULL RETURNING 1) SELECT count(*)::int FROM x"));
        Assert.Equal("GAM01", revived.SqlState);
    }
}
