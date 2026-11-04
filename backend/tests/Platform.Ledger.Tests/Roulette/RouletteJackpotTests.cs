using Games.Roulette;
using Npgsql;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Roulette;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Roulette;

/// <summary>
/// Roulette's jackpot at the close, on real PostgreSQL (docs/THIET-KE-HU.md model A — LAB ONLY; docs/THIET-KE-ROULETTE.md §4.15): an operator's ask of a number no wallet holds, in a round no result was set for, pops at its
/// close — the ball on that number, the pool shared to the names the virtual table showed on it and back to its seed, no ledger of its own — and the wallets' bets are settled by that number; a wallet on the gate or a set result
/// cancels it; auto-lose gives way to an ask that will pop; only a number's gate can be asked; and a jackpot the database refuses never stops the close.
/// </summary>
public sealed class RouletteJackpotTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;
    private const long Seed = 50_000_000;

    /// <summary>The straight gate of number 17, as the ask names it.</summary>
    private const int Seventeen = 18;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Two names the virtual table showed on 17, one on 5, and the table's whole stake.
    private static readonly JackpotClose Shown = new(
        200_000,
        new Dictionary<int, IReadOnlyList<JackpotStake>>
        {
            [Seventeen] = [new JackpotStake(9001, "Thu Trang", 30_000), new JackpotStake(9002, "Hoang Nam", 10_000)],
            [6] = [new JackpotStake(9003, "Duc Anh", 50_000)],
        });

    private static Task<RouletteWorld> WorldAsync(TestDatabase db) => RouletteWorld.CreateAsync(db, Ct, RouletteWorld.SignUpClosed);

    [Fact]
    public async Task An_ask_on_a_number_pops_at_the_close_with_the_ball_on_it_shared_to_the_names_on_it_and_no_ledger_of_its_own()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var asked = await new RouletteJackpotAsker(db.App).AskAsync(RouletteWorld.GameId, Seventeen, "the tests", null, Ct);
        Assert.True(asked.Stands, asked.Refusal);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(36), Ct);
        var ends = (await world.Store.ReadRoundAsync(round.Id, Ct))!.Times.Ends;
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown, Ct);

        Assert.True(closed.Closed);
        Assert.Equal(17, closed.Result);
        Assert.Equal(RouletteLever.Jackpot, closed.Lever);
        var pop = closed.Jackpot!;
        Assert.Equal(JackpotPopStatus.Popped, pop.Status);
        // The pool with the round's part in it: 50 basis points of the 200,000 the table showed.
        Assert.Equal(Seed + 1_000, pop.Amount);
        Assert.Equal([17], pop.Results);
        var laid = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(17, laid.Result);
        Assert.True(laid.Steered);
        // The gold lies on the popped number, and a round the Wealth God comes to ends later.
        Assert.Equal([17], laid.LuckyNumbers);
        Assert.Equal(ends + WealthGod.LongerFinish, laid.Times.Ends);

        var store = new JackpotStore(db.App);
        var shares = await store.ReadSharesAsync(pop.Id, int.MaxValue, Ct);
        Assert.Equal([9001L, 9002L], shares.Select(share => share.PlayerId));
        Assert.Equal(pop.Amount, shares.Sum(share => share.Won));
        Assert.Equal(Seed, (await store.ReadPoolAsync(RouletteWorld.GameId, Ct))!.Amount);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction"));

        await world.SettleAsync(lease, round.Id, Ct);
        var road = await world.Store.ReadRoadAsync(5, Ct);
        Assert.Equal(new RouletteRoadRow(17, true, true), Assert.Single(road));
    }

    /// <summary>"Nếu đã set trước mới có người đặt thì lệnh set bị hủy" (the owner, for Rồng Hổ): a wallet on the asked number after the ask. The round added to the pool all the same.</summary>
    [Fact]
    public async Task A_wallet_bet_on_the_asked_number_after_the_ask_cancels_it_at_the_close()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        Assert.True((await new RouletteJackpotAsker(db.App).AskAsync(RouletteWorld.GameId, Seventeen, "the tests", null, Ct)).Stands);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (Seventeen, 10_000)));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(36), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown, Ct);

        Assert.Equal(JackpotPopStatus.Cancelled, closed.Jackpot!.Status);
        Assert.Equal(JackpotStore.Reasons.WalletOnGateAtClose(round.Gn), closed.Jackpot.Reason);
        Assert.Null(closed.Lever);
        Assert.Equal(Seed + 1_050, (await new JackpotStore(db.App).ReadPoolAsync(RouletteWorld.GameId, Ct))!.Amount);
    }

    /// <summary>A bet taken back before the close holds nothing on the gate: the ask stands. What it staked adds nothing to the pool.</summary>
    [Fact]
    public async Task A_wallet_that_cancelled_its_bet_on_the_number_does_not_stop_the_pop()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        Assert.True((await new RouletteJackpotAsker(db.App).AskAsync(RouletteWorld.GameId, Seventeen, "the tests", null, Ct)).Stands);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (Seventeen, 10_000)));
        await world.Store.CancelBetsAsync(RouletteWorld.Cancel(round.Id, player), Ct);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(36), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown, Ct);

        Assert.Equal(JackpotPopStatus.Popped, closed.Jackpot!.Status);
        Assert.Equal(Seed + 1_000, closed.Jackpot.Amount);
    }

    /// <summary>A wallet on another gate does not stop the pop, and the pop's number settles it as any number does. 17 is black: a wallet on red loses, on odd wins; it gets no share.</summary>
    [Fact]
    public async Task A_wallet_on_another_gate_does_not_stop_the_pop_and_its_number_settles_the_wallets_bets()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (RouletteWorld.Red, 10_000), (RouletteWorld.Odd, 4_000)));
        Assert.True((await new RouletteJackpotAsker(db.App).AskAsync(RouletteWorld.GameId, Seventeen, "the tests", null, Ct)).Stands);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(36), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown, Ct);
        await world.SettleAsync(lease, round.Id, Ct);

        Assert.Equal(JackpotPopStatus.Popped, closed.Jackpot!.Status);
        Assert.Equal(Seed + 1_070, closed.Jackpot.Amount);
        Assert.Equal(Funds - 14_000 + 8_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task Auto_lose_gives_way_to_an_ask_that_will_pop()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        await world.ArmAutoLoseAsync(100, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (RouletteWorld.Odd, 10_000)));
        Assert.True((await new RouletteJackpotAsker(db.App).AskAsync(RouletteWorld.GameId, Seventeen, "the tests", null, Ct)).Stands);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(36), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown, Ct);

        // 17 is odd: the wallet wins, whatever the dial says.
        Assert.Equal((17, RouletteLever.Jackpot), (closed.Result, closed.Lever));
    }

    /// <summary>Nobody on the gate: cancelled for that, and the dial still runs.</summary>
    [Fact]
    public async Task An_ask_with_nobody_on_its_gate_is_cancelled_for_that_even_when_auto_lose_strikes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        await world.ArmAutoLoseAsync(100, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (RouletteWorld.Red, 10_000)));
        Assert.True((await new RouletteJackpotAsker(db.App).AskAsync(RouletteWorld.GameId, 30, "the tests", null, Ct)).Stands);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(36), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown, Ct);

        Assert.Equal(JackpotPopStatus.Cancelled, closed.Jackpot!.Status);
        Assert.Equal(JackpotStore.Reasons.NobodyOnTheGate(round.Gn), closed.Jackpot.Reason);
        Assert.Equal(RouletteLever.AutoLose, closed.Lever);
        Assert.False(Wheel.ColorOf(closed.Result!.Value) == PocketColor.Red, "the dial still chose against the wallet");
    }

    [Fact]
    public async Task The_workers_ask_is_refused_on_a_gate_a_wallet_holds_and_stands_on_another()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (Seventeen, 10_000)));
        var asker = new RouletteJackpotAsker(db.App);

        var refused = await asker.AskAsync(RouletteWorld.GameId, Seventeen, "the tests", null, Ct);
        Assert.False(refused.Stands);
        Assert.Equal(JackpotStore.Reasons.WalletOnGateAtAsk(round.Gn), refused.Pop!.Reason);

        Assert.True((await asker.AskAsync(RouletteWorld.GameId, 6, "the tests", null, Ct)).Stands);
    }

    /// <summary>A set number cancels an ask at the close, with its own reason, and lays its own number.</summary>
    [Fact]
    public async Task A_set_result_cancels_the_ask_with_its_own_reason_and_lays_its_own_number()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        Assert.True((await new RouletteJackpotAsker(db.App).AskAsync(RouletteWorld.GameId, Seventeen, "the tests", null, Ct)).Stands);
        await world.SetResultAsync(23);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(36), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown, Ct);

        Assert.Equal((23, RouletteLever.SetResult), (closed.Result, closed.Lever));
        Assert.Equal(JackpotPopStatus.Cancelled, closed.Jackpot!.Status);
        Assert.Equal(JackpotStore.Reasons.ForcedAtClose(round.Gn), closed.Jackpot.Reason);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(38)]
    [InlineData(155)]
    public async Task Only_a_numbers_gate_can_be_asked_by_the_worker_or_through_the_admins_function(int gate)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        await world.BettingAsync(await world.LeaseAsync(cancellationToken: Ct), Ct);

        var refused = await new RouletteJackpotAsker(db.App).AskAsync(RouletteWorld.GameId, gate, "the tests", null, Ct);
        Assert.False(refused.Stands);
        Assert.NotNull(refused.Refusal);
        Assert.Contains(
            "\"refused\": \"gate\"",
            await db.ScalarAsync<string>($"SELECT game.admin_ask_roulette_jackpot({RouletteWorld.GameId}::smallint, {gate}::smallint, 'admin:x', NULL)::text"),
            StringComparison.Ordinal);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));
    }

    /// <summary>The Wealth God comes for show on some rounds of a running jackpot, on numbers the ball does not land on, with a round that ends later; over 300 draws of the rules' own, here over 60 closes it is at least sound.</summary>
    [Fact]
    public async Task A_round_the_wealth_god_comes_to_for_show_keeps_its_gold_off_the_ball_and_ends_later()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var came = 0;
        for (var i = 0; i < 60; i++)
        {
            var round = await world.BettingAsync(lease, Ct);
            await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(36), Ct);
            var ends = (await world.Store.ReadRoundAsync(round.Id, Ct))!.Times.Ends;
            var closed = await world.Store.CloseAsync(lease, round.Id, JackpotClose.Nothing, Ct);
            var laid = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
            Assert.DoesNotContain(closed.Result!.Value, laid.LuckyNumbers!);
            Assert.Equal(ends + (laid.LuckyNumbers!.Count > 0 ? WealthGod.LongerFinish : TimeSpan.Zero), laid.Times.Ends);
            came += laid.LuckyNumbers.Count > 0 ? 1 : 0;
            await world.SettleAsync(lease, round.Id, Ct);
            await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        }

        // 10 %: 60 closes without one come once in 550.
        Assert.InRange(came, 1, 30);
    }

    /// <summary>A jackpot statement the database refuses never stops the close: without the column grant, the round closes on its spin.</summary>
    [Fact]
    public async Task A_jackpot_the_database_refuses_never_stops_the_close()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        await using (var revoke = db.Admin.CreateCommand("REVOKE SELECT, UPDATE ON game.jackpot_pool FROM platform_app"))
        {
            await revoke.ExecuteNonQueryAsync(Ct);
        }

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(36), Ct);
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown, Ct);

        Assert.True(closed.Closed);
        Assert.Null(closed.Jackpot);
        Assert.True(Wheel.IsNumber(closed.Result!.Value));
    }
}
