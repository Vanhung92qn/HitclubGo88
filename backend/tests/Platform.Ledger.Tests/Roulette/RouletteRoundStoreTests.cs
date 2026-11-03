using Games.Roulette;
using Npgsql;
using Platform.Infrastructure.Games.Roulette;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Roulette;

/// <summary>
/// Roulette's rounds in the database (docs/THIET-KE-ROULETTE.md §4.3–4.7, §4.13): bets named as totals and taken whole and never
/// twice, the close that writes the result — and the admin's set result and auto-lose in it —, a settlement against the house to
/// the coin, voids, and the escrow brake; on real PostgreSQL, through the runtime role, every money result read back from the
/// ledger. Expected amounts are worked out by hand from the European table (stake × (N + 1) on a win), never by the code under test.
/// </summary>
public sealed class RouletteRoundStoreTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_round_opens_with_no_result_and_its_schedule_and_no_second_opens_beside_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        var round = await world.OpenAsync(lease, Ct);

        Assert.Equal(1, round.Gn);
        Assert.Equal(RouletteRoundStatus.Open, round.Status);
        Assert.Null(round.Result);
        Assert.False(round.Steered);
        Assert.Equal(TimeSpan.FromSeconds(25), round.Times.Ends - round.Times.Opens);
        Assert.Null(await world.Store.OpenAsync(lease, RouletteWorld.Schedule, RouletteWorld.MinimumStake, Ct));
    }

    [Fact]
    public async Task A_closed_switch_opens_no_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await new Platform.Infrastructure.Games.GameSwitchStore(db.App).SetAsync(RouletteWorld.GameId, open: false, "the tests", "closed", Ct);

        Assert.Null(await world.Store.OpenAsync(lease, RouletteWorld.Schedule, RouletteWorld.MinimumStake, Ct));
    }

    [Fact]
    public async Task The_close_writes_a_number_of_the_wheel_and_only_the_close_does()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.InRange(close.Result!.Value, 0, 36);
        Assert.Null(close.Lever);
        var read = await world.Store.ReadRoundAsync(round.Id, Ct);
        Assert.Equal(close.Result, read!.Result);
        Assert.False(read.Steered);
    }

    [Fact]
    public async Task A_straight_win_pays_thirty_six_times_and_the_round_balances_to_the_coin()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        var p2 = await world.Players.PlayerAsync(Funds, Ct);
        var house = await world.HouseCapitalAsync();

        await world.BetAsync(
            round.Id,
            Ct,
            RouletteWorld.Request(p1, 1, (Gates.StraightOf(17), 1_000), (RouletteWorld.Red, 2_000)),
            RouletteWorld.Request(p2, 1, (RouletteWorld.Black, 5_000), (RouletteWorld.Even, 5_000)));
        Assert.Equal(13_000, await world.EscrowAsync(round.Id, Ct));

        await world.CloseAndSettleOnAsync(lease, round.Id, 17, Ct);

        // 17 is black and odd. p1: 1,000 × 36 back of 3,000 (red lost). p2: black 5,000 × 2 back of 10,000 (even lost).
        Assert.Equal(Funds - 3_000 + 36_000, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(Funds - 10_000 + 10_000, await world.BalanceAsync(p2.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(house - (46_000 - 13_000), await world.HouseCapitalAsync());
        Assert.Equal(36_000, await db.ScalarAsync<long>($"SELECT returned FROM game.roulette_round_player WHERE round_id = {round.Id} AND player_id = {p1.Id}"));
        Assert.Equal(RouletteRoundStatus.Settled, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    [Theory]
    [InlineData(39, 0, 18)]     // split 0-1, on 0
    [InlineData(99, 2, 12)]     // trio 0-1-2, on 2
    [InlineData(137, 3, 9)]     // basket 0-1-2-3, on 3
    [InlineData(138, 6, 6)]     // line 1-6, on 6
    [InlineData(149, 34, 3)]    // column 1, on 34
    [InlineData(152, 12, 3)]    // first dozen, on 12
    [InlineData(155, 36, 2)]    // red, on 36
    [InlineData(157, 35, 2)]    // odd, on 35
    [InlineData(159, 18, 2)]    // low, on 18
    public async Task A_gate_of_each_group_pays_its_multiple(int gate, int number, long multiple)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (gate, 1_000)));
        await world.CloseAndSettleOnAsync(lease, round.Id, number, Ct);

        Assert.Equal(Funds - 1_000 + (1_000 * multiple), await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task Zero_takes_every_outside_bet()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var house = await world.HouseCapitalAsync();

        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (RouletteWorld.Red, 1_000), (RouletteWorld.Black, 1_000), (149, 1_000), (152, 1_000)));
        await world.CloseAndSettleOnAsync(lease, round.Id, 0, Ct);

        Assert.Equal(Funds - 4_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(house + 4_000, await world.HouseCapitalAsync());
    }

    [Fact]
    public async Task A_round_is_settled_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (RouletteWorld.Red, 1_000)));
        await world.CloseAndSettleOnAsync(lease, round.Id, 1, Ct);
        var after = await world.BalanceAsync(player.Main, Ct);

        // A settlement sent again meets its own key: the ledger answers "already applied" (the resend contract, CLAUDE.md §3.3)
        // and nothing moves. A void of a settled round is no transition at all.
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.VoidAsync(lease, round.Id, Ct));

        Assert.Equal(after, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = 17 AND reference_id = {round.Id} AND kind = 21"));
    }

    [Fact]
    public async Task A_round_closes_and_settles_only_at_its_times()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);

        Assert.False((await world.Store.CloseAsync(lease, round.Id, Ct)).Closed);

        await world.CloseAsync(lease, round.Id, Ct);
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
    }

    [Fact]
    public async Task A_request_names_totals_and_takes_only_what_they_add_and_a_resend_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (1, 1_000)));
        var second = RouletteWorld.Request(player, 2, (1, 3_000), (2, 1_000));
        await world.BetAsync(round.Id, Ct, second);
        Assert.Equal(Funds - 4_000, await world.BalanceAsync(player.Main, Ct));

        var resent = await world.BetAsync(round.Id, Ct, new BetRequest(Guid.NewGuid(), player.LoginId, player.Id, 2, second.Stakes));

        Assert.Equal(RouletteBetFate.AlreadyTaken, resent.Answers.Single().Value.Fate);
        Assert.Equal(Funds - 4_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(4_000, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task A_bet_after_the_close_time_is_refused_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);

        var outcome = await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (1, 1_000)));

        Assert.Equal(BetRefusal.BettingClosed, outcome.Answers.Single().Value.Refusal);
        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_gate_over_its_limit_or_that_does_not_exist_is_refused_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(200_000_000, Ct);

        Assert.Equal(BetRefusal.OverLimit, (await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (1, 50_001_000)))).Answers.Single().Value.Refusal);
        Assert.Equal(BetRefusal.Malformed, (await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 2, (38, 1_000)))).Answers.Single().Value.Refusal);
        Assert.Equal(200_000_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_frozen_round_refunds_every_stake()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        var p2 = await world.Players.PlayerAsync(Funds, Ct);
        var house = await world.HouseCapitalAsync();
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(p1, 1, (1, 4_000)), RouletteWorld.Request(p2, 1, (2, 6_000)));

        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));

        Assert.Equal(Funds, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(Funds, await world.BalanceAsync(p2.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(house, await world.HouseCapitalAsync());
        Assert.Null((await world.Store.ReadRoundAsync(round.Id, Ct))!.Result);
    }

    [Fact]
    public async Task An_escrow_that_does_not_hold_the_stakes_stops_the_settlement_and_nothing_is_paid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (RouletteWorld.Red, 10_000)));
        await world.CloseAsync(lease, round.Id, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);

        await using (var connection = await db.Admin.OpenConnectionAsync(Ct))
        {
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var bump = new NpgsqlCommand($"UPDATE game.roulette_round_player SET stake = stake + 1000 WHERE round_id = {round.Id}", connection, transaction))
            {
                Assert.Equal(1, await bump.ExecuteNonQueryAsync(Ct));
            }

            await transaction.CommitAsync(Ct);
        }

        await Assert.ThrowsAsync<RouletteEscrowMismatchException>(() => world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(90_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(RouletteRoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    [Fact]
    public async Task Only_settled_rounds_tell_their_result_newest_first()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        foreach (var number in new[] { 5, 0 })
        {
            var settled = await world.BettingAsync(lease, Ct);
            await world.CloseAndSettleOnAsync(lease, settled.Id, number, Ct);
            await world.ShiftAsync(settled.Id, TimeSpan.FromSeconds(10), Ct);
        }

        var closed = await world.BettingAsync(lease, Ct);
        await world.CloseAsync(lease, closed.Id, Ct);

        Assert.Equal([0, 5], await world.Store.ReadResultsAsync(10, Ct));
    }

    // ---- The admin's levers at the close ----

    [Fact]
    public async Task A_set_result_lands_the_ball_marks_the_round_and_is_used_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct, RouletteWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var pending = await world.SetResultAsync(23);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (Gates.StraightOf(23), 1_000)));

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Equal(23, close.Result);
        Assert.Equal(RouletteLever.SetResult, close.Lever);
        Assert.True((await world.Store.ReadRoundAsync(round.Id, Ct))!.Steered);
        Assert.Equal(2, await db.ScalarAsync<short>($"SELECT status FROM game.roulette_result_override WHERE id = {pending}"));
        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(Funds - 1_000 + 36_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        var next = await world.BettingAsync(lease, Ct);
        var free = await world.CloseAsync(lease, next.Id, Ct);
        Assert.Null(free.Lever);
    }

    [Fact]
    public async Task A_set_result_waits_while_public_sign_up_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var pending = await world.SetResultAsync(23);
        var round = await world.BettingAsync(lease, Ct);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Null(close.Lever);
        Assert.Equal(1, await db.ScalarAsync<short>($"SELECT status FROM game.roulette_result_override WHERE id = {pending}"));
    }

    [Fact]
    public async Task Auto_lose_at_full_strength_lands_where_the_house_keeps_the_most()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct, RouletteWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (RouletteWorld.Red, 10_000), (RouletteWorld.Even, 10_000)));

        var close = await world.CloseAsync(lease, round.Id, Ct);

        // Neither red nor even: 0 or an odd black number, and the whole stake is lost.
        Assert.Equal(RouletteLever.AutoLose, close.Lever);
        Assert.NotEqual(PocketColor.Red, Wheel.ColorOf(close.Result!.Value));
        Assert.True(close.Result == 0 || close.Result % 2 == 1);
        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(Funds - 20_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task Auto_lose_does_not_count_what_was_cancelled()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct, RouletteWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (Gates.StraightOf(7), 10_000)));
        await world.Store.CancelBetsAsync(RouletteWorld.Cancel(round.Id, player), Ct);

        // Nothing live on the table: no lever runs, it is a fair spin.
        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Null(close.Lever);
    }

    [Fact]
    public async Task Auto_lose_off_keeps_the_spin()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct, RouletteWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(0, Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (RouletteWorld.Red, 10_000)));

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Null(close.Lever);
        Assert.False((await world.Store.ReadRoundAsync(round.Id, Ct))!.Steered);
    }

    [Fact]
    public async Task Levers_that_cannot_be_read_close_the_round_on_a_fair_spin()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct, RouletteWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (RouletteWorld.Red, 10_000)));
        await using (var revoke = db.Admin.CreateCommand("REVOKE SELECT ON game.result_control FROM platform_app"))
        {
            await revoke.ExecuteNonQueryAsync(Ct);
        }

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.True(close.Closed);
        Assert.Null(close.Lever);
        Assert.False((await world.Store.ReadRoundAsync(round.Id, Ct))!.Steered);
    }
}
