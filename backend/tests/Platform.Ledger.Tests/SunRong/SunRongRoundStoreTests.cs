using Games.SunRong;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.SunRong;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.SunRong;

/// <summary>
/// Sun Rồng's money path on real PostgreSQL (docs/THIET-KE-SUN-RONG.md §6): a round opens with no result; a request is taken whole
/// or refused whole, in one ledger transaction, on the database's clock; the close writes the turn and moves no money; the
/// settlement pays the colour the round stored, in one transaction that sums to zero and empties the escrow; a round is refunded
/// only while it never turned.
/// </summary>
public sealed class SunRongRoundStoreTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---------------------------------------------------------------------------------------------------------------------
    // Opening
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_round_opens_after_the_last_with_no_turn_and_the_slowest_spin_planned()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        var round = await world.OpenAsync(lease, Ct);

        Assert.Equal((1L, SunRongRoundStatus.Open), (round.Gn, round.Status));
        Assert.Null(round.Turn);
        Assert.Equal((SunRongWorld.MinimumStake, SunRongWorld.MaximumStake), (round.MinimumStake, round.MaximumStake));
        Assert.Equal(SunRongWorld.Schedule.Betting, round.Times.Closes - round.Times.Opens);
        Assert.Equal(RoundSchedule.LongestSpin, round.Times.Settles - round.Times.Closes);
        Assert.Equal(SunRongWorld.Schedule.Result, round.Times.Ends - round.Times.Settles);
        // One live round: the next waits for it.
        Assert.Null(await world.Store.OpenAsync(lease, SunRongWorld.Schedule, SunRongWorld.MinimumStake, SunRongWorld.MaximumStake, Ct));
    }

    [Fact]
    public async Task A_game_closed_by_its_switch_opens_no_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(SunRongWorld.GameId, open: false, "the tests", "closed", Ct));

        Assert.Null(await world.Store.OpenAsync(lease, SunRongWorld.Schedule, SunRongWorld.MinimumStake, SunRongWorld.MaximumStake, Ct));
    }

    [Fact]
    public async Task Only_the_lease_as_it_was_acquired_moves_a_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        Assert.Null(await world.Store.TryAcquireLeaseAsync("host-b", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct));
        var stale = lease with { Epoch = lease.Epoch - 1 };

        Assert.Null(await world.Store.OpenAsync(stale, SunRongWorld.Schedule, SunRongWorld.MinimumStake, SunRongWorld.MaximumStake, Ct));
        var round = await world.OpenAsync(lease, Ct);
        await world.ShiftAsync(round.Id, SunRongWorld.Schedule.Betting, Ct);
        Assert.False((await world.Store.CloseAsync(stale, round.Id, SunRongWorld.On(Gem.Red), SunRongWorld.Schedule, Ct)).Closed);
        Assert.True((await world.Store.CloseAsync(lease, round.Id, SunRongWorld.On(Gem.Red), SunRongWorld.Schedule, Ct)).Closed);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Bets
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_request_moves_its_stakes_from_the_wallet_to_the_round_escrow_and_adds_to_what_the_player_holds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);

        var first = await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Red, 10_000), (Gem.Green, 5_000)), Ct);
        var second = await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Red, 1_000)), Ct);

        Assert.True(first.Taken && second.Taken);
        Assert.False(first.AlreadyTaken);
        Assert.Equal(85_000, first.Balance);
        Assert.Equal(84_000, second.Balance);
        Assert.Equal([(3, 11_000L), (6, 5_000L)], SunRongWorld.Sorted(second.Holding));
        Assert.Equal(84_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(16_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(new SunRongPosition(player.Id, 16_000, null), Assert.Single(await world.Store.ReadPositionsAsync(round.Id, Ct)));
        var table = await world.Store.ReadTableMoneyAsync(round.Id, Ct);
        Assert.Equal([new SunRongGateTotal(3, 11_000, 1), new SunRongGateTotal(6, 5_000, 1)], table.Gates);
        Assert.Equal(1, table.Bettors);
        Assert.Equal(3, (await world.Store.ReadRoundBetsAsync(round.Id, Ct)).Count);
        Assert.Equal(2, await world.TransactionsAsync(round.Id, TransactionKind.Bet));
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task A_rebet_the_wallet_cannot_cover_whole_takes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(10_000, Ct);
        var round = await world.OpenAsync(lease, Ct);

        var outcome = await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Red, 6_000), (Gem.Green, 6_000)), Ct);

        Assert.Equal(BetRefusal.InsufficientFunds, outcome.Refusal);
        Assert.Null(outcome.Balance);
        await AssertNothingTakenAsync(world, round.Id, player, 10_000);
    }

    /// <summary>
    /// M6: the cap is on what the player HOLDS on the colour with the request in — read under the lock of its wallet — so a
    /// colour never goes past it, however the chips come.
    /// </summary>
    [Fact]
    public async Task A_colour_is_capped_on_what_the_player_would_hold_on_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(500_000_000, Ct);
        var round = await world.OpenAsync(lease, Ct);

        Assert.True((await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Red, 99_999_000)), Ct)).Taken);
        var over = await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Red, 2_000)), Ct);
        var rebet = await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Green, 1_000), (Gem.Red, 2_000)), Ct);
        var up = await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Red, 1_000), (Gem.Green, 100_000_000)), Ct);

        Assert.Equal(BetRefusal.OverLimit, over.Refusal);
        Assert.Equal(BetRefusal.OverLimit, rebet.Refusal);
        Assert.Equal([(3, 99_999_000L)], SunRongWorld.Sorted(rebet.Holding));
        Assert.True(up.Taken);
        Assert.Equal([(3, 100_000_000L), (6, 100_000_000L)], SunRongWorld.Sorted(up.Holding));
        Assert.Equal(200_000_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(300_000_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_stake_below_the_least_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);

        var outcome = await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Red, 5_000), (Gem.Blue, 999)), Ct);

        Assert.Equal(BetRefusal.BelowMinimum, outcome.Refusal);
        await AssertNothingTakenAsync(world, round.Id, player, 100_000);
    }

    /// <summary>M5: betting ends at the close time on the DATABASE's clock, whether or not the driver has closed the round yet.</summary>
    [Fact]
    public async Task A_request_after_the_close_time_is_refused_though_the_round_is_not_closed_yet()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.ShiftAsync(round.Id, SunRongWorld.Schedule.Betting + TimeSpan.FromMilliseconds(50), Ct);

        var outcome = await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Red, 5_000)), Ct);

        Assert.Equal(BetRefusal.BettingClosed, outcome.Refusal);
        Assert.Equal(SunRongRoundStatus.Open, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        await AssertNothingTakenAsync(world, round.Id, player, 100_000);
    }

    [Fact]
    public async Task A_request_naming_another_round_number_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);

        var outcome = await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round with { Gn = round.Gn + 1 }, (Gem.Red, 5_000)), Ct);

        Assert.Equal(BetRefusal.BettingClosed, outcome.Refusal);
        await AssertNothingTakenAsync(world, round.Id, player, 100_000);
    }

    [Fact]
    public async Task A_request_of_an_ended_login_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.Players.RevokeAsync(player.LoginId, Ct);

        var outcome = await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Red, 5_000)), Ct);

        Assert.Equal(BetRefusal.SessionEnded, outcome.Refusal);
        await AssertNothingTakenAsync(world, round.Id, player, 100_000);
    }

    [Fact]
    public async Task A_request_sent_again_is_taken_once_and_found_as_taken()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        var request = SunRongWorld.Bet(player, round, (Gem.Purple, 7_000), (Gem.White, 3_000));

        var first = await world.Store.PlaceBetAsync(request, Ct);
        var again = await world.Store.PlaceBetAsync(request, Ct);

        Assert.True(first.Taken && !first.AlreadyTaken);
        Assert.True(again.Taken && again.AlreadyTaken);
        Assert.Null(again.Balance);
        Assert.Equal([(4, 7_000L), (7, 3_000L)], SunRongWorld.Sorted(first.Holding));
        Assert.Equal(SunRongWorld.Sorted(first.Holding), SunRongWorld.Sorted(again.Holding));
        Assert.Equal(90_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(1, await world.TransactionsAsync(round.Id, TransactionKind.Bet));
        Assert.Equal(2, (await world.Store.ReadRoundBetsAsync(round.Id, Ct)).Count);
    }

    /// <summary>One key for two different requests: one of them would be swallowed. It fails loudly (CLAUDE.md rule 3).</summary>
    [Fact]
    public async Task The_same_request_id_with_other_stakes_fails_loudly()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        var request = SunRongWorld.Bet(player, round, (Gem.Red, 5_000));
        Assert.True((await world.Store.PlaceBetAsync(request, Ct)).Taken);

        await Assert.ThrowsAsync<IdempotencyConflictException>(
            () => world.Store.PlaceBetAsync(request with { Stakes = [new BetStake(Gem.Red, 6_000)] }, Ct));

        Assert.Equal(95_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(5_000, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task A_store_takes_no_bet_for_a_round_of_another_game()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        var other = new SunRongRoundStore(db.App, db.Ledger, TimeProvider.System, 502);

        await Assert.ThrowsAsync<InvalidOperationException>(() => other.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Red, 5_000)), Ct));

        Assert.Null(await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The close
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// M4: the close is a transition from OPEN — a closed round does not close again, so its turn, written once, stays the one the
    /// client was shown. The settlement and the end are fixed from the close, the style's spin and no pop.
    /// </summary>
    [Fact]
    public async Task The_close_writes_the_turn_once_and_fixes_the_settlement_from_its_spin()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var spin = SunRongWorld.On(Gem.Purple, stopStyle: 10);
        Assert.False((await world.Store.CloseAsync(lease, round.Id, spin, SunRongWorld.Schedule, Ct)).Closed);

        var turn = await world.CloseAsync(lease, round.Id, spin, Ct);
        var again = await world.Store.CloseAsync(lease, round.Id, SunRongWorld.On(Gem.Green), SunRongWorld.Schedule, Ct);

        Assert.Equal(new SunRongTurn(spin, SunRongTurnSource.Wheel), turn);
        Assert.False(again.Closed);
        var closed = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(SunRongRoundStatus.Closed, closed.Status);
        Assert.Equal(spin.Segment, closed.Turn!.Spin.Segment);
        Assert.Equal(Gem.Purple, closed.Turn.Gem);
        Assert.Equal((spin.StopStyle, spin.Gems), (closed.Turn.Spin.StopStyle, closed.Turn.Spin.Gems));
        Assert.Equal(RoundSchedule.SpinDelay + StopStyles.SpinOf(10) + RoundSchedule.SettleMargin, closed.Times.Settles - closed.ClosedAt);
        Assert.Equal(SunRongWorld.Schedule.Result, closed.Times.Ends - closed.Times.Settles);
    }

    [Fact]
    public async Task A_close_never_takes_the_wheel_own_turn_as_a_pop()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.ShiftAsync(round.Id, SunRongWorld.Schedule.Betting, Ct);
        var pop = new Spin(Wheel.SegmentsOf(Gem.Red)[0], 1, JackpotGems.Of(Gem.Red));

        await Assert.ThrowsAsync<ArgumentException>(() => world.Store.CloseAsync(lease, round.Id, pop, SunRongWorld.Schedule, Ct));
        Assert.Equal(SunRongRoundStatus.Open, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The settlement
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// M7: the settlement pays the colour the round STORED at its close — what the client was shown — at its odds, stake
    /// included: one transaction that sums to zero, the escrow emptied, the house paying what the stakes do not cover.
    /// </summary>
    [Fact]
    public async Task The_settlement_pays_the_stored_colour_and_the_house_takes_or_pays_the_rest()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var winner = await world.Players.PlayerAsync(100_000, Ct);
        var loser = await world.Players.PlayerAsync(100_000, Ct);
        var other = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(SunRongWorld.Bet(winner, round, (Gem.Green, 10_000), (Gem.Red, 5_000)), Ct);
        await world.Store.PlaceBetAsync(SunRongWorld.Bet(loser, round, (Gem.Yellow, 1_000)), Ct);
        await world.Store.PlaceBetAsync(SunRongWorld.Bet(other, round, (Gem.Green, 2_000)), Ct);
        var house = await world.HouseCapitalAsync();
        await world.CloseAsync(lease, round.Id, SunRongWorld.On(Gem.Green), Ct);
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, RoundSchedule.LongestSpin, Ct);

        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        // Green returns 4 x the stake: 40,000 and 8,000 back; 18,000 staked, 48,000 paid: the house pays 30,000.
        Assert.Equal(85_000 + 40_000, await world.BalanceAsync(winner.Main, Ct));
        Assert.Equal(99_000, await world.BalanceAsync(loser.Main, Ct));
        Assert.Equal(98_000 + 8_000, await world.BalanceAsync(other.Main, Ct));
        Assert.Equal(house - 30_000, await world.HouseCapitalAsync());
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(
            [new SunRongPosition(winner.Id, 15_000, 40_000), new SunRongPosition(loser.Id, 1_000, 0), new SunRongPosition(other.Id, 2_000, 8_000)],
            await world.Store.ReadPositionsAsync(round.Id, Ct));
        Assert.Equal(SunRongRoundStatus.Settled, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.Equal(1, await world.TransactionsAsync(round.Id, TransactionKind.Settle));
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task A_round_nobody_bet_settles_without_money_and_the_next_opens_once_it_ended()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);

        await world.CloseAndSettleAsync(lease, round.Id, SunRongWorld.On(Gem.White), Ct);

        Assert.Equal(0, await world.AssertBooksBalanceAsync());
        Assert.Null(await world.Store.OpenAsync(lease, SunRongWorld.Schedule, SunRongWorld.MinimumStake, SunRongWorld.MaximumStake, Ct));
        await world.ShiftAsync(round.Id, SunRongWorld.Schedule.Result, Ct);
        Assert.Equal(2, (await world.OpenAsync(lease, Ct)).Gn);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Refunds
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_round_frozen_before_its_close_takes_no_more_bets_and_refunds_every_stake()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Blue, 4_000), (Gem.Pink, 1_000)), Ct);

        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        var late = await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Blue, 1_000)), Ct);
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));

        Assert.Equal(BetRefusal.BettingClosed, late.Refusal);
        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(1, await world.TransactionsAsync(round.Id, TransactionKind.VoidRefund));
        var voided = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal((SunRongRoundStatus.Voided, null), (voided.Status, voided.Turn));
        // A refunded round leaves nothing to wait for.
        Assert.Equal(2, (await world.OpenAsync(lease, Ct)).Gn);
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task A_round_whose_close_was_missed_is_refunded_never_played_late()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var first = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(first, Ct);
        await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Red, 3_000)), Ct);
        await world.ShiftAsync(round.Id, SunRongWorld.Schedule.Betting + TimeSpan.FromSeconds(1), Ct);
        // The first host died: its lease ran out, and another took it after the close time.
        Assert.Equal(1, await db.ScalarAsync<int>(
            $"WITH x AS (UPDATE game.lease SET expires_at = now() - interval '1 second' WHERE game_id = {SunRongWorld.GameId} RETURNING 1) SELECT count(*)::int FROM x"));
        var second = await world.LeaseAsync("host-b", Ct);

        Assert.False((await world.Store.CloseAsync(second, round.Id, SunRongWorld.On(Gem.Red), SunRongWorld.Schedule, Ct)).Closed);
        Assert.True((await world.Store.ReadStandingAsync(Ct)).OnlyARefundIsLeft);
        Assert.True(await world.Store.FreezeMissedCloseAsync(second, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(second, round.Id, Ct));

        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Null((await world.Store.ReadRoundAsync(round.Id, Ct))!.Turn);
    }

    /// <summary>M8: a round that turned is never refunded — its result is in its row, and the client saw it: it is settled.</summary>
    [Fact]
    public async Task A_round_that_closed_is_never_refunded()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Red, 3_000)), Ct);
        await world.CloseAsync(lease, round.Id, SunRongWorld.On(Gem.Red), Ct);

        Assert.False(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.FreezeMissedCloseAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.VoidAsync(lease, round.Id, Ct));
        Assert.Equal(0, await world.TransactionsAsync(round.Id, TransactionKind.VoidRefund));

        await world.ShiftAsync(round.Id, RoundSchedule.LongestSpin, Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(97_000 + 54_000, await world.BalanceAsync(player.Main, Ct));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // History
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_history_shows_settled_rounds_and_a_player_its_refunds_with_its_nets()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);

        var won = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, won, (Gem.White, 2_000), (Gem.Blue, 1_000)), Ct);
        await world.CloseAndSettleAsync(lease, won.Id, SunRongWorld.On(Gem.White, stopStyle: 7), Ct);
        await world.ShiftAsync(won.Id, SunRongWorld.Schedule.Result, Ct);
        var refunded = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, refunded, (Gem.Red, 5_000)), Ct);
        Assert.True(await world.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        var lost = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, lost, (Gem.Yellow, 1_000)), Ct);
        await world.CloseAndSettleAsync(lease, lost.Id, SunRongWorld.On(Gem.Green), Ct);
        await world.ShiftAsync(lost.Id, SunRongWorld.Schedule.Result, Ct);
        var open = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, open, (Gem.Green, 1_000)), Ct);

        var results = await world.History.ReadLastResultsAsync(10, Ct);
        var page = await world.History.ReadPlayerHistoryAsync(player.Id, 0, 6, Ct);
        var second = await world.History.ReadPlayerHistoryAsync(player.Id, 1, 1, Ct);

        Assert.Equal([lost.Gn, won.Gn], results.Select(r => r.Gn));
        Assert.Equal((Gem.Green, Gem.White, 7), (results[0].Gem, results[1].Gem, results[1].Spin.StopStyle));
        Assert.Equal(3, page.Total);
        Assert.Equal([lost.Gn, refunded.Gn, won.Gn], page.Rounds.Select(r => r.Gn));
        Assert.Equal([-1_000L, 0, 2 * 2_000 - 3_000], page.Rounds.Select(r => r.Net));
        Gem?[] stops = [Gem.Green, null, Gem.White];
        Assert.Equal(stops, page.Rounds.Select(r => r.Stop));
        Assert.Equal([new SunRongGateResult(Gem.Blue, 1_000, 0), new SunRongGateResult(Gem.White, 2_000, 4_000)], page.Rounds[2].Gates);
        Assert.Equal([new SunRongGateResult(Gem.Red, 5_000, 5_000)], page.Rounds[1].Gates);
        Assert.Equal(refunded.Gn, Assert.Single(second.Rounds).Gn);
    }

    [Fact]
    public async Task The_ranking_is_the_day_net_winners_without_test_accounts()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var big = await world.Players.PlayerAsync(100_000, Ct);
        var small = await world.Players.PlayerAsync(100_000, Ct);
        var loser = await world.Players.PlayerAsync(100_000, Ct);
        var tester = await world.Players.PlayerAsync(100_000, Ct);
        // A test account is one of the harness's: its name says so (V011's check).
        Assert.Equal(1, await db.ScalarAsync<int>(
            $"WITH x AS (UPDATE identity.player SET username = 'e2e' || lpad(id::text, 9, '0'), is_test_account = true WHERE id = {tester.Id} RETURNING 1) SELECT count(*)::int FROM x"));
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(SunRongWorld.Bet(big, round, (Gem.Red, 10_000)), Ct);
        await world.Store.PlaceBetAsync(SunRongWorld.Bet(small, round, (Gem.Red, 1_000)), Ct);
        await world.Store.PlaceBetAsync(SunRongWorld.Bet(loser, round, (Gem.Green, 5_000)), Ct);
        await world.Store.PlaceBetAsync(SunRongWorld.Bet(tester, round, (Gem.Red, 50_000)), Ct);
        await world.CloseAndSettleAsync(lease, round.Id, SunRongWorld.On(Gem.Red), Ct);
        var now = DateTimeOffset.UtcNow;

        var top = await world.History.ReadTopWinnersAsync(now.AddHours(-1), now.AddHours(1), 10, Ct);

        Assert.Equal([(big.Id, 170_000L), (small.Id, 17_000L)], top.Select(w => (w.PlayerId, w.Net)));
    }

    private static async Task AssertNothingTakenAsync(SunRongWorld world, long roundId, TestPlayer player, long balance)
    {
        Assert.Equal(balance, await world.BalanceAsync(player.Main, CancellationToken.None));
        Assert.Equal(0, await world.EscrowAsync(roundId, CancellationToken.None) ?? 0);
        Assert.Empty(await world.Store.ReadPositionsAsync(roundId, CancellationToken.None));
        Assert.Empty(await world.Store.ReadRoundBetsAsync(roundId, CancellationToken.None));
        Assert.Empty((await world.Store.ReadTableMoneyAsync(roundId, CancellationToken.None)).Gates);
        Assert.Equal(0, await world.TransactionsAsync(roundId, TransactionKind.Bet));
    }
}
