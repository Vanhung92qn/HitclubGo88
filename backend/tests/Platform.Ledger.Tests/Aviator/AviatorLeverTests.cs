using System.Text.Json.Nodes;
using Games.Aviator;
using Games.Aviator.SunPhung;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Aviator;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Aviator;

/// <summary>
/// The admin's levers on the crash, on real PostgreSQL (docs/THIET-KE-AVIATOR.md §15, V202): an order for a take-off, a crash moved in
/// flight, auto-lose. 🔴 Whatever is moved, no cash-out stands above the crash the round ends on, and the books balance.
/// </summary>
public sealed class AviatorLeverTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---------------------------------------------------------------------------------------------------------------------
    // An order for the take-off
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task An_order_is_what_the_round_flies_to_and_says_what_it_replaced()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);

        Assert.Equal("ground", (string?)(await SetAsync(db, 300))["phase"]);
        var second = await SetAsync(db, 250);
        Assert.Equal(round.Gn, (long)second["gn"]!);

        await world.LiftAsync(lease, round.Id, 500, cancellationToken: Ct);

        var flown = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(250, flown.CrashRate);
        Assert.Equal((int)SunPhungRules.Curve.MsOf(250), flown.CrashMs);
        Assert.Equal(flown.FlyingAt!.Value.AddMilliseconds(flown.CrashMs!.Value), flown.CrashAt);
        Assert.Equal("2|500|", await OrderAsync(db, (long)second["id"]!));
        Assert.Equal("3||Thay bằng lệnh mới.", await db.ScalarAsync<string>("SELECT status || '|' || coalesce(from_rate::text, '') || '|' || reason FROM game.aviator_crash_order WHERE crash_rate = 300"));
        await world.CrashAsync(lease, round.Id, Ct);
    }

    [Fact]
    public async Task An_order_set_during_the_take_off_is_still_applied()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(12), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));

        Assert.Equal("ground", (string?)(await SetAsync(db, 175))["phase"]);
        Assert.True(await world.Store.FlyAsync(lease, round.Id, new AviatorFlightDraw(900, 99), Ct));

        Assert.Equal(175, (await world.Store.ReadRoundAsync(round.Id, Ct))!.CrashRate);
    }

    [Fact]
    public async Task An_order_of_another_round_is_cancelled_by_the_next_take_off_and_changes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var refunded = await world.OpenAsync(lease, Ct);
        var order = await SetAsync(db, 111);
        Assert.True(await world.Store.FreezeForDrainAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        await world.ShiftAsync(refunded.Id, TimeSpan.FromSeconds(60), Ct);

        var next = await world.OpenAsync(lease, Ct);
        await world.LiftAsync(lease, next.Id, 500, cancellationToken: Ct);

        Assert.Equal(500, (await world.Store.ReadRoundAsync(next.Id, Ct))!.CrashRate);
        var status = await db.ScalarAsync<string>($"SELECT status || '|' || reason FROM game.aviator_crash_order WHERE id = {(long)order["id"]!}");
        Assert.StartsWith("3|Ván #" + refunded.Gn, status);
    }

    [Fact]
    public async Task With_public_sign_up_open_no_lever_moves_a_take_off()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await AutoLoseAsync(db, 100);
        var order = await SetAsync(db, 111);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 1_000), Ct)).Refusal);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(12), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.FlyAsync(lease, round.Id, new AviatorFlightDraw(500, 0), Ct));

        Assert.Equal(500, (await world.Store.ReadRoundAsync(round.Id, Ct))!.CrashRate);
        Assert.Equal("1||", await OrderAsync(db, (long)order["id"]!));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The crash moved in flight
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_crash_moved_down_is_what_the_round_settles_on_and_an_automatic_rate_above_it_loses()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000, 150), Ct)).Refusal);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 2, 10_000, 200), Ct)).Refusal);
        await world.LiftAsync(lease, round.Id, 500, cancellationToken: Ct);

        var moved = await SetAsync(db, 170);

        Assert.Equal("flight", (string?)moved["phase"]);
        Assert.Equal(500, (int)moved["fromRate"]!);
        var record = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(170, record.CrashRate);
        Assert.Equal((int)SunPhungRules.Curve.MsOf(170), record.CrashMs);
        Assert.Equal(record.FlyingAt!.Value.AddMilliseconds(record.CrashMs!.Value), record.CrashAt);
        Assert.Equal("2|500|", await OrderAsync(db, (long)moved["id"]!));

        // 🔴 What tells players still knows nothing of it.
        var view = (await world.Store.ReadLatestViewAsync(Ct))!;
        Assert.Null(view.CrashRate);
        Assert.Null(view.CrashMs);

        await world.CrashAsync(lease, round.Id, Ct);
        Assert.Equal(170, (await world.Store.ReadRoundAsync(round.Id, Ct))!.CrashRate);
        Assert.Equal((AviatorBetStatus.CashedOut, 150), Fate(await world.BetRowAsync(round.Id, player.Id, 1, Ct)));
        Assert.Equal(AviatorBetStatus.Lost, (await world.BetRowAsync(round.Id, player.Id, 2, Ct)).Status);
        Assert.Equal(100_000 - 20_000 + 15_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task A_crash_moved_up_lets_the_round_reach_the_rate_it_would_not_have()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000, 200), Ct)).Refusal);
        await world.LiftAsync(lease, round.Id, 130, cancellationToken: Ct);

        Assert.Equal("flight", (string?)(await SetAsync(db, 300))["phase"]);

        // A settlement asked at the old point finds the new one: it does not apply.
        await world.ShiftAsync(round.Id, TimeSpan.FromMilliseconds(SunPhungRules.Curve.MsOf(130) + 100), Ct);
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));

        await world.CrashAsync(lease, round.Id, Ct);
        Assert.Equal((AviatorBetStatus.CashedOut, 200), Fate(await world.BetRowAsync(round.Id, player.Id, 1, Ct)));
        Assert.Equal(100_000 + 10_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task A_crash_is_not_moved_within_a_second_of_the_bird_nor_behind_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        const long Flown = 5_000;
        await world.LiftAsync(lease, round.Id, 500, Flown, Ct);

        // Ahead of the bird but within the second first: only the function's own check refuses this one, the round's guard would let it.
        Assert.Equal("soon", (string?)(await SetAsync(db, SunPhungRules.Curve.AtMs(Flown + 500)))["refused"]);
        Assert.Equal("soon", (string?)(await SetAsync(db, 110))["refused"]);
        Assert.Equal(500, (await world.Store.ReadRoundAsync(round.Id, Ct))!.CrashRate);
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.aviator_crash_order"));

        Assert.Equal("flight", (string?)(await SetAsync(db, SunPhungRules.Curve.AtMs(Flown + 15_000)))["phase"]);
    }

    [Fact]
    public async Task A_dead_bird_is_not_moved_settled_or_not_and_no_hand_comes_back_to_life()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct)).Refusal);
        await world.LiftAsync(lease, round.Id, 120, SunPhungRules.Curve.MsOf(120) + 200, Ct);

        // Past its crash, its settlement still to come.
        Assert.Equal("closed", (string?)(await SetAsync(db, 500))["refused"]);
        Assert.Equal(AviatorCashOutFate.TooLate, (await world.Store.CashOutAsync(player.Id, 1, Ct)).Fate);
        Assert.Equal(120, (await world.Store.ReadRoundAsync(round.Id, Ct))!.CrashRate);

        await world.CrashAsync(lease, round.Id, Ct);
        Assert.Equal("closed", (string?)(await SetAsync(db, 500))["refused"]);
        Assert.Equal(AviatorBetStatus.Lost, (await world.BetRowAsync(round.Id, player.Id, 1, Ct)).Status);
    }

    /// <summary>
    /// 🔴 The clock is read after the lock: a cash-out held the round for 600 ms, and a point that was 1.2 s ahead when asked is 0.6 s ahead
    /// when decided. The bird flew on while the lever waited.
    /// </summary>
    [Fact]
    public async Task The_lead_is_measured_after_the_lock_not_when_the_lever_was_pulled()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.LiftAsync(lease, round.Id, 900, 5_000, Ct);

        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var share = new NpgsqlCommand($"SELECT 1 FROM game.aviator_round WHERE id = {round.Id} FOR SHARE", connection, transaction))
        {
            await share.ExecuteScalarAsync(Ct);
        }

        var flown = await db.ScalarAsync<long>($"SELECT floor(extract(epoch FROM clock_timestamp() - flying_at) * 1000)::bigint FROM game.aviator_round WHERE id = {round.Id}");
        var pulled = SetAtAsync(db, SunPhungRules.Curve.AtMs(flown + 1_200), (int)(flown + 1_200));
        await Task.Delay(TimeSpan.FromMilliseconds(600), Ct);
        await transaction.CommitAsync(Ct);

        Assert.Equal("soon", (string?)(await pulled)["refused"]);
        Assert.Equal(900, (await world.Store.ReadRoundAsync(round.Id, Ct))!.CrashRate);
    }

    /// <summary>The guard itself, past the function: only result_setter moves a crash, only of a bird alive, to a point ahead, above what was paid.</summary>
    [Fact]
    public async Task The_round_refuses_a_moved_crash_from_anybody_else_past_the_crash_or_below_what_was_paid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct)).Refusal);
        await world.LiftAsync(lease, round.Id, 900, 10_000, Ct);
        Assert.Equal(AviatorCashOutFate.CashedOut, (await world.Store.CashOutAsync(player.Id, 1, Ct)).Fate);
        var paidAt = (await world.BetRowAsync(round.Id, player.Id, 1, Ct)).CashRate!.Value;
        var ahead = SunPhungRules.Curve.MsOf(800);

        // The runtime role writes the crash at take-off and never after; the owner neither.
        await AssertRefusedAsync("GAM01", MoveAsync(db.App, round.Id, 800, ahead));
        await AssertRefusedAsync("GAM01", MoveAsync(db.Admin, round.Id, 800, ahead));

        // As the setter: a point whose rate is below what was paid, whatever its time says.
        await AssertRefusedAsync("GAM02", MoveAsync(db.Admin, round.Id, paidAt - 1, ahead, "result_setter"));
        // A point already behind the clock.
        await AssertRefusedAsync("GAM01", MoveAsync(db.Admin, round.Id, 800, 1_000, "result_setter"));

        // And what it may do goes through, or none of the above showed anything.
        Assert.Equal(1, await MoveAsync(db.Admin, round.Id, 800, ahead, "result_setter"));

        // Past the crash, and settled.
        await world.ShiftAsync(round.Id, TimeSpan.FromMilliseconds(ahead), Ct);
        await AssertRefusedAsync("GAM01", MoveAsync(db.Admin, round.Id, 900, SunPhungRules.Curve.MsOf(900) * 2, "result_setter"));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        await AssertRefusedAsync("GAM01", MoveAsync(db.Admin, round.Id, 900, SunPhungRules.Curve.MsOf(900) * 2, "result_setter"));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The races
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>🔴 Hands cashing out while the crash is moved just ahead of them, again and again: nobody stands at or above the crash the round ends on.</summary>
    [Fact]
    public async Task A_move_racing_the_hands_leaves_no_cash_out_at_or_above_the_crash()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var players = new List<TaiXiu.TestPlayer>();
        for (var i = 0; i < 6; i++)
        {
            players.Add(await world.Players.PlayerAsync(100_000_000, Ct));
        }

        var (cashed, moved, refused) = (0, 0, 0);
        for (var attempt = 0; attempt < 16; attempt++)
        {
            var round = await world.OpenAsync(lease, Ct);
            foreach (var player in players)
            {
                Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct)).Refusal);
            }

            await world.LiftAsync(lease, round.Id, 900, 3_000, Ct);

            // Read from the clock, not assumed: a loaded machine eats any margin between the lift and here. A lead far past the second, one
            // just past it (either answer may come), one short of it: both answers are given however slow the machine.
            var flown = await db.ScalarAsync<long>($"SELECT floor(extract(epoch FROM clock_timestamp() - flying_at) * 1000)::bigint FROM game.aviator_round WHERE id = {round.Id}");
            var crashMs = flown + (attempt % 3) switch { 0 => 4_000, 1 => 1_100, _ => 300 };
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var hands = players.Select(p => Task.Run(
                async () =>
                {
                    await start.Task;
                    return await world.Store.CashOutAsync(p.Id, 1, Ct);
                },
                Ct)).ToList();
            var lever = Task.Run(
                async () =>
                {
                    await start.Task;
                    return await SetAtAsync(db, SunPhungRules.Curve.AtMs(crashMs), (int)crashMs);
                },
                Ct);
            start.SetResult();
            await Task.WhenAll(hands);
            var answer = await lever;
            if (answer["phase"] is not null)
            {
                moved++;
            }
            else
            {
                refused++;
            }

            await world.CrashAsync(lease, round.Id, Ct);
            var record = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
            foreach (var row in await world.Store.ReadRoundBetsAsync(round.Id, Ct))
            {
                if (row.Status == AviatorBetStatus.CashedOut)
                {
                    Assert.True(row.CashRate < record.CrashRate, $"paid {row.CashRate}, crashed at {record.CrashRate}");
                    cashed++;
                }
            }

            Assert.Equal(0, await db.ScalarAsync<long>(
                $"SELECT count(*) FROM game.aviator_bet AS b JOIN game.aviator_round AS r ON r.id = b.round_id WHERE r.id = {round.Id} AND b.cashed_at >= r.crash_at"));
            Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
            await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(60), Ct);
        }

        // Both answers were given and hands were paid, or the race proved nothing.
        Assert.True(cashed > 0, $"cashed {cashed}");
        Assert.True(moved > 0, $"moved {moved}, refused {refused}");
        Assert.True(refused > 0, $"moved {moved}, refused {refused}");
        await world.AssertBooksBalanceAsync();
    }

    /// <summary>The settlement and a move, leaving together: one comes first. Either the bird died where it was, or it flies on to the new point.</summary>
    [Fact]
    public async Task A_move_racing_the_settlement_finds_one_of_the_two_whole()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000_000, Ct);
        var (before, after) = (0, 0);
        for (var attempt = 0; attempt < 40 && (attempt < 8 || before == 0 || after == 0); attempt++)
        {
            var round = await world.OpenAsync(lease, Ct);
            Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct)).Refusal);
            const int Crash = 102;
            await world.LiftAsync(lease, round.Id, Crash, SunPhungRules.Curve.MsOf(Crash) - (5 + (attempt % 6 * 10)), Ct);
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var settle = Task.Run(
                async () =>
                {
                    await start.Task;
                    for (var tries = 0; tries < 100; tries++)
                    {
                        if (await world.Store.SettleAsync(lease, round.Id, Ct))
                        {
                            return true;
                        }

                        await Task.Delay(1, Ct);
                    }

                    return false;
                },
                Ct);
            var lever = Task.Run(
                async () =>
                {
                    await start.Task;
                    return await SetAsync(db, 500);
                },
                Ct);
            start.SetResult();
            var settledAlone = await settle;
            var answer = await lever;
            if (answer["phase"] is not null)
            {
                Assert.False(settledAlone);
                Assert.Equal(500, (await world.Store.ReadRoundAsync(round.Id, Ct))!.CrashRate);
                before++;
                await world.CrashAsync(lease, round.Id, Ct);
            }
            else
            {
                Assert.Equal("closed", (string?)answer["refused"]);
                Assert.Equal(Crash, (await world.Store.ReadRoundAsync(round.Id, Ct))!.CrashRate);
                after++;
                if (!settledAlone)
                {
                    Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
                }
            }

            Assert.Equal(AviatorBetStatus.Lost, (await world.BetRowAsync(round.Id, player.Id, 1, Ct)).Status);
            Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
            await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(60), Ct);
        }

        Assert.True(before + after > 0);
        await world.AssertBooksBalanceAsync();
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Auto-lose
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Auto_lose_puts_the_crash_below_the_lowest_automatic_rate_and_nobody_automatic_wins()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await AutoLoseAsync(db, 100);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000, 200), Ct)).Refusal);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 2, 10_000, 300), Ct)).Refusal);

        await FlyAsync(world, lease, round.Id, new AviatorFlightDraw(800, 99));

        Assert.Equal(199, (await world.Store.ReadRoundAsync(round.Id, Ct))!.CrashRate);
        Assert.Equal("3|2|199|800", await db.ScalarAsync<string>($"SELECT kind || '|' || status || '|' || crash_rate || '|' || from_rate FROM game.aviator_crash_order WHERE round_id = {round.Id}"));

        await world.CrashAsync(lease, round.Id, Ct);
        Assert.Equal(100_000 - 20_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task Auto_lose_over_hands_alone_lays_one_point_o_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await AutoLoseAsync(db, 100);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct)).Refusal);

        await FlyAsync(world, lease, round.Id, new AviatorFlightDraw(800, 0));

        Assert.Equal(CrashLevers.LeastAutoLose, (await world.Store.ReadRoundAsync(round.Id, Ct))!.CrashRate);
    }

    /// <summary>A distant automatic rate beside a hand does not switch the dial off for the hand: the round lays ×1.01 as if the rate were not there.</summary>
    [Fact]
    public async Task Auto_lose_over_a_hand_beside_a_distant_automatic_rate_still_lays_one_point_o_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await AutoLoseAsync(db, 100);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct)).Refusal);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 2, 10_000, 9_999), Ct)).Refusal);

        await FlyAsync(world, lease, round.Id, new AviatorFlightDraw(800, 0));

        Assert.Equal(CrashLevers.LeastAutoLose, (await world.Store.ReadRoundAsync(round.Id, Ct))!.CrashRate);
    }

    /// <summary>A brake fails closed: the database refuses the levers (a grant gone), and the round flies what was drawn, its order still waiting, never stuck on the ground.</summary>
    [Fact]
    public async Task A_lever_the_database_refuses_leaves_the_draw_and_the_round_flies()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var order = await SetAsync(db, 111);
        await using (var revoke = db.Admin.CreateCommand("REVOKE UPDATE ON game.aviator_crash_order FROM platform_app"))
        {
            await revoke.ExecuteNonQueryAsync(Ct);
        }

        await FlyAsync(world, lease, round.Id, new AviatorFlightDraw(500, 99));

        Assert.Equal(500, (await world.Store.ReadRoundAsync(round.Id, Ct))!.CrashRate);
        Assert.Equal("1||", await OrderAsync(db, (long)order["id"]!));
    }

    [Theory]
    [InlineData(100, 99, 800, false, 800)] // Nobody bet: what was drawn, nothing written.
    [InlineData(0, 0, 800, true, 800)] // The dial at 0: it never strikes.
    [InlineData(40, 40, 800, true, 800)] // The roll past the dial.
    [InlineData(100, 0, 130, true, 130)] // The draw already below: nothing to lower, nothing written.
    public async Task Auto_lose_leaves_a_round_as_it_was_drawn_when_it_has_nothing_to_do(int percent, int roll, int drawn, bool withBet, int expected)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await AutoLoseAsync(db, percent);
        var round = await world.OpenAsync(lease, Ct);
        if (withBet)
        {
            Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000, 200), Ct)).Refusal);
        }

        await FlyAsync(world, lease, round.Id, new AviatorFlightDraw(drawn, roll));

        Assert.Equal(expected, (await world.Store.ReadRoundAsync(round.Id, Ct))!.CrashRate);
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.aviator_crash_order"));
    }

    [Fact]
    public async Task An_order_goes_before_auto_lose()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await AutoLoseAsync(db, 100);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000, 200), Ct)).Refusal);
        await SetAsync(db, 400);

        await FlyAsync(world, lease, round.Id, new AviatorFlightDraw(800, 0));

        Assert.Equal(400, (await world.Store.ReadRoundAsync(round.Id, Ct))!.CrashRate);
        Assert.Equal("1|2", await db.ScalarAsync<string>($"SELECT string_agg(kind || '|' || status, ',') FROM game.aviator_crash_order WHERE round_id = {round.Id}"));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------------------------------

    private static (AviatorBetStatus Status, int? Rate) Fate(AviatorBetRow row) => (row.Status, row.CashRate);

    private static async Task FlyAsync(AviatorWorld world, AviatorLease lease, long roundId, AviatorFlightDraw draw)
    {
        await world.ShiftAsync(roundId, TimeSpan.FromSeconds(12), Ct);
        Assert.True(await world.Store.CloseAsync(lease, roundId, Ct));
        Assert.True(await world.Store.FlyAsync(lease, roundId, draw, Ct));
    }

    /// <summary>The set function as the admin host calls it, its time the curve's for the rate.</summary>
    private static Task<JsonNode> SetAsync(TestDatabase db, int crashRate) => SetAtAsync(db, crashRate, (int)SunPhungRules.Curve.MsOf(crashRate));

    private static async Task<JsonNode> SetAtAsync(TestDatabase db, int crashRate, int crashMs)
    {
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        await using var command = backoffice.CreateCommand("SELECT game.admin_set_aviator_crash(506::smallint, $1, $2, 'admin:owner', NULL)::text");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = crashRate });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = crashMs });
        return JsonNode.Parse((string)(await command.ExecuteScalarAsync(Ct))!)!;
    }

    private static Task<string?> OrderAsync(TestDatabase db, long id) => db.ScalarAsync<string?>(
        $"SELECT status || '|' || coalesce(from_rate::text, '') || '|' || coalesce(reason, '') FROM game.aviator_crash_order WHERE id = {id}");

    private static async Task AutoLoseAsync(TestDatabase db, int percent)
    {
        await using var command = db.Admin.CreateCommand(
            $"""
            INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by) VALUES (506, {(percent > 0 ? "true" : "false")}, {percent}, 'admin:owner')
            ON CONFLICT (game_id) DO UPDATE SET auto_lose = EXCLUDED.auto_lose, auto_lose_percent = EXCLUDED.auto_lose_percent
            """);
        await command.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>An UPDATE of the crash past the function, by whoever the source connects as, or by <paramref name="role"/> in its own transaction.</summary>
    private static async Task<int> MoveAsync(NpgsqlDataSource source, long roundId, int crashRate, long crashMs, string? role = null)
    {
        await using var connection = await source.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        if (role is not null)
        {
            await using var become = new NpgsqlCommand($"SET LOCAL ROLE {role}", connection, transaction);
            await become.ExecuteNonQueryAsync(Ct);
        }

        await using var update = new NpgsqlCommand(
            $"UPDATE game.aviator_round AS r SET crash_ms = {crashMs}, crash_rate = {crashRate}, crash_at = r.flying_at + {crashMs} * interval '1 millisecond' WHERE r.id = {roundId}",
            connection,
            transaction);
        var rows = await update.ExecuteNonQueryAsync(Ct);
        await transaction.CommitAsync(Ct);
        return rows;
    }

    private static async Task AssertRefusedAsync(string sqlState, Task<int> move)
    {
        var refused = await Assert.ThrowsAsync<PostgresException>(() => move);
        Assert.Equal(sqlState, refused.SqlState);
    }
}
